using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KingdomRogue.Core;
using KingdomRogue.Data;
using UnityEngine;

namespace KingdomRogue.Run
{
    internal enum NegativeKind { Periodic, Blood }

    internal sealed class NegativeDef
    {
        public string Id;
        public string Name;
        public NegativeKind Kind;
        public int Cap;
        /// <summary>Total effect text for n stacks.</summary>
        public Func<int, string> Effect;
    }

    /// <summary>
    /// K8 periodic negatives (every 4th dawn from dawn 8, N1–N8) and K9 blood-moon curses (the dawn after each blood moon, R1–R10).
    /// The stacks live in <see cref="RunState.Negatives"/>; the stat ones go through <see cref="Apply"/>, the spawn ones are read by DifficultyHooks,
    /// the rest (N6 noon raid, N7 wall decay) run from here. 先见 (legacy shop) turns each draw into a 1-of-2 choice.
    /// </summary>
    internal static class NegativeEffects
    {
        public const int FirstPeriodicDawn = 8;
        public const int MaskedPerStack = 2;
        private static readonly System.Random Rng = new();

        public static readonly List<NegativeDef> All = new()
        {
            P("N1", "蜂拥", 5, n => $"小怪数量 +{10 * n}%（普通小怪与弓手；偷王冠怪、强力怪、Boss 不变）"),
            P("N2", "坚皮", 5, n => $"{20 * n}% 的小怪生成时血量 +1（普通小怪与弓手）"),
            P("N3", "面具成群", 3, n => $"每波进攻多 {MaskedPerStack * n} 只戴面具的小怪"),
            P("N4", "断弦", 4, n => $"弓手射击间隔 +{5 * n}%"),
            P("N5", "怠工", 3, n => $"工人建造速度 -{10 * n}%"),
            P("N6", "白日骚扰", 3, n => $"每天中午两侧各刷 {n} 只小怪"),
            P("N7", "朽墙", 3, n => $"每晚入夜时城墙失去 {10 * n}% 生命"),
            P("N8", "歉收", 3, n => $"农田每次收获 {15 * n}% 概率少 1 枚（最低 1）"),
            B("R1", "血潮加速", 2, n => $"所有怪物移动速度 +{10 * n}%"),
            B("R2", "凶年", 3, n => $"怪物成长 +{10 * n}%（之后每过一天，等效难度天数多涨 {10 * n}%）"),
            B("R3", "掠夺", 3, n => $"普通小怪（含面具小怪）要抢到 {n + 1} 枚金币才往回跑：前 {n} 枚被它吞掉，打死它时吐出来"),
            B("R4", "苛税", 3, n => $"所有价格 +{10 * n}%（北欧之地弓手和工人用的盾牌固定原价）"),
            B("R5", "精英化", 3, n => $"夜里刷出的小怪 {10 * n}% 换成强力怪"),
            B("R6", "血月频繁", 2, n => $"之后的血月间隔 -{2 * n} 天（最短 {DifficultyManager.BloodMoonMinInterval} 天）"),
            B("R7", "攻城锤", 2, n => $"有碾压者的波次及血月夜的波次碾压者 +{n}"),
            B("R8", "腐蚀", 3, n => $"城墙 {10 * n}% 概率受到双倍伤害"),
            B("R9", "巨怪夜袭", 2, n => $"每晚的进攻波次里多 {n} 只大怪（强力怪，和其他怪一样攻城）"),
            B("R10", "传送门增生", 2, n => $"每晚第一波普通波次后，远处再涌来 {n} 波（替代：额外传送门）"),
        };

        private static NegativeDef P(string id, string name, int cap, Func<int, string> fx) =>
            new() { Id = id, Name = name, Kind = NegativeKind.Periodic, Cap = cap, Effect = fx };

        private static NegativeDef B(string id, string name, int cap, Func<int, string> fx) =>
            new() { Id = id, Name = name, Kind = NegativeKind.Blood, Cap = cap, Effect = fx };

        public static NegativeDef Get(string id) => All.FirstOrDefault(d => d.Id == id);

        private static RunState Run => RunManager.Run;

        public static int Stacks(string id) => RunManager.HasRun && Run.Negatives != null ? Run.Negatives.Count(g => g.Id == id) : 0;

