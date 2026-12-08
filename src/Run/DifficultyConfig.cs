using System;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;

namespace KingdomRogue.Run
{
    /// <summary>cfg [Difficulty] entries of the 15-level table (v4 K11). Tier lists are comma separated, one value per tier.</summary>
    internal static class DifficultyConfig
    {
        public static ConfigEntry<int> ActivateAfterDay, GrowthMaxDay, BloodMoonMinInterval;
        public static ConfigEntry<float> GrowthPerLevel, CaveTopChance, CoopGrowthMult;
        public static ConfigEntry<string> FarmGoldCut, CoinVanish, AttackSpeedCut, PriceAdd, HealthBonus, FarmSpeedCut, UnitSpeedCut, WallHpCut,
            CaveStrongChance, CaveStrongType, CaveTopTypes, GuardWave, GuardCooldown, GuardThick;
        public static ConfigEntry<bool> UnlockAllCrowns;

        public static void Bind(ConfigFile c)
        {
            const string S = "Difficulty";
            UnlockAllCrowns = c.Bind(S, "UnlockAllCrowns", true, "true（默认）时王冠面板可直接选 0~16 任意一级；不改写真实解锁进度，改成 false 后恢复按通关逐级解锁。在高于真实进度的等级通关不计入解锁");
            ActivateAfterDay = c.Bind(S, "ActivateAfterDay", 5, "前 N 天不应用王冠难度（按 0 级）。第 N+1 天到第 N+5 天按一半，第 N+6 天起完全生效。默认 5：第 6–10 天半效，第 11 天起全额。开局祝福不受影响");
            GrowthPerLevel = c.Bind(S, "GrowthPerLevel", 0.02f, "每级怪物成长速度（每个黎明累加的等效天数 ×(1 + 本值 × 级)），15 级 = ×1.30");
            CoopGrowthMult = c.Bind(S, "CoopGrowthMult", 1.3f, "双人系数：黎明那一刻 P2 在场时，当天累加的等效天数再 × 本值（独立乘区）");
            GrowthMaxDay = c.Bind(S, "GrowthMaxDay", 250, "成长放大后 targetDay 的上限（原版曲线横轴 0–250）");
            BloodMoonMinInterval = c.Bind(S, "BloodMoonMinInterval", 4, "血月诅咒「血月频繁」缩短后血月的最短间隔（天）");
            FarmGoldCut = c.Bind(S, "FarmGoldCut", "0.15,0.25", "农田金币削减（1/13 级两档）：每次收获每枚金币按此概率被扣，至少保留 1 枚");
            CoinVanish = c.Bind(S, "CoinVanish", "0.05,0.15", "拾取金币消失概率（2/14 级）：8 级原中间档改为守门。君主捡起新产生的世界金币时按此概率消失；自己丢下/钱袋溢出的金币不受影响");
            AttackSpeedCut = c.Bind(S, "AttackSpeedCut", "0.10", "我方攻击速度削减（3 级一档）。12 级原第二档改为守门");
            PriceAdd = c.Bind(S, "PriceAdd", "1,2", "所有价格加价（4/9 级两档，金币数）：先加在原版价格上，再算其他折扣，最低 1");
            HealthBonus = c.Bind(S, "HealthBonus", "1", "所有怪物血量加成（5 级一档，点数；Boss 不加。10 级不再加第二档）");
            FarmSpeedCut = c.Bind(S, "FarmSpeedCut", "0.15,0.25", "农田产出速度削减（6/13 级两档）：农民每次耕作按此概率不推进农田进度");
            UnitSpeedCut = c.Bind(S, "UnitSpeedCut", "0.10,0.20", "战斗单位移动速度削减（7/15 级两档）：弓手、骑士、长枪兵、忍者、狂战士；君主/坐骑/工人/农民/流民/平民不受影响");
            WallHpCut = c.Bind(S, "WallHpCut", "0.30", "城墙最大血量与骑士/侍从钱袋上限削减（15 级一档 −30%）。11 级原第一档改为守门");
            CaveStrongChance = c.Bind(S, "CaveStrongChance", "0.25,0.40", "炸山洞时小怪换成强力怪的概率（9/15 级两档）");
            CaveTopChance = c.Bind(S, "CaveTopChance", 0.10f, "15 级：炸山洞时小怪换成最强一档的概率（先于强力怪判定）");
            CaveStrongType = c.Bind(S, "CaveStrongType", "ToughTroll,Squid,TrollMedium",
                "强力怪的 EnemyType 候选（逗号分隔；炸山洞时在本图有预制体的候选里随机，第一个也是 R5 精英化用的类型）");
            CaveTopTypes = c.Bind(S, "CaveTopTypes", "Crusher,Squid", "最强一档的 EnemyType 候选（取第一个本图有预制体的，都没有时用强力怪）");
            GuardWave = c.Bind(S, "GuardWave", "0.25", "8 级门庭若市：普通与海滩传送门的防守/接近波数量 +25%（至少 +1），与负面 N9 叠加，合计最多 5 层");
            GuardCooldown = c.Bind(S, "GuardCooldown", "0.15", "11 级门隙：传送门守卫冷却 −15%（变为原来的 85%），与负面 N10 叠加，合计最多 2 层");
            GuardThick = c.Bind(S, "GuardThick", "0.20", "12 级门卫厚皮：守门怪 20% 概率生成时生命 +1，与负面 N11 叠加，合计最多 5 层");

            // A cfg written before a default changed still holds the old default: move such untouched values once.
            var version = c.Bind(S, "ConfigVersion", 0, "内部用：难度配置的迁移版本，请勿修改");
            if (version.Value < 1)
            {
                Migrate(FarmGoldCut, "0.15,0.30");
                Migrate(FarmSpeedCut, "0.15,0.30");
                version.Value = 1;
                c.Save();
            }
            if (version.Value < 2)
            {
                if (Math.Abs(GrowthPerLevel.Value - 0.04f) < 0.0001f)
                    GrowthPerLevel.Value = (float)GrowthPerLevel.DefaultValue;
                version.Value = 2;
                c.Save();
            }
            if (version.Value < 3)
            {
                Migrate(CaveStrongType, "ToughTroll");
                version.Value = 3;
                c.Save();
            }
            if (version.Value < 4)
            {
                Migrate(CoinVanish, "0.05,0.10,0.15");
                Migrate(AttackSpeedCut, "0.10,0.20");
                Migrate(WallHpCut, "0.15,0.30");
                version.Value = 4;
                c.Save();
            }
        }

        private static void Migrate(ConfigEntry<string> e, string oldDefault)
        {
            if (e.Value.Replace(" ", "") == oldDefault)
                e.Value = (string)e.DefaultValue;
        }

        public static ConfigEntry<string> Entry(CrownKind k) => k switch
        {
            CrownKind.FarmGold => FarmGoldCut,
            CrownKind.CoinVanish => CoinVanish,
            CrownKind.AttackSpeed => AttackSpeedCut,
            CrownKind.Price => PriceAdd,
            CrownKind.EnemyHp => HealthBonus,
            CrownKind.FarmSpeed => FarmSpeedCut,
            CrownKind.UnitSpeed => UnitSpeedCut,
            CrownKind.WallHp => WallHpCut,
            CrownKind.Cave => CaveStrongChance,
            CrownKind.GuardCount => GuardWave,
            CrownKind.GuardCd => GuardCooldown,
            CrownKind.GuardHp => GuardThick,
            _ => CaveStrongChance,
        };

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
