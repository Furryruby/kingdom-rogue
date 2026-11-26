using System;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;

namespace KingdomRogue.Run
{
    /// <summary>cfg [Difficulty] entries of the 15-level table (docs/难度管理器.md §0). Tier lists are comma separated, one value per tier.</summary>
    internal static class DifficultyConfig
    {
        public static ConfigEntry<int> ActivateAfterDay, GrowthMaxDay, BloodMoonDaysPerStep, BloodMoonMinInterval;
        public static ConfigEntry<float> GrowthPerLevel, CaveTopChance;
        public static ConfigEntry<string> CountPct, PricePct, EconomyCut, HealthBonus, SpeedPct, CaveStrongChance, CaveStrongType, CaveTopTypes;
        public static ConfigEntry<bool> UnlockAllCrowns;
        public static ConfigEntry<bool> LegacyAttack, LegacyRareCut, LegacyBossPlus, LegacyKingCap, LegacyEliteNight, LegacyExtraWave, LegacyDoubleKingNight, LegacyBloodMoonCount;

        public static void Bind(ConfigFile c)
        {
            const string S = "Difficulty";
            UnlockAllCrowns = c.Bind(S, "UnlockAllCrowns", false, "测试用：true 时王冠面板可直接选 0~15 任意一级（调试模式 Insert 打开时同样生效）；不改写真实解锁进度，关掉后恢复原来的解锁状态。在测试解锁的等级通关不计入解锁");
            ActivateAfterDay = c.Bind(S, "ActivateAfterDay", 5, "前 N 天不应用王冠难度（按 0 级 = 原版非常困难），第 N 个黎明之后生效；0 = 开局即生效。开局祝福不受影响");
            GrowthPerLevel = c.Bind(S, "GrowthPerLevel", 0.04f, "每级成长速度（AddEnemies 的 targetDay 放大比例），15 级 = ×1.60");
            GrowthMaxDay = c.Bind(S, "GrowthMaxDay", 250, "成长放大后 targetDay 的上限（原版曲线横轴 0–250）");
            CountPct = c.Bind(S, "CountPct", "0.10,0.20,0.35", "怪物数量加成（1/7/13 级三档，在非常困难的倍率上相乘）");
            PricePct = c.Bind(S, "PricePct", "0.10,0.20,0.30", "价格加成（2/8/14 级三档）");
            BloodMoonDaysPerStep = c.Bind(S, "BloodMoonDaysPerStep", 2, "血月间隔每档缩短的天数（4/10 级两档）");
            BloodMoonMinInterval = c.Bind(S, "BloodMoonMinInterval", 4, "缩短后血月的最短间隔（天）");
            EconomyCut = c.Bind(S, "EconomyCut", "0.15,0.30", "经济收益削减（5/13 级两档）：农田/猎物/铸币所/商人每枚金币按此概率不给（至少保留 1 枚），利息直接 ×(1−削减)");
            HealthBonus = c.Bind(S, "HealthBonus", "1,2", "怪物血量加成（3/12 级两档，点数；传送门/Boss/碾压者除外）");
            SpeedPct = c.Bind(S, "SpeedPct", "0.10,0.20", "怪物移速加成（6/15 级两档）");
            CaveStrongChance = c.Bind(S, "CaveStrongChance", "0.25,0.40", "炸山洞时小怪换成强力怪的概率（9/15 级两档）");
            CaveTopChance = c.Bind(S, "CaveTopChance", 0.10f, "15 级：炸山洞时小怪换成最强一档的概率（先于强力怪判定）");
            CaveStrongType = c.Bind(S, "CaveStrongType", "ToughTroll", "强力怪的 EnemyType");
            CaveTopTypes = c.Bind(S, "CaveTopTypes", "Crusher,Squid", "最强一档的 EnemyType 候选（取第一个本图有预制体的，都没有时用强力怪）");
            LegacyAttack = c.Bind(S, "LegacyAttack", false, "旧规则（移出主表）：怪物攻击力 6 级 +1 档、15 级 +2 档");
            LegacyRareCut = c.Bind(S, "LegacyRareCut", false, "旧规则：8 级起稀有/史诗卡权重 −25%");
            LegacyBossPlus = c.Bind(S, "LegacyBossPlus", false, "旧规则：13 级起 Boss 数量 +30%、传送门生命 +3");
            LegacyKingCap = c.Bind(S, "LegacyKingCap", false, "旧规则：15 级王卡上限 −1");
            LegacyEliteNight = c.Bind(S, "LegacyEliteNight", false, "旧规则：5 级起每 4 晚一次精英之夜（数量 +1 档、血量 +2 档）");
            LegacyExtraWave = c.Bind(S, "LegacyExtraWave", false, "旧规则：15 级「余波」，每波常规敌人后追加一小波");
            LegacyDoubleKingNight = c.Bind(S, "LegacyDoubleKingNight", false, "旧规则：15 级「双王之夜」，最后一座岛每晚按血月处理");
            LegacyBloodMoonCount = c.Bind(S, "LegacyBloodMoonCount", false, "旧规则：15 级血月当晚数量 +2 档");
        }

        /// <summary>Value of tier <paramref name="tier"/> (1-based) from a comma list; 0 for tier 0, the last value when the list is short.</summary>
        public static float Tier(ConfigEntry<string> entry, int tier)
        {
            if (tier <= 0 || entry == null)
                return 0f;
            var parts = (entry.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f).ToArray();
            if (parts.Length == 0)
                return 0f;
            return parts[Math.Min(tier, parts.Length) - 1];
        }
    }
}