        // ───────────── values read by the hooks ─────────────

        public static float CountMult => 1f + 0.1f * Stacks("N1");
        public static float HardSkinChance => 0.2f * Stacks("N2");
        public static int ExtraMasked => MaskedPerStack * Stacks("N3");
        public static int NoonRaiders => Stacks("N6");
        public static float FarmShortChance => 0.15f * Stacks("N8");
        public static float EnemySpeedMult => 1f + 0.1f * Stacks("R1");
        public static float GrowthMult => 1f + 0.1f * Stacks("R2");
        public static int ExtraPlunder => Stacks("R3");
        public static float EliteChance => 0.1f * Stacks("R5");
        public static int BloodMoonExtraDelta => 2 * Stacks("R6");
        public static int ExtraCrushers => Stacks("R7");
        public static int ExtraPortalWaves => Stacks("R10");

        /// <summary>R6 applies from this spawn day on (0 = the whole island: it was drawn on an earlier island).</summary>
        public static int BloodRushAnchor => RunManager.HasRun && Run.BloodRushLand == GameAccess.CurrentLand ? Run.BloodRushAnchor : 0;

        public static void Apply(RogueStats s)
        {
            if (!RunManager.HasRun)
                return;
            s.ArcherCooldownMult *= 1f + 0.05f * Stacks("N4");
            s.WorkerWorkTimeMult /= Mathf.Max(0.1f, 1f - 0.1f * Stacks("N5"));
            s.PriceSurcharge += 0.1f * Stacks("R4");
            s.WallCorrosion += 0.1f * Stacks("R8");
        }

        // ───────────── drawing ─────────────

        public static bool ChoicePending => RunManager.HasRun && Run.NegativeChoice != null && Run.NegativeChoice.Count > 0;

        /// <summary>The 先见 panel is on screen (a draft offer is shown first).</summary>
        public static bool ChoiceOpen => ChoicePending && !RunManager.OfferOpen;

        private static string KindKey(NegativeKind k) => k == NegativeKind.Blood ? "blood" : "periodic";
        private static string KindName(NegativeKind k) => k == NegativeKind.Blood ? "血月诅咒" : "定期负面";

        public static bool PeriodicDue(int dawn) => dawn >= FirstPeriodicDawn && dawn % Math.Max(1, Plugin.DraftEveryNDawns.Value) == 0;

        public static int NextPeriodicDawn(int dawn)
        {
            var d = dawn + 1;
            while (!PeriodicDue(d))
                d++;
            return d;
        }

        /// <summary>From RunManager.OnDawn after the dawn count went up.</summary>
        public static void OnDawn(int dawn, bool survivedRedMoon)
        {
            PortalWavesTonight = 0;
            if (PeriodicDue(dawn))
                Draw(NegativeKind.Periodic, $"dawn {dawn}");
            if (survivedRedMoon)
                Draw(NegativeKind.Blood, $"blood moon survived (dawn {dawn})");
        }

        public static void Draw(NegativeKind kind, string why)
        {
            if (!RunManager.HasRun)
                return;
            if (ChoicePending)
            {
                Run.NegativeQueue.Add(KindKey(kind));
                RogueLog.Info($"[negative] {KindKey(kind)} draw queued behind the open 先见 choice ({why})");
                RunManager.MarkDirty();
                return;
            }
            var pool = All.Where(d => d.Kind == kind && Stacks(d.Id) < d.Cap).ToList();
            if (pool.Count == 0)
            {
                RogueLog.Info($"[negative] {KindKey(kind)} pool exhausted: every effect is at its cap ({why})");
                return;
            }
            if (LegacyShop.ForesightOwned && pool.Count >= 2)
            {
                var a = pool[Rng.Next(pool.Count)];
                pool.Remove(a);
                var b = pool[Rng.Next(pool.Count)];
                Run.NegativeChoice = new List<string> { a.Id, b.Id };
                RogueLog.Info($"[negative] 先见 choice ({KindKey(kind)}, {why}): {a.Id} {a.Name} / {b.Id} {b.Name}");
                RunManager.SaveNow();
                return;
            }
            Gain(pool[Rng.Next(pool.Count)]);
        }

