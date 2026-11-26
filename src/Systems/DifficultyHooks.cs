using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Harmony side of the difficulty manager: enemy count/growth (EnemyManager.AddEnemies), blood-moon interval
    /// (LandData.GetDayTypeForDay, which Director.HandleOnDayStart reads: DayType.bossDay starts the red moon), enemy health and cave upgrades
    /// (EnemyBlueprint.Instantiate, every enemy spawn goes through it), enemy speed (Mover speed setters), economy cuts (farm / deer / merchant payouts),
    /// the legacy extra small wave (EnemyManager.SpawnWave) and the campaign win (Game.DefeatGreed). Values come from <see cref="DifficultyManager"/>.
    /// Research: docs/调研/v3调研_难度.md.
    /// </summary>
    internal static class DifficultyHooks
    {
        public static void Patch(Harmony harmony)
        {
            Try("EnemyManager.Awake", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.Awake));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Awake_Postfix)));
            });
            Try("EnemyManager.AddEnemies", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.AddEnemies));
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(AddEnemies_Prefix)),
                    postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(AddEnemies_Postfix)));
            });
            Try("EnemyManager.GetEnemies", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.GetEnemies), new[] { typeof(Wave), typeof(int), typeof(int), typeof(int), typeof(bool) });
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(GetEnemies_Postfix)));
            });
            Try("Troll.PickupLoot", () =>
                harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.PickupLoot)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(PickupLoot_Postfix))));
            Try("Troll.Update", () =>
                harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.Update)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(TrollUpdate_Postfix))));
            var hunterWall = new HarmonyMethod(typeof(DifficultyHooks), nameof(HunterWall_Prefix));
            Try("Troll.TryDamage", () => harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.TryDamage)), prefix: hunterWall));
            Try("Troll.ApplyCollisionDamage", () => harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.ApplyCollisionDamage)), prefix: hunterWall));
            Try("EnemyManager.SpawnWave", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.SpawnWave));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(SpawnWave_Postfix)));
            });
            Try("LandData.GetDayTypeForDay", () =>
            {
                var m = AccessTools.Method(typeof(CycleData.LandData), nameof(CycleData.LandData.GetDayTypeForDay));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(DayType_Postfix)));
            });
            Try("Game.DefeatGreed", () =>
            {
                var m = AccessTools.Method(typeof(Game), nameof(Game.DefeatGreed));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(DefeatGreed_Postfix)));
            });
            Try("EnemyBlueprint.Instantiate", () =>
            {
                var m = AccessTools.Method(typeof(EnemyBlueprint), nameof(EnemyBlueprint.Instantiate));
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Instantiate_Prefix)),
                    postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Instantiate_Postfix)));
            });
            var enter = new HarmonyMethod(typeof(DifficultyHooks), nameof(CaveScope_Prefix));
            var leave = new HarmonyMethod(typeof(DifficultyHooks), nameof(CaveScope_Postfix));
            Try("CaveEnemySpawner.SpawnEnemy(bp)", () =>
                harmony.Patch(AccessTools.Method(typeof(CaveEnemySpawner), nameof(CaveEnemySpawner.SpawnEnemy), new[] { typeof(EnemyBlueprint) }), prefix: enter, postfix: leave));
            Try("CaveEnemySpawner.SpawnEnemycluster", () =>
                harmony.Patch(AccessTools.Method(typeof(CaveEnemySpawner), nameof(CaveEnemySpawner.SpawnEnemycluster)), prefix: enter, postfix: leave));
            Try("CaveCollapseSequence.SpawnEnemy", () =>
                harmony.Patch(AccessTools.Method(typeof(CaveCollapseSequence), nameof(CaveCollapseSequence.SpawnEnemy)), prefix: enter, postfix: leave));

            var speed0 = new HarmonyMethod(typeof(DifficultyHooks), nameof(Speed0_Prefix));
            var speed1 = new HarmonyMethod(typeof(DifficultyHooks), nameof(Speed1_Prefix));
            Try("Mover.SetGoal(x)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) }), prefix: speed1));
            Try("Mover.SetGoal(go)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(GameObject), typeof(float), typeof(float), typeof(Mover.OffsetMode) }), prefix: speed1));
            Try("Mover.SetGoalNoHaglet", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalNoHaglet)), prefix: speed1));
            Try("Mover.SetGoalSpeed", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalSpeed)), prefix: speed0));
            Try("Mover.SetSpeed(s)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float) }), prefix: speed0));
            Try("Mover.SetSpeed(s,d)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float), typeof(int) }), prefix: speed0));

            Try("Farmland.ReceiveFarming", () => harmony.Patch(AccessTools.Method(typeof(Farmland), nameof(Farmland.ReceiveFarming)),
                prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Farm_Prefix)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Farm_Postfix))));
            Try("Deer.HandleOnDeath", () => harmony.Patch(AccessTools.Method(typeof(Deer), nameof(Deer.HandleOnDeath)),
                prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Deer_Prefix)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Deer_Postfix))));
            Try("Merchant.DropCurrency", () => harmony.Patch(AccessTools.Method(typeof(Merchant), nameof(Merchant.DropCurrency)),
                prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Merchant_Prefix))));
        }

        /// <summary>Once per frame from <see cref="DifficultyManager.Tick"/>: closes a cave scope a missed postfix left open and caches the speed multiplier.</summary>
        public static void ResetCaveScope()
        {
            _caveDepth = 0;
            try { _speedMult = DifficultyManager.SpeedMult * NegativeEffects.EnemySpeedMult; }
            catch { _speedMult = 1f; }
        }

        /// <summary>New land/scene: the mover → enemy cache refers to destroyed objects.</summary>
        public static void OnEnemyManagerAwake()
        {
            EnemyMovers.Clear();
            MerchantLast.Clear();
        }

        private static void Try(string name, Action patch)
        {
            try { patch(); }
            catch (Exception ex) { RogueLog.Warn($"[difficulty] patch {name} failed: {ex.Message}"); }
        }

        // ───────────── EnemyManager ─────────────

        private static void Awake_Postfix(EnemyManager __instance) => DifficultyManager.OnEnemyManagerAwake(__instance);

        private static int _origDay, _newDay;
        private static float _origMult, _newMult;
        private static string _tag = "";
        private static bool _extraSpawning;

        /// <summary>AddEnemies(type, curve, targetDay, multiplier, list, ref log): count = curve(targetDay) × multiplier.</summary>
        private static void AddEnemies_Prefix(EnemyType __0, ref int __2, ref float __3, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __4, out int __state)
        {
            __state = -1;
            try
            {
                var crown = DifficultyManager.Active;
                var swarm = DifficultyManager.CountCategory(__0) == 0 ? NegativeEffects.CountMult : 1f;
                var growth = NegativeEffects.GrowthMult;
                if (!crown && swarm <= 1.0001f && growth <= 1.0001f)
                    return;
                __state = __4 != null ? __4.Count : 0;
                _origDay = __2;
                _origMult = __3;

                // 成长速度 (crown) and R2 凶年: stretch the curve's x axis (vanilla difficulties never change it).
                var ramp = DifficultyManager.RampMult * growth;
                if (ramp > 1.0001f && __2 > 0)
                    __2 = Math.Max(__2, Math.Min(DifficultyManager.GrowthMaxDay, Mathf.RoundToInt(__2 * ramp)));

                var tags = growth > 1.0001f ? $" R2x{growth:0.0#}" : "";
                if (swarm > 1.0001f)
                    tags += $" N1x{swarm:0.0#}";
                if (!crown)
                {
                    __3 *= swarm;
                    _newDay = __2;
                    _newMult = __3;
                    _tag = tags + (RunManager.IsNight ? " night" : " day");
                    return;
                }

                var extraSteps = 0;
                if (DifficultyManager.EliteTonight)
                {
                    extraSteps += 1;
                    tags += " elite";
                }
                var red = RunManager.IsRedMoon || RedMoonToday();
                if (red && DifficultyManager.BloodMoonCountSteps > 0)
                {
                    extraSteps += DifficultyManager.BloodMoonCountSteps;
                    tags += " redmoon";
                }
                var m = Plugin.EnemyCountMult.Value * DifficultyManager.CountRatio(__0, extraSteps) * swarm;
                if (DifficultyManager.SleeplessTonight)
                {
                    m *= 1.5f;
                    tags += " sleepless";
                }
                if (_extraSpawning)
                {
                    m *= Plugin.ExtraWaveMult.Value;
                    tags += " extrawave";
                }
                __3 *= m;
                _newDay = __2;
                _newMult = __3;
                _tag = tags + (RunManager.IsNight ? " night" : " day");
            }
            catch (Exception ex)
            {
                RogueLog.Debug("AddEnemies_Prefix: " + ex.Message);
            }
        }

        private static void AddEnemies_Postfix(EnemyType __0, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __4, int __state)
        {
            if (__state < 0 || (!Plugin.LogDifficulty.Value && !_tag.Contains(" N1") && !_tag.Contains(" R2")))
                return;
            try
            {
                var added = (__4 != null ? __4.Count : 0) - __state;
                RogueLog.Info($"[difficulty] AddEnemies {__0} day {_origDay}->{_newDay} mult {_origMult:0.###}->{_newMult:0.###} -> count {added} (crown={DifficultyManager.Level}{_tag})");
            }
            catch (Exception ex) { RogueLog.Debug("AddEnemies_Postfix: " + ex.Message); }
        }

        private static bool RedMoonToday()
        {
            try
            {
                var d = GameAccess.Director;
                return d != null && d.GetDayTypeForDay(d.CurrentDayForSpawning) == Day.DayType.bossDay;
            }
            catch { return false; }
        }

        // ───────────── K8 N3 / K9 R7: extra stealers and crushers appended to a wave ─────────────

        private static bool IsAttackWave(WaveType t) => t is WaveType.Regular or WaveType.BossWave or WaveType.Retaliation;

        private static void GetEnemies_Postfix(Wave __0, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __result)
        {
            try
            {
                if (__result == null || __result.Count == 0 || __0 == null || !IsAttackWave(__0.type))
                    return;
                var stealers = NegativeEffects.ExtraStealers;
                var crushers = 0;
                if (NegativeEffects.ExtraCrushers > 0)
                {
                    var hasCrusher = false;
                    for (var i = 0; i < __result.Count; i++)
                        if (__result[i] != null && __result[i].type == EnemyType.Crusher)
                            hasCrusher = true;
                    if (hasCrusher || RunManager.IsRedMoon || RedMoonToday())
                        crushers = NegativeEffects.ExtraCrushers;
                }
                if (stealers <= 0 && crushers <= 0)
                    return;
                var sample = __result[0];
                var added = new List<string>();
                void Append(EnemyType type, int n)
                {
                    if (n <= 0 || !HasPrefab(type))
                        return;
                    for (var i = 0; i < n; i++)
                        __result.Add(new EnemyBlueprint(type, sample.waveID) { waveType = sample.waveType, trollRetreatAtDawn = sample.trollRetreatAtDawn });
                    added.Add($"{type}+{n}");
                }
                Append(EnemyType.Stealer, stealers);
                Append(EnemyType.Crusher, crushers);
                if (added.Count > 0)
                    RogueLog.Info($"[negative] wave {__0.name} ({__0.type}): {string.Join(" ", added)} -> {__result.Count} enemies");
            }
            catch (Exception ex) { RogueLog.Debug("GetEnemies_Postfix: " + ex.Message); }
        }

        // ───────────── K9 R3 掠夺: a stealer's pickup takes extra coins ─────────────

        private static void PickupLoot_Postfix(Troll __instance, Droppable __0)
        {
            try
            {
                var n = NegativeEffects.ExtraPlunder;
                if (n <= 0 || __instance == null || __instance.Type != EnemyType.Stealer)
                    return;
                var x = __instance.transform.position.x;
                var skip = __0 != null ? __0.GetInstanceID() : 0;
                var coins = GameAccess.FindAll<DroppableCurrency>()
                    .Where(c => c != null && c.GetInstanceID() != skip && c.CurrencyType == CurrencyType.Coins && !c.pickedUp && c.CanBePickedUpByEnemy()
                                && Mathf.Abs(c.transform.position.x - x) <= PlunderRange)
                    .OrderBy(c => Mathf.Abs(c.transform.position.x - x)).Take(n).ToList();
                foreach (var c in coins)
                    c.Fade(0.3f);
                var fromPurse = 0;
                if (coins.Count < n)
                {
                    Player king = null;
                    try { king = GameAccess.Kingdom?.GetNearestPlayer(x); } catch { }
                    if (king != null && Mathf.Abs(king.transform.position.x - x) <= PlunderRange)
                        fromPurse = GameAccess.TakeCoins(king, n - coins.Count);
                }
                RogueLog.Info($"[negative] R3 plunder: stealer@{x:F0} took {coins.Count} ground coins + {fromPurse} from the purse (x{n})");
            }
            catch (Exception ex) { RogueLog.Debug("PickupLoot_Postfix: " + ex.Message); }
        }

        private const float PlunderRange = 6f;

        // ───────────── K9 R9 王冠猎手: hunters chase the monarch and leave walls alone ─────────────

        private static void TagHunter(Enemy e)
        {
            if (e == null || !NegativeEffects.WantsHunter || IsBossOrCrusher(e.Type) || e.GetComponent<Troll>() == null)
                return;
            NegativeEffects.Hunters[e.gameObject.GetInstanceID()] = 0f;
            RogueLog.Info($"[negative] R9 crown hunter tagged: {e.Type} ({NegativeEffects.Hunters.Count}/{NegativeEffects.HunterCount} tonight)");
        }

        private static void TrollUpdate_Postfix(Troll __instance)
        {
            if (NegativeEffects.Hunters.Count == 0 || __instance == null)
                return;
            try
            {
                var id = __instance.gameObject.GetInstanceID();
                if (!NegativeEffects.Hunters.TryGetValue(id, out var next) || Time.time < next)
                    return;
                NegativeEffects.Hunters[id] = Time.time + 0.5f;
                var d = __instance.Damageable;
                if (d != null && d.isDead)
                {
                    NegativeEffects.Hunters.Remove(id);
                    return;
                }
                var king = GameAccess.Kingdom?.GetNearestPlayer(__instance.transform.position.x);
                if (king == null)
                    return;
                var kx = king.transform.position.x;
                __instance.targX = kx;
                __instance._mover?.SetGoal(kx, __instance.WalkSpeed);
            }
            catch (Exception ex) { RogueLog.Debug("TrollUpdate_Postfix: " + ex.Message); }
        }

        private static bool HunterWall_Prefix(Troll __instance, Damageable __0)
        {
            if (NegativeEffects.Hunters.Count == 0 || __instance == null || __0 == null)
                return true;
            try
            {
                return !NegativeEffects.Hunters.ContainsKey(__instance.gameObject.GetInstanceID()) || __0.GetComponent<Wall>() == null;
            }
            catch { return true; }
        }

        // ───────────── crown 19: extra small wave after every regular wave; K9 R10 extra waves ─────────────

        private sealed class PendingWave
        {
            public Wave Wave;
            public int TargetDay, MultiplierDay, DaysOnIsland;
            public Side Side;
            public float Due;
            /// <summary>R10 传送门增生 wave: full size, not tied to crown 19.</summary>
            public bool Portal;
        }

        private static readonly List<PendingWave> Pending = new();

        private static void SpawnWave_Postfix(Wave __0, int __1, int __2, int __3, Side __4, bool __result)
        {
            try
            {
                if (!__result || _extraSpawning || _portalSpawning || __0 == null || __0.type != WaveType.Regular)
                    return;
                if (NegativeEffects.PortalWavesTonight == 0 && NegativeEffects.ExtraPortalWaves > 0)
                {
                    var n = NegativeEffects.ExtraPortalWaves;
                    NegativeEffects.PortalWavesTonight = n;
                    for (var i = 0; i < n; i++)
                        Pending.Add(new PendingWave
                        {
                            Wave = __0, TargetDay = __1, MultiplierDay = __2, DaysOnIsland = __3, Side = FarSide(),
                            Due = Time.time + 15f + 10f * i, Portal = true,
                        });
                    RogueLog.Info($"[negative] R10 portal waves queued: {n} x {__0.name} day {__1} side {FarSide()}");
                }
                if (!DifficultyManager.ExtraWaveActive)
                    return;
                Pending.Add(new PendingWave
                {
                    Wave = __0, TargetDay = __1, MultiplierDay = __2, DaysOnIsland = __3, Side = __4,
                    Due = Time.time + Math.Max(1f, Plugin.ExtraWaveDelay.Value),
                });
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] extra wave queued: {__0.name} day {__1} side {__4} in {Plugin.ExtraWaveDelay.Value:0}s (x{Plugin.ExtraWaveMult.Value:0.##})");
            }
            catch (Exception ex) { RogueLog.Debug("SpawnWave_Postfix: " + ex.Message); }
        }

        /// <summary>Spawns due extra waves (game time, so a paused game waits).</summary>
        public static void Tick()
        {
            NegativeEffects.Tick();
            if (Pending.Count == 0)
                return;
            if (!DifficultyManager.ExtraWaveActive)
                Pending.RemoveAll(p => !p.Portal);
            if (Pending.Count == 0 || !GameAccess.IsPlaying)
                return;
            var em = GameAccess.Mgr?.enemies;
            if (em == null)
                return;
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var p = Pending[i];
                if (Time.time < p.Due)
                    continue;
                Pending.RemoveAt(i);
                if (p.Portal)
                {
                    _portalSpawning = true;
                    try
                    {
                        var ok = em.SpawnWave(p.Wave, p.TargetDay, p.MultiplierDay, p.DaysOnIsland, p.Side, true);
                        RogueLog.Info($"[negative] R10 portal wave spawned: {p.Wave?.name} side {p.Side} ok={ok}");
                        if (ok)
                            RunManager.Push("传送门增生：远处又涌来一波敌人", new Color(0.95f, 0.3f, 0.35f), 5f);
                    }
                    catch (Exception ex) { RogueLog.Warn("R10 portal wave failed: " + ex.Message); }
                    finally { _portalSpawning = false; }
                    continue;
                }
                _extraSpawning = true;
                try
                {
                    var ok = em.SpawnWave(p.Wave, p.TargetDay, p.MultiplierDay, p.DaysOnIsland, p.Side, false);
                    RogueLog.Info($"[difficulty] extra wave spawned: {p.Wave?.name} side {p.Side} ok={ok}");
                    if (ok)
                        RunManager.Push("余波：又一小股敌人来袭", new Color(0.9f, 0.4f, 0.4f), 5f);
                }
                catch (Exception ex) { RogueLog.Warn("extra wave failed: " + ex.Message); }
                finally { _extraSpawning = false; }
            }
        }

        private static bool _portalSpawning;

        /// <summary>The side whose farthest live portal is farther from the castle (R10's "最远处").</summary>
        private static Side FarSide()
        {
            try
            {
                var castleX = GameAccess.Kingdom?.castle != null ? GameAccess.Kingdom.castle.transform.position.x : 0f;
                float left = 0f, right = 0f;
                foreach (var p in GameAccess.FindAll<Portal>())
                {
                    if (p == null || p.state == Portal.State.Destroyed)
                        continue;
                    var dx = p.transform.position.x - castleX;
                    if (dx < 0f)
                        left = Math.Max(left, -dx);
                    else
                        right = Math.Max(right, dx);
                }
                return left > right ? Side.Left : Side.Right;
            }
            catch { return Side.Right; }
        }

        // ───────────── blood moon interval ─────────────

        private const int TableDays = 520;
        private static int MinInterval => DifficultyManager.BloodMoonMinInterval;
        private static bool _building;
        private static readonly Dictionary<string, Day.DayType[]> Tables = new();

        /// <summary>Called when the crown level/config/land changes: the cached blood-moon tables are rebuilt on demand.</summary>
        public static void OnLevelChanged()
        {
            Tables.Clear();
            Pending.Clear();
        }

        private static void DayType_Postfix(CycleData.LandData __instance, int __0, ref Day.DayType __result)
        {
            if (_building)
                return;
            try
            {
                var delta = DifficultyManager.BloodMoonDelta;
                var allRed = DifficultyManager.DoubleKingNightHere;
                var rush = NegativeEffects.BloodMoonExtraDelta;
                if ((delta <= 0 && !allRed && rush <= 0) || __0 < 0 || __0 >= TableDays || __instance == null)
                    return;
                __result = (rush > 0 && !allRed ? Rushed(__instance, delta, rush, NegativeEffects.BloodRushAnchor) : Table(__instance, delta, allRed))[__0];
            }
            catch (Exception ex)
            {
                RogueLog.Debug("DayType_Postfix: " + ex.Message);
            }
        }

        private static Day.DayType[] Vanilla(CycleData.LandData land)
        {
            var v = new Day.DayType[TableDays];
            _building = true;
            try
            {
                for (var d = 0; d < TableDays; d++)
                    v[d] = land.GetDayTypeForDay(d);
            }
            finally { _building = false; }
            return v;
        }

        private static bool Fixed(Day.DayType t) => t == Day.DayType.firstDay || t == Day.DayType.firstDayOfSeason;

        /// <summary>
        /// Blood-moon days of this land with intervals shortened by <paramref name="delta"/>: every vanilla blood-moon run is cancelled and a new chain is
        /// laid out — the next run comes (vanilla gap around that point − delta, at least 3) days after the previous one. Season/first days are never touched.
        /// </summary>
        private static Day.DayType[] Table(CycleData.LandData land, int delta, bool allRed)
        {
            var key = $"{land.Pointer}/{delta}/{allRed}/{MinInterval}";
            if (Tables.TryGetValue(key, out var cached))
                return cached;

            var v = Vanilla(land);
            var n = (Day.DayType[])v.Clone();
            var runs = new List<(int start, int len)>();
            for (var d = 0; d < TableDays; d++)
            {
                if (v[d] != Day.DayType.bossDay)
                    continue;
                var s = d;
                while (d + 1 < TableDays && v[d + 1] == Day.DayType.bossDay)
                    d++;
                runs.Add((s, d - s + 1));
            }

            if (allRed)
            {
                for (var d = 1; d < TableDays; d++)
                    if (v[d] == Day.DayType.normalDay)
                        n[d] = Day.DayType.bossDay;
            }
            else
            {
                foreach (var r in runs)
                    for (var i = 0; i < r.len; i++)
                        n[r.start + i] = Day.DayType.normalDay;
                var cur = 0;
                var guard = 0;
                while (guard++ < 2000)
                {
                    var ni = runs.FindIndex(r => r.start > cur);
                    if (ni < 0)
                        break;
                    var next = runs[ni];
                    var prevEnd = 0;
                    foreach (var r in runs)
                        if (r.start <= cur)
                            prevEnd = r.start + r.len - 1;
                    var gap = next.start - prevEnd;
                    var pos = cur + Math.Max(MinInterval, gap - delta);
                    while (pos < TableDays && Fixed(v[pos]))
                        pos++;
                    if (pos >= TableDays)
                        break;
                    for (var i = 0; i < next.len && pos + i < TableDays; i++)
                        if (!Fixed(v[pos + i]))
                            n[pos + i] = Day.DayType.bossDay;
                    cur = pos + next.len - 1;
                }
            }
            Tables[key] = n;
            return n;
        }

        /// <summary>
        /// K9 R6 血月频繁: blood moons from <paramref name="anchor"/> on (the spawn day the curse was drawn) come <paramref name="rush"/> days earlier
        /// each, still at least <see cref="MinInterval"/> apart; everything before the anchor keeps the crown table.
        /// </summary>
        private static Day.DayType[] Rushed(CycleData.LandData land, int delta, int rush, int anchor)
        {
            var key = $"{land.Pointer}/{delta}/rush{rush}@{anchor}/{MinInterval}";
            if (Tables.TryGetValue(key, out var cached))
                return cached;

            var old = Table(land, delta, false);
            var n = (Day.DayType[])old.Clone();
            var prevOldEnd = 0;
            var runs = new List<(int start, int len)>();
            for (var d = 0; d < TableDays; d++)
            {
                if (old[d] != Day.DayType.bossDay)
                    continue;
                var s = d;
                while (d + 1 < TableDays && old[d + 1] == Day.DayType.bossDay)
                    d++;
                if (s >= anchor)
                    runs.Add((s, d - s + 1));
                else
                    prevOldEnd = d;
            }
            foreach (var r in runs)
                for (var i = 0; i < r.len; i++)
                    n[r.start + i] = Day.DayType.normalDay;
            var cur = prevOldEnd;
            foreach (var r in runs)
            {
                var gap = r.start - prevOldEnd;
                var pos = Math.Max(anchor, cur + Math.Max(MinInterval, gap - rush));
                while (pos < TableDays && Fixed(old[pos]))
                    pos++;
                if (pos >= TableDays)
                    break;
                for (var i = 0; i < r.len && pos + i < TableDays; i++)
                    if (!Fixed(old[pos + i]))
                        n[pos + i] = Day.DayType.bossDay;
                cur = pos + r.len - 1;
                prevOldEnd = r.start + r.len - 1;
            }
            Tables[key] = n;
            return n;
        }

        /// <summary>[difficulty] blood-moon days 1-120: vanilla vs what the game will use now (verifies the interval change).</summary>
        public static void DumpBloodMoons()
        {
            try
            {
                var land = GameAccess.Director?.LandCycleData;
                if (land == null)
                {
                    RogueLog.Info("[difficulty] bloodMoon: no LandCycleData yet");
                    return;
                }
                var van = new List<int>();
                var mod = new List<int>();
                _building = true;
                try
                {
                    for (var d = 1; d <= 120; d++)
                        if (land.GetDayTypeForDay(d) == Day.DayType.bossDay)
                            van.Add(d);
                }
                finally { _building = false; }
                for (var d = 1; d <= 120; d++)
                    if (land.GetDayTypeForDay(d) == Day.DayType.bossDay)
                        mod.Add(d);
                string Gaps(List<int> l) => l.Count < 2 ? "-" : string.Join(",", l.Zip(l.Skip(1), (a, b) => b - a).Take(10));
                var dir = GameAccess.Director;
                RogueLog.Info($"[difficulty] bloodMoon days(1-120) vanilla=[{string.Join(",", van)}] gaps({Gaps(van)}); now=[{string.Join(",", mod)}] gaps({Gaps(mod)}) " +
                              $"delta=-{DifficultyManager.BloodMoonDelta} R6=-{NegativeEffects.BloodMoonExtraDelta}@{NegativeEffects.BloodRushAnchor} doubleKingNight={DifficultyManager.DoubleKingNightHere} " +
                              $"currentSpawnDay={dir?.CurrentDayForSpawning} totalDaysInReign={dir?.TotalDaysInReign} islandDay={dir?.CurrentIslandDays}");
            }
            catch (Exception ex) { RogueLog.Warn("DumpBloodMoons: " + ex.Message); }
        }

        // ───────────── enemy spawn: flat health bonus + 巢穴 cave upgrades ─────────────

        private static int _caveDepth;
        private static readonly HashSet<EnemyType> LoggedCaveTypes = new();

        private static void CaveScope_Prefix() => _caveDepth++;

        private static void CaveScope_Postfix()
        {
            if (_caveDepth > 0)
                _caveDepth--;
        }

        private static bool IsBossOrCrusher(EnemyType t) =>
            t is EnemyType.Boss or EnemyType.KillerBoss or EnemyType.BossWithStealer or EnemyType.GauntletBoss or EnemyType.Crusher or EnemyType.Object;

        private static bool HasPrefab(EnemyType t)
        {
            try { return GameAccess.Mgr?.enemies?.GetPrefab(t) != null; }
            catch { return false; }
        }

        private static EnemyType StrongType() =>
            Enum.TryParse<EnemyType>(DifficultyConfig.CaveStrongType.Value?.Trim(), true, out var t) ? t : EnemyType.ToughTroll;

        private static EnemyType TopType()
        {
            foreach (var name in (DifficultyConfig.CaveTopTypes.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (Enum.TryParse<EnemyType>(name, true, out var t) && HasPrefab(t))
                    return t;
            return StrongType();
        }

        /// <summary>Inside a cave spawn the shared blueprint's type is swapped for this one call and restored in the postfix (normalEnemyBlueprint is reused).</summary>
        private static void Instantiate_Prefix(EnemyBlueprint __instance, out int __state)
        {
            __state = -1;
            if (__instance == null)
                return;
            if (_caveDepth <= 0)
            {
                EliteSwap(__instance, ref __state);
                return;
            }
            try
            {
                if (!DifficultyManager.Active)
                    return;
                var from = __instance.type;
                if (from != EnemyType.TrollWeak && from != EnemyType.TrollMedium)
                {
                    if (LoggedCaveTypes.Add(from))
                        RogueLog.Info($"[difficulty] cave spawn of {from} left as is (only small trolls are upgraded)");
                    return;
                }
                var roll = DifficultyManager.RollCaveUpgrade();
                if (roll == 0)
                    return;
                var to = roll == 2 ? TopType() : StrongType();
                if (to == from || !HasPrefab(to))
                    return;
                __state = (int)from;
                __instance.type = to;
                RogueLog.Info($"[difficulty] cave spawn upgraded: {from} -> {to}{(roll == 2 ? " (top)" : "")} (crown={DifficultyManager.EffectiveLevel})");
            }
            catch (Exception ex) { RogueLog.Debug("Instantiate_Prefix: " + ex.Message); }
        }

        /// <summary>K9 R5 精英化: outside caves, a night small-troll spawn becomes the cave "strong" type with 10% per stack.</summary>
        private static void EliteSwap(EnemyBlueprint bp, ref int state)
        {
            try
            {
                var chance = NegativeEffects.EliteChance;
                if (chance <= 0f || !RunManager.IsNight)
                    return;
                var from = bp.type;
                if (from != EnemyType.TrollWeak && from != EnemyType.TrollMedium)
                    return;
                if (UnityEngine.Random.value >= chance)
                    return;
                var to = StrongType();
                if (to == from || !HasPrefab(to))
                    return;
                state = (int)from;
                bp.type = to;
                RogueLog.Info($"[negative] R5 elite spawn: {from} -> {to} ({chance:P0})");
            }
            catch (Exception ex) { RogueLog.Debug("EliteSwap: " + ex.Message); }
        }

        private static void Instantiate_Postfix(EnemyBlueprint __instance, Enemy __result, int __state)
        {
            try
            {
                if (__state >= 0 && __instance != null)
                    __instance.type = (EnemyType)__state;
                if (__result == null)
                    return;
                TagHunter(__result);
                var bonus = DifficultyManager.HealthBonus;
                if (IsBossOrCrusher(__result.Type))
                    return;
                var skin = NegativeEffects.HardSkinChance;
                if (skin > 0f && (skin >= 1f || UnityEngine.Random.value < skin))
                {
                    bonus++;
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[negative] N2 hard skin: {__result.Type} +1 hp");
                }
                if (bonus <= 0)
                    return;
                var d = __result.Damageable ?? __result.GetComponent<Damageable>();
                if (d == null || !d.useHitPoints || d.isDead)
                    return;
                var before = d.hitPoints;
                // Only the live hit points: initialHitPoints sits on the pooled object and OnDisable restores hp from it.
                d.hitPoints = before + bonus;
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[difficulty] enemy {__result.Type} hp {before} -> {d.hitPoints}");
            }
            catch (Exception ex) { RogueLog.Debug("Instantiate_Postfix: " + ex.Message); }
        }

        // ───────────── 疾行: enemy walking speed ─────────────

        private static float _speedMult = 1f;
        private static readonly Dictionary<int, bool> EnemyMovers = new();

        private static bool IsEnemyMover(Mover m)
        {
            var id = m.GetInstanceID();
            if (EnemyMovers.TryGetValue(id, out var yes))
                return yes;
            if (EnemyMovers.Count > 8192)
                EnemyMovers.Clear();
            yes = m.GetComponent<Enemy>() != null;
            EnemyMovers[id] = yes;
            return yes;
        }

        private static int _speedLogs;

        /// <summary>Diagnostics (LogDamage): the first 40 enemy speed rewrites, so the multiplier can be verified in the log.</summary>
        private static void LogSpeed(Mover m, float from, float to)
        {
            if (_speedLogs >= 40 || Plugin.LogDamage == null || !Plugin.LogDamage.Value)
                return;
            _speedLogs++;
            RogueLog.Info($"[difficulty] speed {m.name} {from:0.###} -> {to:0.###} (x{_speedMult:0.00})");
        }

        /// <summary>Speed is the first argument (SetSpeed / SetGoalSpeed).</summary>
        private static void Speed0_Prefix(Mover __instance, ref float __0)
        {
            if (_speedMult <= 1.0001f || __instance == null)
                return;
            try
            {
                if (IsEnemyMover(__instance))
                {
                    LogSpeed(__instance, __0, __0 * _speedMult);
                    __0 *= _speedMult;
                }
            }
            catch { }
        }

        /// <summary>Speed is the second argument (SetGoal / SetGoalNoHaglet).</summary>
        private static void Speed1_Prefix(Mover __instance, ref float __1)
        {
            if (_speedMult <= 1.0001f || __instance == null)
                return;
            try
            {
                if (IsEnemyMover(__instance))
                {
                    LogSpeed(__instance, __1, __1 * _speedMult);
                    __1 *= _speedMult;
                }
            }
            catch { }
        }

        // ───────────── 拮据: economy cuts at the vanilla payout points ─────────────

        private static void Farm_Prefix(Farmland __instance, out int __state)
        {
            __state = -1;
            try
            {
                var shortChance = NegativeEffects.FarmShortChance;
                if (__instance == null || (DifficultyManager.EconomyCut <= 0f && shortChance <= 0f) || __instance.yieldCurrencyType != CurrencyType.Coins)
                    return;
                __state = __instance.coinYield;
                var y = DifficultyManager.EconomyCut > 0f ? DifficultyManager.CutDrop(__state) : __state;
                if (shortChance > 0f && y > 1 && UnityEngine.Random.value < shortChance)
                {
                    y--;
                    RogueLog.Info($"[negative] N8 poor harvest: farm {__state} -> {y} ({shortChance:P0})");
                }
                __instance.coinYield = y;
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] economy farm {__state} -> {__instance.coinYield}");
            }
            catch (Exception ex) { RogueLog.Debug("Farm_Prefix: " + ex.Message); }
        }

        private static void Farm_Postfix(Farmland __instance, int __state)
        {
            if (__state >= 0 && __instance != null)
                __instance.coinYield = __state;
        }

        private static void Deer_Prefix(Deer __instance, out int __state)
        {
            __state = -1;
            try
            {
                if (__instance == null || DifficultyManager.EconomyCut <= 0f)
                    return;
                __state = __instance.numCoinsDropped;
                __instance.numCoinsDropped = DifficultyManager.CutDrop(__state);
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] economy deer {__state} -> {__instance.numCoinsDropped}");
            }
            catch (Exception ex) { RogueLog.Debug("Deer_Prefix: " + ex.Message); }
        }

        private static void Deer_Postfix(Deer __instance, int __state)
        {
            if (__state >= 0 && __instance != null)
                __instance.numCoinsDropped = __state;
        }

        /// <summary>Merchant visits drop one coin per call; the first coin of a visit (no drop by this merchant for 20 s) is always paid.</summary>
        private static readonly Dictionary<int, float> MerchantLast = new();

        private static bool Merchant_Prefix(Merchant __instance)
        {
            try
            {
                if (__instance == null || DifficultyManager.EconomyCut <= 0f || __instance.currencyType != CurrencyType.Coins)
                    return true;
                var id = __instance.GetInstanceID();
                var first = !MerchantLast.TryGetValue(id, out var last) || Time.time - last > 20f;
                MerchantLast[id] = Time.time;
                if (first || !DifficultyManager.WithholdCoin())
                    return true;
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info("[difficulty] economy merchant coin withheld");
                return false;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("Merchant_Prefix: " + ex.Message);
                return true;
            }
        }

        // ───────────── campaign win ─────────────

        private static void DefeatGreed_Postfix(bool __0, float __1)
        {
            try { RunManager.OnGreedDefeated(__0); }
            catch (Exception ex) { RogueLog.Error("DefeatGreed_Postfix: " + ex); }
        }
    }
}
