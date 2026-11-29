using System;
using System.Collections.Generic;
using System.Linq;

namespace KingdomRogue.Run
{
    internal enum RuleKind { Minor, Major, Ultimate }

    /// <summary>The effect lines of the 15-level table (v4 K11). Each has 2-3 tiers; a higher tier replaces the lower one.</summary>
    internal enum CrownKind { FarmGold, CoinVanish, AttackSpeed, Price, EnemyHp, FarmSpeed, UnitSpeed, WallHp, Cave }

    internal sealed class CrownKindDef
    {
        public CrownKind Kind;
        /// <summary>Persisted in RunState.PenaltyPool.</summary>
        public string Id;
        public string Name;
        /// <summary>Crown levels at which tier 1, 2, ... start.</summary>
        public int[] Levels;
    }

    internal sealed class CrownRule
    {
        public int Level;
        public RuleKind Kind;
        public string Name;
        /// <summary>Effect lines that reach a new tier at this level.</summary>
        public CrownKind[] Adds;
        /// <summary>Set when the line is not a tier of <see cref="CrownKind"/> (level 16).</summary>
        public string CustomText;
        public string Text => !string.IsNullOrEmpty(CustomText)
            ? CustomText
            : string.Join("；", Adds.Select(k => DifficultyManager.TierText(k, DifficultyRules.For(Level).Tier(k))));
    }

    /// <summary>Tiers of every effect line at one crown level. Cumulative, never decreasing; the numbers per tier come from cfg (<see cref="DifficultyConfig"/>).</summary>
    internal sealed class CrownEffects
    {
        public int Level;
        /// <summary>开局惩罚数量（7 级起 1 项，14 级起 2 项）。</summary>
        public int Penalties;
        public int[] Tiers;

        public int Tier(CrownKind k) => Tiers[(int)k];
    }

    internal sealed class StartOption
    {
        public string Id;
        public string Name;
        public string Desc;
    }

    internal static class DifficultyRules
    {
        public const int MaxLevel = 16;

        /// <summary>Periodic negative interval. Crown 16 does not change this.</summary>
        public static int NegativeEveryN => Math.Max(1, Plugin.DraftEveryNDawns != null ? Plugin.DraftEveryNDawns.Value : 4);

        /// <summary>Periodic draft interval. Crown 16 adds one day on top of the cfg value.</summary>
        public static int DraftEveryN
        {
            get
            {
                var n = NegativeEveryN;
                try
                {
                    if (RunManager.HasRun && DifficultyManager.Level >= 16)
                        n++;
                }
                catch { }
                return Math.Max(1, n);
            }
        }

        public static readonly IReadOnlyList<CrownKindDef> Kinds = new List<CrownKindDef>
        {
            K(CrownKind.FarmGold, "farm_gold", "薄田", 1, 13),
            K(CrownKind.CoinVanish, "coin_vanish", "漏财", 2, 8, 14),
            K(CrownKind.AttackSpeed, "attack_speed", "迟钝", 3, 12),
            K(CrownKind.Price, "price", "物价", 4, 9),
            K(CrownKind.EnemyHp, "enemy_hp", "强健", 5, 10),
            K(CrownKind.FarmSpeed, "farm_speed", "缓耕", 6, 13),
            K(CrownKind.UnitSpeed, "unit_speed", "疲兵", 7, 15),
            K(CrownKind.WallHp, "wall_hp", "脆墙", 11, 15),
            K(CrownKind.Cave, "cave", "巢穴", 9, 15),
        };

        public static CrownKindDef Def(CrownKind k) => Kinds[(int)k];

        public static CrownKindDef Def(string id) => Kinds.FirstOrDefault(d => d.Id == id);

        public static readonly IReadOnlyList<CrownRule> Rules = Enumerable.Range(1, MaxLevel).Select(BuildRule).ToList();

        private static CrownRule BuildRule(int level)
        {
            if (level >= 16)
            {
                return new CrownRule
                {
                    Level = level,
                    Kind = RuleKind.Ultimate,
                    Name = "疏筹 · 最终难度",
                    Adds = Array.Empty<CrownKind>(),
                    CustomText = "定期抽卡间隔 +1 天",
                };
            }
            var adds = Kinds.Where(d => d.Levels.Contains(level)).Select(d => d.Kind).ToArray();
            var name = string.Join(" + ", adds.Select(k => $"{Def(k).Name} {Roman(Array.IndexOf(Def(k).Levels, level) + 1)}"));
            var kind = adds.Any(k => k is CrownKind.Price or CrownKind.EnemyHp) ? RuleKind.Major : RuleKind.Minor;
            return new CrownRule { Level = level, Kind = kind, Name = name, Adds = adds };
        }

        private static string Roman(int n) => n switch { 1 => "Ⅰ", 2 => "Ⅱ", 3 => "Ⅲ", _ => n.ToString() };

        /// <summary>The paired big cuts (price +1/+2 next to small-enemy health +1/+2) and level 15, marked in the panel.</summary>
        public static bool IsBigStep(int level) => Rule(level) is { } r && r.Kind != RuleKind.Minor;

        private static CrownKindDef K(CrownKind kind, string id, string name, params int[] levels) =>
            new() { Kind = kind, Id = id, Name = name, Levels = levels };

        private static readonly CrownEffects[] Cache = new CrownEffects[MaxLevel + 1];

        public static int Clamp(int level) => Math.Max(0, Math.Min(MaxLevel, level));

        public static CrownEffects For(int level)
        {
            level = Clamp(level);
            return Cache[level] ??= Build(level);
        }

        private static int Steps(int l, params int[] at) => at.Count(a => l >= a);

        private static CrownEffects Build(int l) => new()
        {
            Level = l,
            Penalties = Steps(l, 7, 14),
            Tiers = Kinds.Select(d => Steps(l, d.Levels)).ToArray(),
        };

        public static IEnumerable<CrownRule> UpTo(int level) => Rules.Where(r => r.Level <= level);

        public static CrownRule Rule(int level) => Rules.FirstOrDefault(r => r.Level == level);

        // ───────────── 开局祝福 ─────────────

        public const string BGold = "bless_gold", BGuard = "bless_guard", BProphet = "bless_prophet",
            BCraft = "bless_craft", BBeacon = "bless_beacon", BTerrain = "bless_terrain";

        public static readonly IReadOnlyList<StartOption> Blessings = new List<StartOption>
        {
            new() { Id = BGold, Name = "充盈国库", Desc = "开局 +15 金币" },
            new() { Id = BGuard, Name = "老练卫队", Desc = "开局 +3 名弓手" },
            new() { Id = BProphet, Name = "先知", Desc = "开局多 1 次抽卡" },
            new() { Id = BCraft, Name = "工匠先行", Desc = "开局所有城墙 +1 级（受科技限制）" },
            new() { Id = BBeacon, Name = "随身烽火", Desc = "背包里 +1 座烽火台" },
            new() { Id = BTerrain, Name = "熟悉地形", Desc = "第一个血月之前，友军 20% 概率造成双倍伤害" },
        };

        public static StartOption Blessing(string id) => Blessings.FirstOrDefault(b => b.Id == id);
    }
}