        /// <summary>先见: take option <paramref name="index"/> (0 / 1) of the open choice.</summary>
        public static void Choose(int index)
        {
            if (!ChoicePending || index < 0 || index >= Run.NegativeChoice.Count)
                return;
            var def = Get(Run.NegativeChoice[index]);
            var other = Run.NegativeChoice.Count > 1 ? Run.NegativeChoice[1 - index] : "-";
            Run.NegativeChoice = new List<string>();
            RogueLog.Info($"[negative] 先见 picked {def?.Id} (declined {other})");
            if (def != null)
                Gain(def);
            if (Run.NegativeQueue.Count > 0)
            {
                var next = Run.NegativeQueue[0];
                Run.NegativeQueue.RemoveAt(0);
                Draw(next == "blood" ? NegativeKind.Blood : NegativeKind.Periodic, "queued");
            }
            RunManager.SaveNow();
        }

        private static void Gain(NegativeDef def)
        {
            var day = Run.DawnCount;
            Run.Negatives.Add(new NegativeGain { Id = def.Id, Day = day });
            if (!Run.NegativeNew.Contains(def.Id))
                Run.NegativeNew.Add(def.Id);
            if (def.Id == "R6")
            {
                Run.BloodRushAnchor = GameAccess.Director?.CurrentDayForSpawning ?? 0;
                Run.BloodRushLand = GameAccess.CurrentLand;
            }
            var n = Stacks(def.Id);
            RunManager.RebuildStats();
            RogueLog.Info($"[negative] {def.Id} {def.Name} -> {n}/{def.Cap} (day {day})");
            var color = def.Kind == NegativeKind.Blood ? new Color(0.95f, 0.3f, 0.35f) : new Color(1f, 0.55f, 0.35f);
            RunManager.Push($"{KindName(def.Kind)}：{def.Name} {n}/{def.Cap}（{def.Effect(n)}）", color, 9f);
            RunManager.SaveNow();
        }

        /// <summary>Details panel closed: the 「新」 marks were seen.</summary>
        public static void ClearNew()
        {
            if (RunManager.HasRun && Run.NegativeNew.Count > 0)
            {
                Run.NegativeNew.Clear();
                RunManager.MarkDirty();
            }
        }

        public static void DebugDraw(NegativeKind kind)
        {
            if (!RunManager.HasRun)
                return;
            RogueLog.Info($"Debug: draw {KindKey(kind)} negative now");
            Draw(kind, "debug hotkey");
        }

