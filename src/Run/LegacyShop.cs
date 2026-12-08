using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Systems;
using UnityEngine;

namespace KingdomRogue.Run
{
    internal sealed class LegacyItem
    {
        public string Id;
        public string Name;
        /// <summary>Price of each level (index 0 = level 1); the length is the max level.</summary>
        public int[] Prices;
        /// <summary>Effect text for owning <c>level</c> levels (level 0 = what a single level does).</summary>
        public Func<int, string> Desc;

        public int MaxLevel => Prices.Length;
    }

    /// <summary>Breakdown of the legacy points earned by a finished run.</summary>
    internal sealed class RunResult
    {
        public int Dawns, Cards, Islands;
        public bool Doubled;
        public int CrownLevel;
        public int Total;
        public int Base => Dawns + Cards + Islands;

        public string Describe() =>
            $"获得传承 {Total} 点（黎明 {Dawns} + 卡牌 {Cards} + 岛屿 {Islands}）" +
            (Doubled ? " × 王朝传承 2" : "") +
            $" × 难度加成 {(10 + CrownLevel) / 10f:0.0#}（王冠 {CrownLevel} 级）";
    }

    /// <summary>The permanent legacy shop (F2): items, purchases stored in <see cref="MetaState"/>, and start-of-dynasty effects.</summary>
    internal static class LegacyShop
    {
        public const string Gold = "leg_gold", Draft = "leg_draft", Reroll = "leg_reroll", Heirloom = "leg_heirloom", KingCap = "leg_kingcap",
            Pity = "leg_pity", Foresight = "leg_contract", SchoolPref = "leg_school", Roster = "leg_roster", Pack = "leg_pack";

        /// <summary>Consecutive picked drafts without an Epic card before 史诗保底 forces one.</summary>
        public const int PityThreshold = 5;
        public const float SchoolWeight = 1.5f;

        public static readonly IReadOnlyList<LegacyItem> Items = new List<LegacyItem>
        {
            new() { Id = Gold, Name = "王室金库", Prices = new[] { 5, 10, 15, 20, 25 },
                Desc = n => $"开局合计 +{5 * n} 金币（双人平分，余数给 1P）" },
            new() { Id = Draft, Name = "预言之卡", Prices = new[] { 15, 40 },
                Desc = n => $"开局多 1 次抽卡/级（当前 +{n}）" },
            new() { Id = Reroll, Name = "命运丝线", Prices = new[] { 5, 10, 15, 20 },
                Desc = n => $"每登上一个新岛（含开局第一岛），重抽次数 +1/级（当前 +{n}）" },
            new() { Id = Heirloom, Name = "传家宝", Prices = new[] { 30 },
                Desc = _ => "开局额外从 3 张随机基础卡里选 1 张" },
            new() { Id = KingCap, Name = "王冠扩容", Prices = new[] { 50 },
                Desc = _ => "每局王卡上限 +1" },
            new() { Id = Pity, Name = "史诗保底", Prices = new[] { 25 },
                Desc = _ => $"连续 {PityThreshold} 次抽卡没有史诗时，下一次必出 1 张史诗" },
            new() { Id = Foresight, Name = "先见", Prices = new[] { 20 },
                Desc = _ => "每次抽取负面效果（定期负面 / 血月诅咒）时，从 2 个里选 1 个" },
            new() { Id = SchoolPref, Name = "流派偏好", Prices = new[] { 20 },
                Desc = _ => $"选 1 条融合王卡路线，这条路线上的流派卡权重 ×{SchoolWeight:0.#}，这些流派的王卡再 ×5（每个王朝可换）" },
            new() { Id = Roster, Name = "老兵名册", Prices = new[] { 20, 40 },
                Desc = n => $"开局每种老兵 +2/级（当前 +{2 * n}，每种最多 15 名）" },
            new() { Id = Pack, Name = "随身行囊", Prices = new[] { 25 },
                Desc = _ => "开局背包里有 1 座烽火台" },
        };

        public static LegacyItem Get(string id) => Items.FirstOrDefault(i => i.Id == id);

        private static MetaState Meta => RunManager.Meta;

