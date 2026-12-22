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
            P("N2", "坚皮", 5, n => $"{10 * n}% 的小怪生成时血量 +1（普通小怪与弓手）"),
            P("N3", "面具成群", 3, n => $"每波进攻多 {MaskedPerStack * n} 只戴面具的小怪"),
            P("N4", "断弦", 4, n => $"弓手射击间隔 +{5 * n}%"),
            P("N5", "怠工", 4, n => $"工人建造速度 -{5 * n}%"),
            P("N9", "门庭若市", 5, n => $"传送门守卫波次数量 +20%×{n}（至少 +1，只含普通与海滩传送门的防守/接近波）"),
            P("N10", "门隙", 2, n => $"传送门守卫冷却 -{15 * n}%（1 层为原来的 85%，2 层为原来的 70%）"),
            P("N11", "门卫厚皮", 5, n => $"传送门守卫 {20 * n}% 概率生成时生命 +1"),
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
            B("R10", "传送门增生", 2, n => $"每晚第一波普通波次后，远处再涌来 {n} 波，每波数量约为刚才那一波的 20%（替代：额外传送门）"),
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
        public static float HardSkinChance => 0.1f * Stacks("N2");
        public static int ExtraMasked => MaskedPerStack * Stacks("N3");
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
            s.WorkerWorkTimeMult /= Mathf.Max(0.1f, 1f - 0.05f * Stacks("N5"));
            s.PriceSurcharge += 0.1f * Stacks("R4");
            s.WallCorrosion += 0.1f * Stacks("R8");
        }

        // ───────────── drawing ─────────────

        public static bool ChoicePending => RunManager.HasRun && Run.NegativeChoice != null && Run.NegativeChoice.Count > 0;

        /// <summary>The 先见 panel is on screen (a draft offer is shown first).</summary>
        public static bool ChoiceOpen => ChoicePending && !RunManager.OfferOpen;

        /// <summary>A direct negative (no 先见, or the pool had one card) already applied. The popup only confirms it.</summary>
        public static string NoticeText { get; private set; }
        public static string NoticeId { get; private set; }
        public static bool NoticePending => !string.IsNullOrEmpty(NoticeText);

        public static void ConfirmNotice()
        {
            if (!NoticePending)
                return;
            RogueLog.Info($"[negative] notice confirmed {NoticeId}");
            NoticeText = null;
            NoticeId = null;
            DrainQueue();
            RunManager.SaveNow();
        }

        private static string KindKey(NegativeKind k) => k == NegativeKind.Blood ? "blood" : "periodic";
        private static string KindName(NegativeKind k) => k == NegativeKind.Blood ? "血月诅咒" : "定期负面";

        public static bool PeriodicDue(int dawn) => dawn >= FirstPeriodicDawn && dawn % Intervals.NegativeDays() == 0;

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
            if (ChoicePending || NoticePending)
            {
                Run.NegativeQueue.Add(KindKey(kind));
                RogueLog.Info($"[negative] {KindKey(kind)} draw queued ({why})");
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
            var picked = pool[Rng.Next(pool.Count)];
            var reason = LegacyShop.ForesightOwned ? "pool<2" : "no foresight";
            RogueLog.Info($"[negative] draw kind={KindKey(kind)} mode=direct reason={reason} id={picked.Id}");
            Gain(picked, notice: true);
        }

        /// <summary>先见: take option <paramref name="index"/> (0 / 1) of the open choice.</summary>
        public static void Choose(int index, string via = "pad")
        {
            if (!ChoicePending || index < 0 || index >= Run.NegativeChoice.Count)
                return;
            var def = Get(Run.NegativeChoice[index]);
            var other = Run.NegativeChoice.Count > 1 ? Run.NegativeChoice[1 - index] : "-";
            Run.NegativeChoice = new List<string>();
            RogueLog.Info($"[negative] 先见 picked {def?.Id} via={via} (declined {other})");
            if (def != null)
                Gain(def, notice: false);
            DrainQueue();
            RunManager.SaveNow();
        }

        /// <summary>先见重抽：消耗两次普通重抽的次数，并支付当前重抽价格的两倍金币。</summary>
        public static int RerollCost => RunManager.RerollCost * 2;

        public static bool CanRerollChoice
        {
            get
            {
                if (!ChoiceOpen || !RunManager.HasRun || Run.RerollCharges < 2)
                    return false;
                var player = GameAccess.MainPlayer();
                return player?.wallet != null && player.wallet.Coins >= RerollCost;
            }
        }

        public static void RerollChoice()
        {
            if (!ChoiceOpen)
                return;
            if (Run.RerollCharges < 2)
            {
                RunManager.Push("负面重抽需要 2 次重抽次数", Color.red);
                return;
            }
            var player = GameAccess.MainPlayer();
            var cost = RerollCost;
            if (player == null || player.wallet == null || player.wallet.Coins < cost)
            {
                RunManager.Push($"金币不足，负面重抽需要 {cost} 枚", Color.red);
                return;
            }
            var current = Get(Run.NegativeChoice[0]);
            if (current == null)
                return;
            var pool = All.Where(d => d.Kind == current.Kind && Stacks(d.Id) < d.Cap).ToList();
            if (pool.Count < 2)
            {
                RunManager.Push("没有可换的负面效果", Color.red);
                return;
            }
            player.wallet.RemoveCurrency(CurrencyType.Coins, cost);
            Run.RerollCharges -= 2;
            Run.PaidRerolls += 2;
            var a = pool[Rng.Next(pool.Count)];
            pool.Remove(a);
            var b = pool[Rng.Next(pool.Count)];
            Run.NegativeChoice = new List<string> { a.Id, b.Id };
            RogueLog.Info($"[negative] 先见 reroll cost={cost} charges={Run.RerollCharges}: {a.Id} {a.Name} / {b.Id} {b.Name}");
            RunManager.SaveNow();
        }

        private static void DrainQueue()
        {
            if (!RunManager.HasRun || Run.NegativeQueue == null || Run.NegativeQueue.Count == 0 || ChoicePending || NoticePending)
                return;
            var next = Run.NegativeQueue[0];
            Run.NegativeQueue.RemoveAt(0);
            Draw(next == "blood" ? NegativeKind.Blood : NegativeKind.Periodic, "queued");
        }

        /// <summary>Adds one stack of each listed id (Ctrl+Alt+F8). Ids already at their cap are skipped.</summary>
        /// <summary>把某个负面收回到 <paramref name="keep"/> 层。只用于调试。</summary>
        public static void DebugRevokeDown(string id, int keep)
        {
            if (!RunManager.HasRun || Run.Negatives == null)
                return;
            var left = Stacks(id);
            for (var i = Run.Negatives.Count - 1; i >= 0 && left > keep; i--)
            {
                if (Run.Negatives[i].Id != id)
                    continue;
                Run.Negatives.RemoveAt(i);
                left--;
            }
            if (left == 0 && Run.NegativeNew != null)
                Run.NegativeNew.Remove(id);
            RunManager.RebuildStats();
            RogueLog.Info($"[negative] revoke {id} -> {Stacks(id)}");
        }

        public static void DebugGrant(string csv)
        {
            if (!RunManager.HasRun || string.IsNullOrWhiteSpace(csv))
                return;
            foreach (var raw in csv.Split(','))
            {
                var id = raw.Trim();
                if (id.Length == 0)
                    continue;
                var def = Get(id);
                if (def == null)
                {
                    RogueLog.Warn("[negative] grant unknown id " + id);
                    continue;
                }
                if (Stacks(def.Id) >= def.Cap)
                {
                    RogueLog.Info($"[negative] grant {def.Id} skipped (at cap {def.Cap})");
                    continue;
                }
                Gain(def, notice: false);
            }
        }

        private static void Gain(NegativeDef def, bool notice)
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
            if (notice)
            {
                NoticeId = def.Id;
                NoticeText = $"已生效：{def.Name}（{def.Effect(n)}）";
                RogueLog.Info($"[negative] notice OPEN {def.Id} (already applied, confirm to continue)");
            }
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

        // ───────────── N7 wall decay (N6 白日骚扰 was removed; NoonRaidDawn stays in the save and is unused) ─────────────

        /// <summary>From RunManager.OnNightfall.</summary>
        public static void OnNightfall()
        {
            var n = Stacks("N7");
            if (n <= 0)
                return;
            var hit = 0;
            var lost = 0;
            var repair = 0;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead)
                    continue;
                var max = w.GetTotalMaxHitPoints();
                if (max <= 0)
                    continue;
                if (d.hitPoints > 1)
                {
                    var loss = Mathf.CeilToInt(max * 0.1f * n);
                    var after = Math.Max(1, d.hitPoints - loss);
                    lost += d.hitPoints - after;
                    d.hitPoints = after;
                    hit++;
                }
                if (d.hitPoints >= max)
                    continue;
                // Leaving fullyRepaired set keeps the repair job closed, so workers never come back to the wall.
                w.fullyRepaired = false;
                try { w.UpdateGraphics(); }
                catch (Exception ex) { RogueLog.Debug("N7 wall graphics: " + ex.Message); }
                repair++;
            }
            if (repair > 0)
            {
                try { GameAccess.Kingdom?.castle?.ReQueueAllBuildings(); }
                catch (Exception ex) { RogueLog.Debug("N7 requeue: " + ex.Message); }
            }
            RogueLog.Info($"[negative] N7 wall decay: {hit} walls lost {lost} hp ({10 * n}% of max each, min 1 left), repair jobs {repair}");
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
            lines.Add($"<b><color=#FF8A65>定期负面（每 {Intervals.NegativeDays()} 天）</color></b>");
            lines.Add($"  <color=#9E9E9E>定期抽卡每 {Intervals.DraftDays()} 天（16 级王冠使抽卡间隔 +1，负面间隔不变）</color>");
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
