using System;
using System.Collections.Generic;
using System.Linq;

namespace KingdomRogue.Run
{
    internal enum RuleKind { Minor, Major, Ultimate }

    internal sealed class CrownRule
    {
        public int Level;
        public RuleKind Kind;
        public string Name;
        public string Text;
    }

    /// <summary>
    /// Tiers the 15-level table (docs/难度管理器.md §0) adds up to at one crown level. Cumulative, never decreasing.
    /// Only tiers live here; the numbers per tier come from cfg (<see cref="DifficultyConfig"/>) and are resolved by <see cref="DifficultyManager"/>.
    /// </summary>
    internal sealed class CrownEffects
    {
        public int Level;
        /// <summary>开局惩罚数量（7 级起 1 项，14 级起 2 项）。</summary>
        public int Penalties;
        /// <summary>怪物数量档（1/7/13 级 → 1/2/3）。</summary>
        public int CountTier;
        /// <summary>价格档（2/8/14 级）。</summary>
        public int PriceTier;
        /// <summary>血量档（3/12 级）。</summary>
        public int HealthTier;
        /// <summary>血月间隔缩短档（4/10 级）。</summary>
        public int BloodMoonSteps;
        /// <summary>经济削减档（5/13 级）。</summary>
        public int EconomyTier;
        /// <summary>移速档（6/15 级）。</summary>
        public int SpeedTier;
        /// <summary>巢穴档（9 级强力怪，15 级提高比例 + 最强一档）。</summary>
        public int CaveTier;
        public bool Curses;
        /// <summary>0: 原版契约；1: 代价 ×1.25；2: 代价 ×1.5 + 诅咒契约；3: 代价 ×1.5、好处 ×0.8、间隔 2 个黎明。</summary>
        public int ContractTier;

        // 旧规则（移出主表，cfg Legacy* 打开时才生效；这里只记录等级是否够）
        public int LegacyDamageSteps;
        public bool LegacyRareCut, LegacyBossPlus, LegacyEliteNight;
        public int LegacyKingCapCut;
        public bool LegacyExtraWave, LegacyDoubleKingNight;
        public int LegacyBloodMoonCountSteps;
    }

    internal sealed class StartOption
    {
        public string Id;
        public string Name;
        public string Desc;
    }

    internal static class DifficultyRules
    {
        public const int MaxLevel = 15;
        public const int EliteNightEvery = 4;

        public static readonly IReadOnlyList<CrownRule> Rules = new List<CrownRule>
        {
            R(0, RuleKind.Minor, "基线", "游戏「非常困难」全部参数；开局祝福三选一"),
            R(1, RuleKind.Minor, "兽潮 Ⅰ", "怪物数量 +10%"),
            R(2, RuleKind.Minor, "物价 Ⅰ", "所有商店与建筑价格 +10%"),
            R(3, RuleKind.Major, "强健 Ⅰ", "所有怪物血量 +1（传送门、Boss、碾压者除外）"),
            R(4, RuleKind.Minor, "血月临近 Ⅰ", "血月间隔 −2 天（最短 4 天）"),
            R(5, RuleKind.Minor, "拮据 Ⅰ", "农田/猎物/铸币所/商人/利息的金币收益 −15%；契约代价 ×1.25"),
            R(6, RuleKind.Major, "疾行 Ⅰ", "所有怪物移动速度 +10%"),
            R(7, RuleKind.Minor, "兽潮 Ⅱ", "怪物数量 +20%（累计）；开局惩罚 1 项"),
            R(8, RuleKind.Minor, "物价 Ⅱ", "价格 +20%（累计）"),
            R(9, RuleKind.Major, "巢穴 Ⅰ", "炸山洞时，山洞里的小怪有 25% 换成强力怪"),
            R(10, RuleKind.Minor, "血月临近 Ⅱ", "血月间隔 −4 天（累计）；契约代价 ×1.5，可能出现诅咒契约"),
            R(11, RuleKind.Minor, "诅咒", "每登上新岛强制获得 1 张诅咒卡（可用「赎罪之约」移除）"),
            R(12, RuleKind.Major, "强健 Ⅱ", "所有怪物血量 +2（累计）"),
            R(13, RuleKind.Minor, "兽潮 Ⅲ / 拮据 Ⅱ", "怪物数量 +35%（累计）；金币收益 −30%（累计）"),
            R(14, RuleKind.Minor, "物价 Ⅲ", "价格 +30%（累计）；开局惩罚 2 项"),
            R(15, RuleKind.Ultimate, "疾行 Ⅱ + 巢穴 Ⅱ", "怪物移速 +20%（累计）；炸山洞强力怪 40%、最强一档 10%；契约好处 ×0.8、间隔 2 个黎明"),
        };

