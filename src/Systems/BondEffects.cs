using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// K33 / K30: the combat bonds of 狩猎、血月、王权、国库、航海 (丰收 is <see cref="HarvestBond"/>; tiers come from <see cref="SynergyEffects.Apply"/>).
    /// Attack speed (<see cref="AttackSpeedBonus"/>) and double-damage chance (<see cref="CritBonus"/>) are added to the card bonuses, never multiplied.
    /// </summary>
    internal static class BondEffects
    {
        public const float HuntCap = 1f;
        private const float RabbitSpeed = 0.001f, DeerSpeed = 0.003f;
        private static float HuntMult => RunManager.HasRun && RunManager.Stats != null ? Mathf.Max(1f, RunManager.Stats.HuntBondMult) : 1f;
        public static float HuntCapNow => HuntCap * HuntMult;
        private const float BloodSpeed = 0.5f, BloodCrit = 0.5f, BloodWallPct = 0.01f;
        public const float RoyalRange = 8f, RoyalHealRange = 4f;
        private const float RoyalCrit = 0.25f, RoyalHealChance = 0.25f;
        public const int PayCoins = 5;
        private const float PaySpeed = 0.3f;
        public const int GuardRespawnDays = 4;
        private const float GuardOffset = 6f, GuardArcherRange = 12f;

        private static float _royalSpeed;
        /// <summary>Last speed we handed back for this mover. The game re-passes that value on the next SetGoal; multiplying again ramps speed and hitches every few steps.</summary>
        private static readonly Dictionary<int, float> RoyalScaled = new();
        /// <summary>A retaliation wave (复仇血月) was spawned; counts as a blood-moon night until the next dawn.</summary>
        private static bool _retaliation;
        private static bool _bloodOn, _supplyOn;
        private static float _loggedSpeed = -1f;
        private static int _speedLogs, _wallLogs, _healLogs;

        public static void Reset()
        {
            _royalSpeed = 0f;
            RoyalScaled.Clear();
            _retaliation = false;
            _bloodOn = _supplyOn = false;
            _loggedSpeed = -1f;
            _speedLogs = _wallLogs = _healLogs = 0;
            _guardLand = int.MinValue;
            foreach (var g in Guards)
                g.Clear();
            HarvestBond.Reset();
        }

        private static int TierOf(School sc)
        {
            var s = RunManager.Stats;
            return RunManager.HasRun && s != null ? s.BondTiers[(int)sc] : 0;
        }

        public static void Apply(RogueStats s)
        {
            var crown = s.BondTiers[(int)School.Crown];
            _royalSpeed = crown >= 2 ? 0.25f : crown >= 1 ? 0.15f : 0f;
        }

        public static void Patch(Harmony harmony)
        {
            var speed0 = new HarmonyMethod(typeof(BondEffects), nameof(Speed0_Prefix));
            var speed1 = new HarmonyMethod(typeof(BondEffects), nameof(Speed1_Prefix));
            Try("Mover.SetGoal(x)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) }), prefix: speed1));
            Try("Mover.SetGoal(go)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(GameObject), typeof(float), typeof(float), typeof(Mover.OffsetMode) }), prefix: speed1));
            Try("Mover.SetGoalNoHaglet", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalNoHaglet)), prefix: speed1));
            Try("Mover.SetGoalSpeed", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalSpeed)), prefix: speed0));
            Try("Mover.SetSpeed(s)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float) }), prefix: speed0));
            Try("Mover.SetSpeed(s,d)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float), typeof(int) }), prefix: speed0));
            Try("EnemyManager.SpawnRetaliation", () => harmony.Patch(AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.SpawnRetaliation)),
                postfix: new HarmonyMethod(typeof(BondEffects), nameof(Retaliation_Postfix))));
            HarvestBond.Patch(harmony);
        }

        private static void Try(string name, Action patch)
        {
            try { patch(); }
            catch (Exception ex) { RogueLog.Warn($"[bond] patch {name} failed: {ex.Message}"); }
        }

        // ───────────── shared values ─────────────

        private static float HuntValue(RunState run) =>
            Mathf.Min(HuntCapNow, (run.BondHuntRabbits * RabbitSpeed + run.BondHuntDeer * DeerSpeed) * HuntMult);

        public static bool BloodNight => RunManager.IsRedMoon || _retaliation;

        private static bool PaidToday(RunState run) => run.BondPayDawn >= 0 && run.BondPayDawn == run.DawnCount;

        /// <summary>Summed into StatApplier's attack-speed factor (every friendly attacker).</summary>
        public static float AttackSpeedBonus
        {
            get
            {
                var run = RunManager.Run;
                if (!RunManager.HasRun)
                    return 0f;
                var b = 0f;
                if (TierOf(School.Hunt) >= 1)
                    b += HuntValue(run);
                if (TierOf(School.Blood) >= 1 && BloodNight)
                    b += BloodSpeed;
                if (TierOf(School.Treasury) >= 1 && PaidToday(run))
                    b += PaySpeed;
                b += RunManager.Stats.IslandLogBonus;
                return b;
            }
        }

        /// <summary>Double-damage chance added to every outgoing hit of <paramref name="origin"/> (the shooter for arrows).</summary>
        public static float CritBonus(GameObject origin)
        {
            var run = RunManager.Run;
            if (!RunManager.HasRun)
                return 0f;
            var b = 0f;
            if (TierOf(School.Hunt) >= 2)
                b += HuntValue(run);
            if (TierOf(School.Blood) >= 2 && BloodNight)
                b += BloodCrit;
            b += RunManager.Stats.IslandLogBonus;
            if (TierOf(School.Crown) >= 1 && origin != null && NearMonarch(origin.transform.position.x, RoyalRange))
                b += RoyalCrit;
            return b;
        }

        // ───────────── 王权: monarch proximity ─────────────

        private static readonly List<float> KingXs = new();
        private static int _kingFrame = -1;

        /// <summary>Any active monarch within <paramref name="range"/> (positions cached per frame).</summary>
        public static bool NearMonarch(float x, float range)
        {
            if (_kingFrame != Time.frameCount)
            {
                _kingFrame = Time.frameCount;
                KingXs.Clear();
                foreach (var p in GameAccess.ActivePlayers())
                    KingXs.Add(p.transform.position.x);
            }
            foreach (var kx in KingXs)
                if (Mathf.Abs(kx - x) <= range)
                    return true;
            return false;
        }

        private static void Speed0_Prefix(Mover __instance, ref float __0)
        {
            if (_royalSpeed > 0f)
                RoyalSpeed(__instance, ref __0);
        }

        private static void Speed1_Prefix(Mover __instance, ref float __1)
        {
            if (_royalSpeed > 0f)
                RoyalSpeed(__instance, ref __1);
        }

        // Apply once per move order. Repeating SetGoal must not multiply the already-scaled speed.
        private static void RoyalSpeed(Mover m, ref float speed)
        {
            if (m == null || speed == 0f || !RunManager.HasRun)
                return;
            try
            {
                if (!DifficultyHooks.IsFighter(m) || !NearMonarch(m.transform.position.x, RoyalRange))
                    return;
                if (m.GetComponentInParent<Steed>() != null || m.GetComponentInParent<Player>() != null)
                    return;
                var id = m.GetInstanceID();
                if (RoyalScaled.TryGetValue(id, out var prev) && Mathf.Abs(speed - prev) < 0.05f)
                    return;
                var to = speed * (1f + _royalSpeed);
                if (RoyalScaled.Count > 4096)
                    RoyalScaled.Clear();
                RoyalScaled[id] = to;
                if (_speedLogs++ < 10)
                    RogueLog.Info($"[bond] crown speed {m.name} {speed:0.###} -> {to:0.###} (+{_royalSpeed * 100f:0}%, within {RoyalRange:0} of a monarch)");
                speed = to;
            }
            catch { }
        }

        /// <summary>御驾亲征: an outgoing hit rolled ×2 or more (<paramref name="multiple"/>) may heal its attacker near a monarch.</summary>
        public static void OnOutgoingHit(GameObject attacker, int multiple)
        {
            if (multiple <= 1 || attacker == null || TierOf(School.Crown) < 2)
                return;
            if (!NearMonarch(attacker.transform.position.x, RoyalHealRange) || UnityEngine.Random.value >= RoyalHealChance)
                return;
            var d = attacker.GetComponent<Damageable>();
            string what;
            if (d != null && d.useHitPoints)
            {
                if (d.isDead || d.hitPoints >= d.initialHitPoints)
                    return;
                var before = d.hitPoints;
                d.hitPoints = before + 1;
                what = $"hp {before}->{d.hitPoints}/{d.initialHitPoints}";
            }
            else
            {
                // Knights have no hit points: their purse coins are their health.
                var w = attacker.GetComponent<Knight>()?.Wallet;
                if (w == null || w.Coins >= w.TotalCapacity)
                    return;
                var before = w.Coins;
                w.AddCurrency(CurrencyType.Coins, 1);
                what = $"coins {before}->{w.Coins}/{w.TotalCapacity}";
            }
            if (_healLogs++ < 30)
                RogueLog.Info($"[bond] crown heal {attacker.name} x{multiple} hit -> {what}");
        }

        // ───────────── 狩猎 ─────────────

        public static void OnWildlifeKilled(GameObject go, RunState run)
        {
            var tier = TierOf(School.Hunt);
            if (tier < 1 || go == null)
                return;
            if (HuntEffects.IsRabbit(go))
                run.BondHuntRabbits++;
            else if (go.GetComponent<Deer>() != null)
                run.BondHuntDeer++;
            else
                return;
            RunManager.MarkDirty();
            var v = HuntValue(run) * 100f;
            RogueLog.Info($"[bond] hunt kills rabbit={run.BondHuntRabbits} deer={run.BondHuntDeer} mult={HuntMult:0.##} cap={HuntCapNow * 100f:0}% -> atkspd +{v:0.#}%" +
                          (tier >= 2 ? $" crit +{v:0.#}%" : "") + (v >= HuntCapNow * 100f ? " (cap)" : ""));
        }

        // ───────────── 血月 ─────────────

        private static void Retaliation_Postfix()
        {
            try
            {
                if (!RunManager.HasRun)
                    return;
                _retaliation = true;
                RogueLog.Info($"[bond] retaliation wave spawned: counts as a blood-moon night until dawn (blood tier {TierOf(School.Blood)})");
            }
            catch (Exception ex) { RogueLog.Debug("Retaliation_Postfix: " + ex.Message); }
        }

        private static Wall[] _walls = Array.Empty<Wall>();
        private static float _wallsAt = -1f;

        /// <summary>血祭: every enemy killed on a blood-moon night repairs the nearest damaged wall by 1% of its max HP.</summary>
        public static void OnEnemyKilled(GameObject go)
        {
            if (go == null || TierOf(School.Blood) < 2 || !BloodNight)
                return;
            var now = Time.time;
            if (now >= _wallsAt)
            {
                _wallsAt = now + 1f;
                _walls = GameAccess.FindAll<Wall>();
            }
            var x = go.transform.position.x;
            Wall best = null;
            var bestDist = float.MaxValue;
            foreach (var w in _walls)
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead || d.hitPoints >= w.GetTotalMaxHitPoints())
                    continue;
                var dist = Mathf.Abs(w.transform.position.x - x);
                if (dist < bestDist)
                {
                    best = w;
                    bestDist = dist;
                }
            }
            if (best == null)
                return;
            var dmg = best._damageable;
            var max = best.GetTotalMaxHitPoints();
            var before = dmg.hitPoints;
            dmg.hitPoints = Math.Min(max, before + Math.Max(1, Mathf.CeilToInt(max * BloodWallPct)));
            if (_wallLogs++ < 60)
                RogueLog.Info($"[bond] blood kill {go.name} at x={x:0} -> wall {best.name} x={best.transform.position.x:0} hp {before}->{dmg.hitPoints}/{max}");
        }

        // ───────────── 国库 ─────────────

        public static void OnDawn(RunState run, RogueStats s)
        {
            if (_retaliation)
                RogueLog.Info("[bond] retaliation night over");
            _retaliation = false;
            _wallLogs = 0;
            if (s.BondTiers[(int)School.Treasury] < 1)
                return;
            string from = null;
            if (TreasuryBank.TrySpend(PayCoins))
                from = "bank";
            else
            {
                foreach (var p in GameAccess.ActivePlayers())
                {
                    if (GameAccess.Coins(p) < PayCoins)
                        continue;
                    if (GameAccess.TakeCoins(p, PayCoins) == PayCoins)
                    {
                        from = "purse";
                        break;
                    }
                }
            }
            if (from == null)
            {
                RogueLog.Info($"[bond] treasury pay {PayCoins} failed (bank {TreasuryBank.Balance}, purse {GameAccess.Coins(GameAccess.MainPlayer())}) -> no attack speed today");
                RunManager.Push($"军饷：国库和钱袋都不足 {PayCoins} 枚金币，今天没有攻速加成", RunManager.SchoolColor(School.Treasury), 7f);
                return;
            }
            run.BondPayDawn = run.DawnCount;
            RunManager.MarkDirty();
            RogueLog.Info($"[bond] treasury pay {PayCoins} from {from} (bank now {TreasuryBank.Balance}) -> atkspd +{PaySpeed * 100f:0}% until next dawn");
            RunManager.Push($"军饷：从{(from == "bank" ? "国库" : "君主钱袋")}支付 {PayCoins} 枚金币，今天全体战斗单位攻速 +{PaySpeed * 100f:0}%",
                RunManager.SchoolColor(School.Treasury), 7f);
        }

        private sealed class Guard
        {
            public Knight Knight;
            public readonly List<GameObject> Archers = new();
            public float PendingUntil;

            public void Clear()
            {
                Knight = null;
                Archers.Clear();
                PendingUntil = 0f;
            }
        }

        /// <summary>Index 0 = left of the castle, 1 = right.</summary>
        private static readonly Guard[] Guards = { new(), new() };
        /// <summary>Land on which <see cref="Guards"/> hold live references (int.MinValue after a load / reset).</summary>
        private static int _guardLand = int.MinValue;

        private static bool TryCastleX(out float x)
        {
            var castle = GameAccess.Kingdom?.castle;
            if (castle != null)
            {
                x = castle.transform.position.x;
                return true;
            }
            foreach (var p in GameAccess.FindAll<Payable>(true))
            {
                if (p == null || p.name == null || !p.name.StartsWith("Castle"))
                    continue;
                x = p.transform.position.x;
                return true;
            }
            x = 0f;
            return false;
        }

        private static string SideName(int i) => i == 0 ? "left" : "right";
        private static string SideCn(int i) => i == 0 ? "左" : "右";
        private static int Due(RunState run, int i) => i == 0 ? run.GuardLeftDue : run.GuardRightDue;

        private static void SetDue(RunState run, int i, int due)
        {
            if (i == 0)
                run.GuardLeftDue = due;
            else
                run.GuardRightDue = due;
            RunManager.MarkDirty();
        }

        private static bool Alive(Knight k)
        {
            try { return k != null && k.gameObject.activeInHierarchy; }
            catch { return false; }
        }

        /// <summary>左侧卫队骑士算阵亡，确认 4 天后才补，补的那天会重新排队。测完把日期和卫队状态放回去。</summary>
        public static void DebugGuardRespawn()
        {
            var run = RunManager.Run;
            var s = RunManager.Stats;
            if (run == null || s == null)
                return;
            if (!TryCastleX(out _))
            {
                RogueLog.Info($"[bond] guard respawn: no castle kingdom={(GameAccess.Kingdom != null)}");
                return;
            }
            var tier = s.BondTiers[(int)School.Treasury];
            var dawn = run.DawnCount;
            var left = run.GuardLeftDue;
            var right = run.GuardRightDue;
            var land = run.GuardLand;
            var queued = UnitSpawner.PendingCount;
            try
            {
                s.BondTiers[(int)School.Treasury] = 2;
                var here = GameAccess.CurrentLand;
                run.GuardLand = here;
                _guardLand = here;
                Guards[0].Clear();
                SetDue(run, 0, -1);
                SetDue(run, 1, dawn + 100);
                GuardTick(run, s);
                var due = run.GuardLeftDue;
                RogueLog.Info($"[bond] lost due={due} expect={dawn + GuardRespawnDays}");
                GuardTick(run, s);
                var waited = UnitSpawner.PendingCount - queued;
                RogueLog.Info($"[bond] same dawn due={run.GuardLeftDue} queued={waited}");
                run.DawnCount = due;
                GuardTick(run, s);
                RogueLog.Info($"[bond] respawn dawn due={run.GuardLeftDue} queued={UnitSpawner.PendingCount - queued}");
            }
            finally
            {
                UnitSpawner.CancelPending();
                run.DawnCount = dawn;
                run.GuardLeftDue = left;
                run.GuardRightDue = right;
                run.GuardLand = land;
                _guardLand = int.MinValue;
                Guards[0].Clear();
                s.BondTiers[(int)School.Treasury] = tier;
                RunManager.SaveNow();
            }
        }

        private static void GuardTick(RunState run, RogueStats s)
        {
            if (s.BondTiers[(int)School.Treasury] < 2)
                return;
            if (!TryCastleX(out var cx))
                return;
            var land = GameAccess.CurrentLand;
            if (run.GuardLand >= 0)
                run.GuardLands.Add(run.GuardLand);
            if (run.GuardLand != land)
            {
                run.GuardLand = land;
                _guardLand = land;
                foreach (var g in Guards)
                    g.Clear();
                if (run.GuardLands.Contains(land))
                {
                    // Back on an island whose squads were raised before: they are still in that island's save.
                    SetDue(run, 0, -1);
                    SetDue(run, 1, -1);
                    RogueLog.Info($"[bond] royal guard: back on land {land}, looking for its squads");
                    Adopt(run, cx, run.DawnCount);
                }
                else
                {
                    run.GuardLands.Add(land);
                    SetDue(run, 0, run.DawnCount);
                    SetDue(run, 1, run.DawnCount);
                    RogueLog.Info($"[bond] royal guard: new land {land}, both squads are raised now");
                }
            }
            else if (_guardLand != land)
            {
                _guardLand = land;
                foreach (var g in Guards)
                    g.Clear();
                Adopt(run, cx, run.DawnCount + GuardRespawnDays);
            }

            for (var i = 0; i < 2; i++)
            {
                var g = Guards[i];
                var due = Due(run, i);
                if (due < 0)
                {
                    if (Time.time < g.PendingUntil || Alive(g.Knight))
                        continue;
                    g.Knight = null;
                    SetDue(run, i, run.DawnCount + GuardRespawnDays);
                    RogueLog.Info($"[bond] royal guard {SideName(i)}: knight lost at dawn {run.DawnCount} -> back at dawn {run.DawnCount + GuardRespawnDays}");
                    RunManager.Push($"王室卫队：城堡{SideCn(i)}侧的骑士阵亡，{GuardRespawnDays} 天后补齐", RunManager.SchoolColor(School.Treasury), 7f);
                    continue;
                }
                if (run.DawnCount < due)
                    continue;
                SetDue(run, i, -1);
                g.PendingUntil = Time.time + 10f;
                var side = i == 0 ? Side.Left : Side.Right;
                var x = cx + (i == 0 ? -GuardOffset : GuardOffset);
                var idx = i;
                UnitSpawner.SpawnAt("Knight", x, 1, ch => OnGuardSpawned(idx, ch, side));
                RogueLog.Info($"[bond] royal guard {SideName(i)}: knight requested at x={x:0} (castle x={cx:0}, dawn {run.DawnCount})");
            }
        }

        /// <summary>
        /// The game save keeps the knights but not which ones are the guard: take the knight nearest the castle on each side;
        /// a side without one is raised again at dawn <paramref name="missingDue"/>.
        /// </summary>
        private static void Adopt(RunState run, float cx, int missingDue)
        {
            var taken = new HashSet<IntPtr>();
            for (var i = 0; i < 2; i++)
            {
                if (Due(run, i) >= 0)
                    continue;
                Knight best = null;
                var bestDist = float.MaxValue;
                foreach (var k in GameAccess.FindAll<Knight>())
                {
                    if (!Alive(k) || taken.Contains(k.Pointer))
                        continue;
                    var dx = k.transform.position.x - cx;
                    if (i == 0 ? dx > 0f : dx < 0f)
                        continue;
                    if (Mathf.Abs(dx) < bestDist)
                    {
                        best = k;
                        bestDist = Mathf.Abs(dx);
                    }
                }
                if (best != null)
                {
                    taken.Add(best.Pointer);
                    Guards[i].Knight = best;
                    RogueLog.Info($"[bond] royal guard {SideName(i)}: adopted {best.name} at x={best.transform.position.x:0} (archers {best.numArchers})");
                }
                else
                {
                    SetDue(run, i, missingDue);
                    RogueLog.Warn($"[bond] royal guard {SideName(i)}: no knight found on that side -> raised at dawn {missingDue}");
                }
            }
        }

        private static void OnGuardSpawned(int i, Character ch, Side side)
        {
            var run = RunManager.Run;
            var k = ch != null ? ch.GetComponent<Knight>() : null;
            if (run == null)
                return;
            if (k == null)
            {
                SetDue(run, i, run.DawnCount + 1);
                RogueLog.Warn($"[bond] royal guard {SideName(i)}: promotion gave no Knight, retry at dawn {run.DawnCount + 1}");
                return;
            }
            var g = Guards[i];
            g.Knight = k;
            try { k.side = side; }
            catch (Exception ex) { RogueLog.Debug("royal guard side: " + ex.Message); }
            var w = k.Wallet;
            if (w != null && w.Coins < w.TotalCapacity)
                w.AddCurrency(CurrencyType.Coins, w.TotalCapacity - w.Coins);
            g.Archers.RemoveAll(a => a == null || !a.activeInHierarchy || a.GetComponent<Archer>() == null);
            foreach (var a in g.Archers)
                a.GetComponent<Archer>().SetKnight(k);
            var kept = g.Archers.Count;
            // The archers of a fallen guard knight go back to town; after a load they are no longer tracked, so free archers near
            // the knight are taken first and only the shortfall is spawned.
            var joined = 0;
            var x = k.transform.position.x;
            foreach (var a in GameAccess.FindAll<Archer>())
            {
                if (Math.Max(k.numArchers, kept + joined) >= k._maxArchers)
                    break;
                if (a == null || !a.gameObject.activeInHierarchy || a.HasKnight() || Mathf.Abs(a.transform.position.x - x) > GuardArcherRange)
                    continue;
                a.SetKnight(k);
                g.Archers.Add(a.gameObject);
                joined++;
            }
            var need = Math.Max(0, k._maxArchers - Math.Max(k.numArchers, kept + joined));
            if (need > 0)
                UnitSpawner.SpawnAt("Archer", x, need, a => OnGuardArcher(i, k, a));
            RogueLog.Info($"[bond] royal guard {SideName(i)}: {k.name} ready at x={x:0} side={side} coins={(w != null ? $"{w.Coins}/{w.TotalCapacity}" : "?")}, " +
                          $"archers kept {kept}, joined {joined} nearby, spawning {need} (max {k._maxArchers}, following {k.numArchers})");
            RunManager.Push($"王室卫队：城堡{SideCn(i)}侧的骑士小队就位", RunManager.SchoolColor(School.Treasury), 6f);
        }

        private static void OnGuardArcher(int i, Knight k, Character ch)
        {
            var a = ch != null ? ch.GetComponent<Archer>() : null;
            if (a == null)
                return;
            Guards[i].Archers.Add(ch.gameObject);
            if (Alive(k))
                a.SetKnight(k);
        }

        // ───────────── 航海 ─────────────

        public static void OnLanding(RunState run, RogueStats s, bool newLand)
        {
            // 航海羁绊改成加船位，不再在城堡旁送人。
        }

        /// <summary>远航补给的降价已经挪进卡牌，羁绊不再改价格。</summary>
        public static int SupplyCut(RogueStats s) => 0;

        // ───────────── per second (from SynergyEffects.Tick) ─────────────

        public static void Tick()
        {
            var run = RunManager.Run;
            var s = RunManager.Stats;
            var blood = TierOf(School.Blood) >= 1 && BloodNight;
            if (blood != _bloodOn)
            {
                _bloodOn = blood;
                RogueLog.Info($"[bond] blood night {(blood ? "ON" : "off")} (redMoon={RunManager.IsRedMoon} retaliation={_retaliation}) -> atkspd +{(blood ? BloodSpeed * 100f : 0f):0}%" +
                              (TierOf(School.Blood) >= 2 ? $", crit +{(blood ? BloodCrit * 100f : 0f):0}%, kills repair walls" : ""));
                if (blood)
                    RunManager.Push($"嗜血：血月之夜全体友军攻速 +{BloodSpeed * 100f:0}%" + (TierOf(School.Blood) >= 2 ? $"，双倍伤害概率 +{BloodCrit * 100f:0}%，杀怪修墙" : ""),
                        RunManager.SchoolColor(School.Blood), 7f);
            }
            var supply = SupplyCut(s) > 0;
            if (supply != _supplyOn)
            {
                _supplyOn = supply;
                RogueLog.Info($"[bond] voyage supply price cut {(supply ? "ON (-1)" : "off")} (land {GameAccess.CurrentLand}, dawn {run.DawnCount}, until {run.SupplyUntilDawn})");
                StatApplier.ForceNextTick();
            }
            var speed = AttackSpeedBonus;
            if (Mathf.Abs(speed - _loggedSpeed) >= 0.005f)
            {
                _loggedSpeed = speed;
                RogueLog.Info("[bond] attack speed +" + (speed * 100f).ToString("0.#") + "% (" + Describe(run) + ")");
            }
            try { GuardTick(run, s); }
            catch (Exception ex) { RogueLog.Debug("GuardTick: " + ex.Message); }
        }

        // ───────────── text ─────────────

        public static string Describe(RunState run)
        {
            if (run == null)
                return "no run";
            return $"tiers hunt={TierOf(School.Hunt)} blood={TierOf(School.Blood)} crown={TierOf(School.Crown)} treasury={TierOf(School.Treasury)} voyage={TierOf(School.Voyage)}; " +
                   $"hunt rabbit={run.BondHuntRabbits} deer={run.BondHuntDeer} value={HuntValue(run) * 100f:0.#}%; bloodNight={BloodNight}; " +
                   $"pay dawn={run.BondPayDawn} today={PaidToday(run)} bank={TreasuryBank.Balance}; guards L={run.GuardLeftDue} R={run.GuardRightDue} land={run.GuardLand}; " +
                   $"voyage islands={run.BondVoyageIslands} critIslands={run.BondVoyageCritIslands} supply land={run.SupplyLand} until={run.SupplyUntilDawn}; " +
                   $"royal speed={_royalSpeed * 100f:0}% total atkspd={AttackSpeedBonus * 100f:0.#}%; " + HarvestBond.Describe();
        }

        /// <summary>Current numbers under a bond on the F6 page; null = nothing to show.</summary>
        public static string LiveText(School school, RunState run, int tier)
        {
            if (run == null)
                return null;
            switch (school)
            {
                case School.Hunt:
                    var v = HuntValue(run) * 100f;
                    return $"本局已累计：兔子 {run.BondHuntRabbits}、鹿 {run.BondHuntDeer} → 攻速 +{v:0.#}%" + (tier >= 2 ? $"、双倍伤害 +{v:0.#}%" : "") +
                           (tier < 1 ? "（未达到 5 点，暂停累计）" : "");
                case School.Blood:
                    return tier < 1 ? null : BloodNight ? "今晚是血月夜，羁绊生效中" : "今晚不是血月夜";
                case School.Voyage:
                    var brought = run.VoyageBroughtLands != null ? run.VoyageBroughtLands.Count : 0;
                    return tier < 1 ? null : $"已送过人的岛 {brought} 座（每座一次：2 弓手 + 2 工人" + (tier >= 2 ? "，另加 2 农民和 1 支骑士小队" : "") + "）";
                case School.Treasury:
                    if (tier < 1)
                        return null;
                    var pay = PaidToday(run) ? $"今天军饷已付：攻速 +{PaySpeed * 100f:0}%" : "今天军饷未付";
                    if (tier < 2)
                        return pay;
                    string G(int i)
                    {
                        var due = Due(run, i);
                        return due < 0 ? "在岗" : $"第 {Math.Max(due, run.DawnCount)} 个黎明补齐";
                    }
                    return $"{pay}；卫队 左：{G(0)}，右：{G(1)}";
                case School.Harvest:
                    return HarvestBond.LiveText(run, tier);
                default:
                    return null;
            }
        }
    }
}
