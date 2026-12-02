using System;
using System.Collections.Generic;
using System.Linq;

namespace KingdomRogue.Data
{
    /// <summary>Draft prerequisites: advanced needs a basic of the same school, fusion needs both schools,
    /// a king needs two cards of its school, and a run holds at most <see cref="UpgradeCatalog.MaxKingCards"/> kings.</summary>
    internal static class CardRules
    {
        /// <summary>Kings a run may hold: the base cap plus 王冠扩容 (legacy) and 王冠威仪 (crown card).</summary>
        public static int KingCap => Math.Max(1, UpgradeCatalog.MaxKingCards + Run.LegacyShop.KingCapBonus
                                                 + Systems.SynergyEffects.KingCapBonus(Run.RunManager.Run?.Picks));

        private static IEnumerable<UpgradeDef> Owned(IReadOnlyDictionary<string, int> picks) =>
            picks.Where(kv => kv.Value > 0).Select(kv => UpgradeCatalog.Get(kv.Key)).Where(d => d != null);

        public static int SchoolCards(IReadOnlyDictionary<string, int> picks, School s) =>
            Owned(picks).Count(d => d.HasSchool(s));

        public static int KingCards(IReadOnlyDictionary<string, int> picks) => Owned(picks).Count(d => d.IsKing);

        /// <summary>A card whose required card is no longer owned (e.g. taken by the old 背叛之约) stays in the run but has no effect.</summary>
        public static bool IsDormant(UpgradeDef def, IReadOnlyDictionary<string, int> picks) =>
            def != null && def.Requires != null && (!picks.TryGetValue(def.Requires, out var r) || r <= 0);

        /// <summary>A held card whose units do not exist on this island: kept, still counted for school points, but has nothing to act on (F6 shows 本岛无效).</summary>
        public static bool IsMapInvalid(UpgradeDef def) => MapUnits.Blocks(def);

        public static bool IsAvailable(UpgradeDef def, IReadOnlyDictionary<string, int> picks)
        {
            var have = picks.TryGetValue(def.Id, out var n) ? n : 0;
            if (have >= def.MaxStacks)
                return false;
            if (MapUnits.Blocks(def))
            {
                MapUnits.LogFiltered(def);
                return false;
            }
            if (def.Requires != null && (!picks.TryGetValue(def.Requires, out var r) || r == 0))
                return false;
            // 赫尔墨斯钱袋 = purse level +1: pointless once the purse is already level IV.
            if (def.Id == Systems.SynergyEffects.HermesCardId && Systems.SynergyEffects.PurseLevelOf(picks) >= 4)
                return false;
            if (def.FusionKing)
                return FusionKingOk(def, picks);

            switch (def.Tier)
            {
                case Tier.Advanced:
                    return Owned(picks).Any(d => d.School == def.School && d.Tier == Tier.Basic);
                case Tier.Fusion:
                    return SchoolCards(picks, def.School) > 0 && SchoolCards(picks, def.School2.Value) > 0;
                case Tier.King:
                case Tier.KingAdvanced:
                    return KingCards(picks) < KingCap &&
                           Owned(picks).Count(d => d.HasSchool(def.School) && !d.IsKing) >= 2;
                default:
                    return true;
            }
        }

        private static bool HasKing(IReadOnlyDictionary<string, int> picks, School school) =>
            Owned(picks).Any(d => d.IsKing && !d.FusionKing && d.HasSchool(school));

        private static bool FusionKingOk(UpgradeDef def, IReadOnlyDictionary<string, int> picks)
        {
            if (Owned(picks).Any(d => d.FusionKing))
                return false;
            if (def.School3.HasValue)
            {
                var n = 0;
                if (HasKing(picks, def.School)) n++;
                if (def.School2.HasValue && HasKing(picks, def.School2.Value)) n++;
                if (HasKing(picks, def.School3.Value)) n++;
                return n >= 2;
            }
            return def.School2.HasValue && HasKing(picks, def.School) && HasKing(picks, def.School2.Value);
        }

        /// <summary>One cheap line for an official draft or a reroll. Does not change who is allowed to appear.</summary>
        public static string FusionDraftLine(IReadOnlyDictionary<string, int> picks, int wait, bool official, IReadOnlyList<string> offer)
        {
            picks ??= new Dictionary<string, int>();
            var owned = Owned(picks).Any(d => d.FusionKing);
            var eligible = new List<string>();
            var blocked = new List<string>();
            foreach (var def in UpgradeCatalog.All)
            {
                if (def == null || !def.FusionKing)
                    continue;
                if (FusionKingOk(def, picks))
                    eligible.Add(def.Id);
                else if (owned)
                    blocked.Add(def.Id + ":已有一张");
                else
                    blocked.Add(def.Id + ":流派王卡不够(" + KingGap(def, picks) + ")");
            }
            var offerText = offer == null || offer.Count == 0 ? "-" : string.Join(",", offer);
            return "[offer] fusion " + (official ? "official" : "reroll")
                + " wait=" + wait
                + " eligible=" + (eligible.Count == 0 ? "-" : string.Join(",", eligible))
                + " blocked=" + (blocked.Count == 0 ? "-" : string.Join(",", blocked))
                + " offer=" + offerText;
        }

        private static string KingGap(UpgradeDef def, IReadOnlyDictionary<string, int> picks)
        {
            var parts = new List<string> { KingMark(def.School, picks) };
            if (def.School2.HasValue)
                parts.Add(KingMark(def.School2.Value, picks));
            if (def.School3.HasValue)
                parts.Add(KingMark(def.School3.Value, picks));
            return string.Join("/", parts);
        }

        private static string KingMark(School school, IReadOnlyDictionary<string, int> picks) =>
            UpgradeCatalog.SchoolName(school) + (HasKing(picks, school) ? "有" : "无");

        /// <summary>Cards that become draftable only after picking <paramref name="def"/>.</summary>
        public static List<UpgradeDef> UnlockedBy(UpgradeDef def, IReadOnlyDictionary<string, int> picks)
        {
            var after = new Dictionary<string, int>(picks);
            after[def.Id] = (after.TryGetValue(def.Id, out var n) ? n : 0) + 1;
            return UpgradeCatalog.All
                .Where(u => u.Id != def.Id && !IsAvailable(u, picks) && (picks.TryGetValue(u.Id, out var h) ? h : 0) == 0 && IsAvailable(u, after))
                .ToList();
        }
    }
}