        /// <summary>Levels of the 3-level big steps (大提升), marked in the panel.</summary>
        public static bool IsBigStep(int level) => level > 0 && level % 3 == 0;

        private static CrownRule R(int level, RuleKind kind, string name, string text) =>
            new() { Level = level, Kind = kind, Name = name, Text = text };

        private static readonly CrownEffects[] Cache = new CrownEffects[MaxLevel + 1];

        public static int Clamp(int level) => Math.Max(0, Math.Min(MaxLevel, level));

        public static CrownEffects For(int level)
        {
            level = Clamp(level);
            return Cache[level] ??= Build(level);
        }

        private static int Steps(int l, params int[] at) => at.Count(a => l >= a);

        private static CrownEffects Build(int l)
        {
            var e = new CrownEffects { Level = l };
            e.Penalties = Steps(l, 7, 14);
            e.CountTier = Steps(l, 1, 7, 13);
            e.PriceTier = Steps(l, 2, 8, 14);
            e.HealthTier = Steps(l, 3, 12);
            e.BloodMoonSteps = Steps(l, 4, 10);
            e.EconomyTier = Steps(l, 5, 13);
            e.SpeedTier = Steps(l, 6, 15);
            e.CaveTier = Steps(l, 9, 15);
            e.Curses = l >= 11;
            e.ContractTier = Steps(l, 5, 10, 15);

            e.LegacyDamageSteps = Steps(l, 6, 15);
            e.LegacyRareCut = l >= 8;
            e.LegacyBossPlus = l >= 13;
            e.LegacyEliteNight = l >= 5;
            e.LegacyKingCapCut = l >= 15 ? 1 : 0;
            e.LegacyExtraWave = l >= 15;
            e.LegacyDoubleKingNight = l >= 15;
            e.LegacyBloodMoonCountSteps = l >= 15 ? 2 : 0;
            return e;
        }

        public static IEnumerable<CrownRule> UpTo(int level) => Rules.Where(r => r.Level <= level);

        public static CrownRule Rule(int level) => Rules.FirstOrDefault(r => r.Level == level);

        // ───────────── 开局祝福 / 开局惩罚（§2.4） ─────────────

        public const string BGold = "bless_gold", BGuard = "bless_guard", BProphet = "bless_prophet",
            BCraft = "bless_craft", BBeacon = "bless_beacon", BTerrain = "bless_terrain";

        public const string PPurse = "pen_purse", PHesitate = "pen_hesitate", PFate = "pen_fate",
            PBarren = "pen_barren", PSleepless = "pen_sleepless", PDebt = "pen_debt";

        public static readonly IReadOnlyList<StartOption> Blessings = new List<StartOption>
        {
            new() { Id = BGold, Name = "充盈国库", Desc = "开局 +15 金币" },
            new() { Id = BGuard, Name = "老练卫队", Desc = "开局 +3 名弓手" },
            new() { Id = BProphet, Name = "先知", Desc = "开局多 1 次抽卡" },
            new() { Id = BCraft, Name = "工匠先行", Desc = "开局所有城墙 +1 级（受科技限制）" },
            new() { Id = BBeacon, Name = "随身烽火", Desc = "背包里 +1 座烽火台" },
            new() { Id = BTerrain, Name = "熟悉地形", Desc = "第一个血月之前，友军双倍伤害概率 +20%" },
        };

        public static readonly IReadOnlyList<StartOption> Penalties = new List<StartOption>
        {
            new() { Id = PPurse, Name = "空空钱袋", Desc = "开局金币减半" },
            new() { Id = PHesitate, Name = "迟疑", Desc = "开局少 1 次抽卡（最少 1 次）" },
            new() { Id = PFate, Name = "昂贵命运", Desc = "本局重抽费用 +1" },
            new() { Id = PBarren, Name = "荒芜", Desc = "开局流民营地少 2 名流民" },
            new() { Id = PSleepless, Name = "不眠之夜", Desc = "第一晚敌人数量 +50%" },
            new() { Id = PDebt, Name = "恶魔催债", Desc = "第一个契约提前到第 1 个黎明（必须签）" },
        };

        public static StartOption Blessing(string id) => Blessings.FirstOrDefault(b => b.Id == id);
        public static StartOption Penalty(string id) => Penalties.FirstOrDefault(p => p.Id == id);
    }
}
