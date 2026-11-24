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

    /// <summary>Everything the rule table (docs/难度管理器.md §3) adds up to at one crown level. Cumulative, never decreasing.</summary>
    internal sealed class CrownEffects
    {
        public int Level;
        /// <summary>开局惩罚数量（4 级起 1 项，14 级起 2 项）。</summary>
        public int Penalties;
        public int HealthSteps;
        public int CountSteps;
        public int DamageSteps;
        /// <summary>成长速度倍率：5 级 ×1.25，18 级 ×1.5（放大 AddEnemies 的 targetDay）。</summary>
        public float Ramp = 1f;
        /// <summary>血月间隔缩短的天数档数（7 级 1，15 级 2），每档天数 = cfg BloodMoonStepDays。</summary>
        public int BloodMoonSteps;
        public bool EliteNight;
        public float PriceUp;
        public bool RareCut;
        public bool Curses;
        public int GoldDropCut;
        public bool BossPlus;
        public int KingCapCut;
        public bool ExtraWave;
        public bool DoubleKingNight;
        /// <summary>血月当晚数量额外 +N 档（15 级 +2）。</summary>
        public int BloodMoonCountSteps;
        /// <summary>0: 原版契约；1: 代价 ×1.25；2: 代价 ×1.5 + 诅咒契约；3: 代价 ×1.5、好处 ×0.8、间隔 2 个黎明。</summary>
        public int ContractTier;
    }

    internal sealed class StartOption
    {
        public string Id;
        public string Name;
        public string Desc;
    }

    internal static class DifficultyRules
    {
        public const int MaxLevel = 20;
        public const int EliteNightEvery = 4;

        public static readonly IReadOnlyList<CrownRule> Rules = new List<CrownRule>
        {
            R(0, RuleKind.Minor, "基线", "游戏「非常困难」全部参数；开局祝福三选一"),
            R(1, RuleKind.Minor, "强健", "怪物血量 +1 档"),
            R(2, RuleKind.Minor, "物价上涨", "商店与建筑价格 +10%"),
            R(3, RuleKind.Minor, "兽潮", "怪物数量 +1 档"),
            R(4, RuleKind.Minor, "苦难开局", "开局惩罚 1 项"),
            R(5, RuleKind.Major, "进化加速 / 精英之夜", "怪物成长速度 ×1.25；每 4 晚一次精英之夜：当晚数量 +1 档、血量 +2 档"),
            R(6, RuleKind.Minor, "利爪", "怪物攻击力 +1 档"),
            R(7, RuleKind.Minor, "血月临近", "血月间隔 -1 天"),
            R(8, RuleKind.Minor, "吝啬命运", "稀有/史诗卡权重 -25%"),
            R(9, RuleKind.Minor, "再强健", "怪物血量再 +1 档（共 2 档）"),
            R(10, RuleKind.Major, "诅咒", "每登上新岛强制获得 1 张诅咒卡（可用「赎罪之约」移除）"),
            R(11, RuleKind.Minor, "再兽潮", "怪物数量再 +1 档（共 2 档）"),
            R(12, RuleKind.Minor, "拮据", "猎物、农田、铸币所的金币产出 -1（最低 1）"),
            R(13, RuleKind.Minor, "强敌", "Boss 数量/强度 +30%，传送门生命 +3"),
            R(14, RuleKind.Minor, "双重苦难", "开局惩罚变为 2 项"),
            R(15, RuleKind.Major, "血月加剧", "血月间隔再 -1 天（共 -2）；血月当晚数量 +2 档"),
            R(16, RuleKind.Minor, "再利爪", "怪物攻击力再 +1 档（共 2 档）"),
            R(17, RuleKind.Minor, "王权旁落", "每局王卡上限 -1（与「王冠扩容」叠加，最少 1）"),
            R(18, RuleKind.Minor, "极速进化", "成长速度变为 ×1.5"),
            R(19, RuleKind.Minor, "余波", "夜晚每波敌人之后再追加一小波"),
            R(20, RuleKind.Ultimate, "双王之夜", "最后一座岛每晚都按血月处理"),
        };

        private static CrownRule R(int level, RuleKind kind, string name, string text) =>
            new() { Level = level, Kind = kind, Name = name, Text = text };

        private static readonly CrownEffects[] Cache = new CrownEffects[MaxLevel + 1];

        public static int Clamp(int level) => Math.Max(0, Math.Min(MaxLevel, level));

        public static CrownEffects For(int level)
        {
            level = Clamp(level);
            return Cache[level] ??= Build(level);
        }

        private static CrownEffects Build(int l)
        {
            var e = new CrownEffects { Level = l };
            e.Penalties = l >= 14 ? 2 : l >= 4 ? 1 : 0;
            e.HealthSteps = (l >= 1 ? 1 : 0) + (l >= 9 ? 1 : 0);
            e.CountSteps = (l >= 3 ? 1 : 0) + (l >= 11 ? 1 : 0);
            e.DamageSteps = (l >= 6 ? 1 : 0) + (l >= 16 ? 1 : 0);
            e.Ramp = l >= 18 ? 1.5f : l >= 5 ? 1.25f : 1f;
            e.BloodMoonSteps = (l >= 7 ? 1 : 0) + (l >= 15 ? 1 : 0);
            e.EliteNight = l >= 5;
            e.PriceUp = l >= 2 ? 0.10f : 0f;
            e.RareCut = l >= 8;
            e.Curses = l >= 10;
            e.GoldDropCut = l >= 12 ? 1 : 0;
            e.BossPlus = l >= 13;
            e.KingCapCut = l >= 17 ? 1 : 0;
            e.ExtraWave = l >= 19;
            e.DoubleKingNight = l >= 20;
            e.BloodMoonCountSteps = l >= 15 ? 2 : 0;
            e.ContractTier = l >= 15 ? 3 : l >= 10 ? 2 : l >= 5 ? 1 : 0;
            return e;
        }

        public static IEnumerable<CrownRule> UpTo(int level) => Rules.Where(r => r.Level <= level);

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
            new() { Id = BTerrain, Name = "熟悉地形", Desc = "第一个血月之前，友军伤害 +20%" },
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