        // ───────────── N6 noon raid / N7 wall decay ─────────────

        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying || !GameAccess.HasAuthority || NoonRaiders <= 0 || Run.NoonRaidDawn == Run.DawnCount)
                return;
            var dir = GameAccess.Director;
            if (dir == null || !dir.IsDaytime)
                return;
            float now, noon;
            try
            {
                now = dir.currentTime;
                noon = (dir.dayStart + dir.dayEnd) / 2f;
            }
            catch { return; }
            if (now < noon)
                return;
            Run.NoonRaidDawn = Run.DawnCount;
            RunManager.MarkDirty();
            NoonRaid(NoonRaiders);
        }

        private static void NoonRaid(int perSide)
        {
            var em = GameAccess.Mgr?.enemies;
            if (em == null)
                return;
            try
            {
                if (em.GetPrefab(EnemyType.TrollWeak) == null)
                {
                    RogueLog.Info("[negative] N6 noon raid skipped: no small troll prefab on this land");
                    return;
                }
                var castleX = GameAccess.Kingdom?.castle != null ? GameAccess.Kingdom.castle.transform.position.x : 0f;
                var portals = GameAccess.FindAll<Portal>()
                    .Where(p => p != null && p.type == Portal.Type.Regular && p.state != Portal.State.Destroyed && p.state != Portal.State.Crumbled)
                    .ToList();
                var spawned = 0;
                var where = new List<string>();
                var waves = 0;
                foreach (var side in new[] { -1f, 1f })
                {
                    if (Systems.DifficultyHooks.SpawnNoonWave(side < 0 ? Side.Left : Side.Right, perSide))
                    {
                        waves++;
                        spawned += perSide;
                        where.Add($"{(side < 0 ? "L" : "R")}(portal wave)");
                        continue;
                    }
                    var portal = portals.Where(p => Mathf.Sign(p.transform.position.x - castleX) == side)
                        .OrderBy(p => Mathf.Abs(p.transform.position.x - castleX)).FirstOrDefault();
                    var pos = portal != null ? portal.transform.position - new Vector3(side * 2f, 0f, 0f) : new Vector3(castleX + side * 60f, GameAccess.GroundY(), 0f);
                    var parent = portal != null && portal.transform.parent != null ? portal.transform.parent : GameAccess.GameLayer();
                    where.Add($"{(side < 0 ? "L" : "R")}@{pos.x:F0}{(portal != null ? "(portal)" : "(edge)")}");
                    for (var i = 0; i < perSide; i++)
                    {
                        var bp = new EnemyBlueprint(EnemyType.TrollWeak, 0u) { waveType = WaveType.EventWave, trollRetreatAtDawn = true };
                        var e = bp.Instantiate(pos + new Vector3(UnityEngine.Random.Range(-1f, 1f), 0f, 0f), parent);
                        if (e == null)
                            continue;
                        spawned++;
                        e.shouldRetreat = false;
                        e.retreatAtDawn = true;
                        NoonRaiderIds.Add(e.gameObject.GetInstanceID());
                        try
                        {
                            em.AddEnemy(e);
                            if (e.GetComponent<Troll>() is { } t)
                            {
                                t.targX = castleX;
                                t._mover?.SetGoal(castleX, t.WalkSpeed);
                            }
                        }
                        catch (Exception ex) { RogueLog.Debug("N6 fallback raider: " + ex.Message); }
                    }
                }
                RogueLog.Info($"[negative] N6 noon raid: {spawned} small trolls ({perSide}/side, {waves} as vanilla portal waves) at {string.Join(", ", where)}");
                if (spawned > 0)
                    RunManager.Push($"白日骚扰：两侧各有 {perSide} 只小怪来袭", new Color(1f, 0.55f, 0.35f), 6f);
            }
            catch (Exception ex) { RogueLog.Warn("[negative] N6 noon raid failed: " + ex.Message); }
        }

        /// <summary>
        /// N6 raiders spawned this afternoon (instance ids). Daytime trolls would otherwise turn back to the portal (Troll.ShouldRetreat);
        /// DifficultyHooks keeps them attacking until nightfall, after which they are ordinary night trolls that retreat at the next dawn.
        /// </summary>
        public static readonly HashSet<int> NoonRaiderIds = new();
        /// <summary>Wave ids of this afternoon's N6 portal waves; their trolls join <see cref="NoonRaiderIds"/> as they spawn.</summary>
        public static readonly HashSet<uint> NoonWaveIds = new();

        /// <summary>From RunManager.OnNightfall.</summary>
        public static void OnNightfall()
        {
            NoonRaiderIds.Clear();
            NoonWaveIds.Clear();
            var n = Stacks("N7");
            if (n <= 0)
                return;
            var hit = 0;
            var lost = 0;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead || d.hitPoints <= 1)
                    continue;
                var loss = Mathf.CeilToInt(w.GetTotalMaxHitPoints() * 0.1f * n);
                var after = Math.Max(1, d.hitPoints - loss);
                lost += d.hitPoints - after;
                d.hitPoints = after;
                hit++;
            }
            RogueLog.Info($"[negative] N7 wall decay: {hit} walls lost {lost} hp ({10 * n}% of max each, min 1 left)");
        }

        // ───────────── R9 night bruisers / R10 extra waves (state for DifficultyHooks) ─────────────

        private static int _bruiserDawn = -1;
        private static int _bruisersSent;

        /// <summary>R9: bruisers still to be added to tonight's attack waves (one batch per night, counted by the dawn number).</summary>
        public static int BruisersLeftTonight()
        {
            if (!RunManager.HasRun)
                return 0;
            if (_bruiserDawn != Run.DawnCount)
            {
                _bruiserDawn = Run.DawnCount;
                _bruisersSent = 0;
            }
            return Math.Max(0, Stacks("R9") - _bruisersSent);
        }

        public static void BruisersSent(int n) => _bruisersSent += n;

        /// <summary>R10 waves already queued since the last dawn.</summary>
        public static int PortalWavesTonight;

        // ───────────── details page (K16) ─────────────

        private static string NewMark(string id) => RunManager.HasRun && Run.NegativeNew.Contains(id) ? " <color=#FFEB3B><b>新</b></color>" : "";

        private static void Group(List<string> lines, NegativeKind kind)
        {
            var mine = All.Where(d => d.Kind == kind && Stacks(d.Id) > 0).ToList();
            if (mine.Count == 0)
            {
                lines.Add("  <color=#757575>—</color>");
                return;
            }
            foreach (var d in mine)
            {
                var n = Stacks(d.Id);
                var days = string.Join("、", Run.Negatives.Where(g => g.Id == d.Id).Select(g => g.Day));
                lines.Add($"  {d.Id} {d.Name}　<color=#FFB74D>{n}/{d.Cap} 层</color>{NewMark(d.Id)}");
                lines.Add($"      <color=#9E9E9E>{d.Effect(n)}　（获得于第 {days} 天）</color>");
            }
        }

        public static List<string> DescribeLines()
        {
            var lines = new List<string>();
            if (!RunManager.HasRun)
                return lines;
            lines.Add("<b><color=#FF8A65>定期负面（每 4 天）</color></b>");
            Group(lines, NegativeKind.Periodic);
            lines.Add($"  <color=#9E9E9E>下一次定期负面：第 {NextPeriodicDawn(Run.DawnCount)} 天黎明</color>");
            lines.Add("<b><color=#FF5252>血月诅咒</color></b>");
            Group(lines, NegativeKind.Blood);
            var k = DaysToBloodMoon();
            lines.Add(k switch
            {
                < 0 => "  <color=#9E9E9E>距下个血月：60 天内没有</color>",
                0 => "  <color=#FF5252>今晚就是血月</color>",
                _ => $"  <color=#9E9E9E>距下个血月还有 {k} 天</color>",
            });
            if (ChoicePending)
                lines.Add("  <color=#FFEB3B>先见：有一个负面效果等待二选一</color>");
            var coop = DifficultyManager.CoopNow;
            lines.Add("<b><color=#FFB74D>怪物成长</color></b>");
            lines.Add($"  等效难度天数 <b>{DifficultyManager.EquivDays:0.#}</b>（实际第 {GameAccess.Director?.CurrentDayForSpawning ?? 0} 天，按 {DifficultyManager.EquivRatio:0.00} 倍读刷怪曲线）");
            lines.Add($"  <color=#9E9E9E>每过一天 +{DifficultyManager.DayGrowth(coop):0.00} = 王冠 ×{DifficultyManager.RampMult:0.00} × 凶年 ×{GrowthMult:0.0#}" +
                      (coop ? $" × 双人 ×{DifficultyManager.CoopGrowthMult:0.0#}" : "") + "（已累计的不会回退）</color>");
            return lines;
        }

        /// <summary>Days until the next blood-moon night counted from today's spawn day (0 = tonight), -1 when none within 60 days.</summary>
        public static int DaysToBloodMoon()
        {
            try
            {
                var dir = GameAccess.Director;
                if (dir == null)
                    return -1;
                var today = dir.CurrentDayForSpawning;
                for (var k = 0; k <= 60; k++)
                    if (dir.GetDayTypeForDay(today + k) == Day.DayType.bossDay)
                        return k;
            }
            catch { }
            return -1;
        }

        public static string PageText()
        {
            var sb = new StringBuilder();
            foreach (var line in DescribeLines())
                sb.AppendLine(line);
            sb.AppendLine();
            sb.AppendLine("<b><color=#FFB74D>难度管理器（王冠等级效果）</color></b>");
            var crown = DifficultyManager.DetailLines();
            if (crown.Count == 0)
                sb.AppendLine("  <color=#757575>—</color>");
            foreach (var line in crown)
                sb.AppendLine(line);
            return sb.ToString();
        }

        public static string Dump() =>
            $"negatives=[{string.Join(",", All.Where(d => Stacks(d.Id) > 0).Select(d => $"{d.Id}x{Stacks(d.Id)}"))}] choice=[{string.Join(",", Run?.NegativeChoice ?? new List<string>())}] " +
            $"queue=[{string.Join(",", Run?.NegativeQueue ?? new List<string>())}] nextPeriodic={NextPeriodicDawn(Run?.DawnCount ?? 0)} bloodIn={DaysToBloodMoon()}";
    }
}