        public static int Level(string id) =>
            Meta?.LegacyUpgrades != null && Meta.LegacyUpgrades.TryGetValue(id, out var n) ? n : 0;

        public static int Available => Meta == null ? 0 : Math.Max(0, Meta.Legacy - Meta.LegacySpent);

        public static int NextPrice(LegacyItem item)
        {
            var lv = Level(item.Id);
            return lv >= item.MaxLevel ? 0 : item.Prices[lv];
        }

        public static bool CanBuy(LegacyItem item) =>
            RunManager.LegacyPanelOpen && Level(item.Id) < item.MaxLevel && NextPrice(item) <= Available;

        public static bool CanRefund(LegacyItem item) => RunManager.LegacyPanelOpen && Level(item.Id) > 0;

        public static bool Buy(LegacyItem item)
        {
            if (!CanBuy(item))
                return false;
            var price = NextPrice(item);
            var lv = Level(item.Id) + 1;
            Meta.LegacyUpgrades[item.Id] = lv;
            Meta.LegacySpent += price;
            if (item.Id == SchoolPref && CardRules.FusionPrefOf(Meta.LegacySchool) == null)
                Meta.LegacySchool = CardRules.FusionPrefs[0].Id;
            RunStore.SaveMeta(Meta);
            RogueLog.Info($"Legacy buy {item.Id} -> Lv{lv} (-{price}); available {Available}");
            return true;
        }

        /// <summary>Refunds the highest owned level of an item (free: the shop only opens at the start of a dynasty).</summary>
        public static bool Refund(LegacyItem item)
        {
            if (!CanRefund(item))
                return false;
            var lv = Level(item.Id);
            var price = item.Prices[lv - 1];
            if (lv - 1 <= 0)
                Meta.LegacyUpgrades.Remove(item.Id);
            else
                Meta.LegacyUpgrades[item.Id] = lv - 1;
            Meta.LegacySpent = Math.Max(0, Meta.LegacySpent - price);
            RunStore.SaveMeta(Meta);
            RogueLog.Info($"Legacy refund {item.Id} -> Lv{lv - 1} (+{price}); available {Available}");
            return true;
        }

        public static void ResetAll()
        {
            if (!RunManager.LegacyPanelOpen || Meta == null)
                return;
            Meta.LegacyUpgrades.Clear();
            Meta.LegacySpent = 0;
            RunStore.SaveMeta(Meta);
            RogueLog.Info($"Legacy reset: available {Available}");
        }

        /// <summary>Repairs meta.json after loading: unknown items/levels dropped and the spent total recomputed from what is owned.</summary>
        public static void Sanitize(MetaState meta)
        {
            meta.LegacyUpgrades ??= new Dictionary<string, int>();
            meta.LegacySchool ??= "";
            var spent = 0;
            foreach (var id in meta.LegacyUpgrades.Keys.ToList())
            {
                var item = Get(id);
                if (item == null || meta.LegacyUpgrades[id] <= 0)
                {
                    meta.LegacyUpgrades.Remove(id);
                    continue;
                }
                var lv = Math.Min(meta.LegacyUpgrades[id], item.MaxLevel);
                meta.LegacyUpgrades[id] = lv;
                for (var i = 0; i < lv; i++)
                    spent += item.Prices[i];
            }
            if (spent != meta.LegacySpent)
                RogueLog.Info($"Legacy spent corrected {meta.LegacySpent} -> {spent}");
            meta.LegacySpent = spent;
            var line = CardRules.FusionPrefOf(meta.LegacySchool);
            meta.LegacySchool = line?.Id ?? "";
            if (meta.LegacyUpgrades.ContainsKey(SchoolPref) && line == null)
                meta.LegacySchool = CardRules.FusionPrefs[0].Id;
        }

        // ───────────── passive effects (read live from meta; purchases can only change in the panel) ─────────────

        public static int KingCapBonus => Level(KingCap);
        /// <summary>先见 (the old 恶魔行家 purchase id, so owners keep it).</summary>
        public static bool ForesightOwned => Level(Foresight) > 0;
        public static bool PityOwned => Level(Pity) > 0;

        public static CardRules.FusionPref ChosenLine =>
            Level(SchoolPref) <= 0 || Meta == null ? null : CardRules.FusionPrefOf(Meta.LegacySchool);

        public static void SetLine(string id)
        {
            if (!RunManager.LegacyPanelOpen || Level(SchoolPref) <= 0)
                return;
            var line = CardRules.FusionPrefOf(id);
            if (line == null)
                return;
            Meta.LegacySchool = line.Id;
            RunStore.SaveMeta(Meta);
        }

        public static void CycleSchool(int dir)
        {
            var lines = CardRules.FusionPrefs;
            var cur = ChosenLine;
            var i = 0;
            for (var n = 0; n < lines.Length; n++)
                if (cur != null && lines[n].Id == cur.Id)
                    i = n;
            SetLine(lines[(i + dir + lines.Length) % lines.Length].Id);
        }

        // ───────────── run-end points ─────────────

        public static RunResult ComputeGain(RunState run, RogueStats stats)
        {
            var r = new RunResult
            {
                Dawns = run.DawnCount / 3,
                Cards = run.PickOrder.Count / 2,
                Islands = Math.Max(0, run.LastLand),
                Doubled = stats.LegacyDouble,
                CrownLevel = CrownLevel.Current,
            };
            var raw = r.Base * (r.Doubled ? 2 : 1);
            r.Total = raw * CrownLevel.LegacyBonusTenths / 10;
            return r;
        }

        // ───────────── start of a dynasty ─────────────

        /// <summary>Confirm in the panel: hands out the start effects exactly once and releases the pause.</summary>
        public static void ConfirmStart(RunState run)
        {
            var lines = new List<string>();
            var pref = ChosenLine;
            run.PreferredSchool = pref?.Id ?? "";
            if (pref != null)
                lines.Add("偏好流派：" + CardRules.FusionPrefText(pref));

            var gold = 5 * Level(Gold);
            if (gold > 0)
            {
                var split = Systems.CoopPayout.Give(gold);
                lines.Add($"+{gold} 金币（{split.a}/{split.b}）");
                RogueLog.Info($"[legacy] gold total={gold} -> {split.a}/{split.b}");
            }
            var drafts = Level(Draft);
            if (drafts > 0)
            {
                run.PendingDrafts += drafts;
                lines.Add($"+{drafts} 次抽卡");
            }
            var rerolls = Level(Reroll);
            if (rerolls > 0)
            {
                run.RerollCharges += rerolls;
                lines.Add($"重抽次数 +{rerolls}");
            }
            if (Level(Heirloom) > 0)
            {
                run.PendingHeirloom++;
                lines.Add("传家宝选择");
            }
            var roster = 2 * Level(Roster);
            if (roster > 0)
            {
                run.Veterans ??= new Dictionary<string, int>();
                foreach (var kind in VoyageEffects.VeteranKinds)
                    run.Veterans[kind] = Math.Min(VoyageEffects.VeteranCap, (run.Veterans.TryGetValue(kind, out var n) ? n : 0) + roster);
                lines.Add($"每种老兵 +{roster}");
            }
            if (Level(Pack) > 0)
            {
                StructureManager.AddToBackpack(StructureKind.Brazier, 1);
                lines.Add("背包烽火台 ×1");
            }

            run.LegacyOpen = false;
            run.LegacyApplied = true;
            RunManager.RebuildStats();
            StatApplier.ForceNextTick();
            RunStore.SaveRun(run);
            RogueLog.Info("Legacy start effects applied: " + (lines.Count == 0 ? "none" : string.Join("; ", lines)));
            RunManager.Push("传承已生效：" + (lines.Count == 0 ? "（本次没有购买任何项目）" : string.Join("，", lines)), new Color(1f, 0.85f, 0.3f), 8f);
        }

        /// <summary>One line per owned item for the details panel and the [legacy] log.</summary>
        public static List<string> OwnedSummary()
        {
            var list = new List<string>();
            foreach (var item in Items)
            {
                var lv = Level(item.Id);
                if (lv <= 0)
                    continue;
                var extra = item.Id == SchoolPref && ChosenLine != null ? "（" + CardRules.FusionPrefText(ChosenLine) + "）" : "";
                list.Add($"{item.Name} Lv{lv}/{item.MaxLevel}{extra}");
            }
            return list;
        }
    }
}
