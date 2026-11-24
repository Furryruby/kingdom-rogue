using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Core;

namespace KingdomRogue.Data
{
    /// <summary>Engineering / special units that a card can boost. A card lists the units it acts on (<see cref="UpgradeDef.RequiresUnits"/>).</summary>
    [Flags]
    internal enum UnitKind
    {
        None = 0,
        Catapult = 1,
        Ballista = 2,
        Pikeman = 4,
        Bomb = 8,
        Ninja = 16,
        Berserker = 32,
        Ghost = 64,
        All = 127,
    }

    /// <summary>
    /// Which units exist on the current map. Static table keyed by <c>BiomeHolder.Inst.BiomeIndex</c> (offline research, still to be
    /// confirmed in game), unioned with what is actually present on the island right now (a unit that exists is always usable).
    /// </summary>
    internal static class MapUnits
    {
        public const int OakAndBirch = 0, Shogun = 1, Deadlands = 2, Norselands = 3, K80s = 4, Greece = 5;

        private const UnitKind Core4 = UnitKind.Catapult | UnitKind.Ballista | UnitKind.Pikeman | UnitKind.Bomb;

        /// <summary>
        /// Biome index -> units the map is expected to have (source: docs/调研/v2技术调研_A.md §2.2).
        /// Norse: no catapult workshop (replaced by a shield NPC shop), no pike shop (replaced by the berserker shop), tower ballistas replaced
        /// by fire-oil towers (only hermit-house ballistas remain, found at runtime). Greece: bombs are unlikely (found at runtime if present).
        /// Ghosts are a timed summon: Hel's Head (Norse) and Cerberus steed ability (Greece).
        /// </summary>
        private static readonly Dictionary<int, UnitKind> Table = new()
        {
            [OakAndBirch] = Core4,
            [Shogun] = Core4 | UnitKind.Ninja,
            [Deadlands] = Core4,
            [Norselands] = UnitKind.Bomb | UnitKind.Berserker | UnitKind.Ghost,
            [K80s] = Core4,
            [Greece] = UnitKind.Catapult | UnitKind.Ballista | UnitKind.Pikeman | UnitKind.Ghost,
        };

        private static readonly (UnitKind kind, string name)[] Names =
        {
            (UnitKind.Catapult, "投石机"), (UnitKind.Ballista, "弩炮"), (UnitKind.Pikeman, "长矛兵"), (UnitKind.Bomb, "炸弹"),
            (UnitKind.Ninja, "忍者"), (UnitKind.Berserker, "狂战士"), (UnitKind.Ghost, "战魂"),
        };

        private static readonly string[] BiomeNames = { "原版(橡树桦树)", "Shogun", "Dead Lands", "Norse Lands", "80s", "Call of Olympus" };

        /// <summary>Simulation override: pretend the island is this biome (no runtime evidence is added).</summary>
        public static int? ForcedBiome;

        private static float _cacheAt = -100f;
        private static UnitKind _cache;
        private static int _cacheBiome = -1;
        private static readonly HashSet<string> Logged = new();

        public static string BiomeName(int biome) => biome >= 0 && biome < BiomeNames.Length ? BiomeNames[biome] : $"未知({biome})";

        /// <summary>Current biome index, or -1 when it cannot be read (menu, loading).</summary>
        public static int Biome
        {
            get
            {
                if (ForcedBiome.HasValue)
                    return ForcedBiome.Value;
                return ReadBiome();
            }
        }

        private static int ReadBiome()
        {
            try { return BiomeHolder.Inst != null ? BiomeHolder.Inst.BiomeIndex : -1; }
            catch { return -1; }
        }

        public static string CurrentBiomeName => BiomeName(Biome);

        /// <summary>Units available on the current island (cached for a few seconds because of the runtime scan).</summary>
        public static UnitKind Current
        {
            get
            {
                try
                {
                    if (ForcedBiome.HasValue)
                        return Table.TryGetValue(ForcedBiome.Value, out var forced) ? forced : UnitKind.None;
                    var biome = ReadBiome();
                    if (biome < 0)
                        return UnitKind.All; // map unknown (menu / loading): do not filter anything
                    var now = UnityEngine.Time.realtimeSinceStartup;
                    if (biome == _cacheBiome && now - _cacheAt < 5f)
                        return _cache;
                    var units = Table.TryGetValue(biome, out var t) ? t : UnitKind.None;
                    units |= ScanPresent(units);
                    _cache = units;
                    _cacheAt = now;
                    _cacheBiome = biome;
                    return units;
                }
                catch
                {
                    // Outside the game (card export tool) nothing can be read: report every unit so descriptions list them all.
                    return UnitKind.All;
                }
            }
        }

        public static void InvalidateCache() => _cacheAt = -100f;

        private static bool Any<T>(bool inactive = false) where T : UnityEngine.Object => GameAccess.FindAll<T>(inactive).Length > 0;

        /// <summary>Units that physically exist on this island and are not already known from the table.</summary>
        private static UnitKind ScanPresent(UnitKind known)
        {
            var found = UnitKind.None;
            if ((known & UnitKind.Catapult) == 0 && Any<Catapult>()) found |= UnitKind.Catapult;
            if ((known & UnitKind.Ballista) == 0 && Any<Ballista>()) found |= UnitKind.Ballista;
            if ((known & UnitKind.Pikeman) == 0 && Any<Pikeman>()) found |= UnitKind.Pikeman;
            if ((known & UnitKind.Bomb) == 0 && (Any<BombablePortal>() || Any<Bomb>() || Any<PayableBombPurchase>())) found |= UnitKind.Bomb;
            if ((known & UnitKind.Ninja) == 0 && Any<Ninja>()) found |= UnitKind.Ninja;
            if ((known & UnitKind.Berserker) == 0 && Any<Berserker>()) found |= UnitKind.Berserker;
            if ((known & UnitKind.Ghost) == 0 && (Any<HelsGhost>() || Any<HelsHead>(true) || Any<SummonGhostSteedAbility>(true))) found |= UnitKind.Ghost;
            return found;
        }

        public static bool HasAny(UnitKind mask) => mask == UnitKind.None || (Current & mask) != UnitKind.None;

        public static bool Has(UnitKind unit) => (Current & unit) != UnitKind.None;

        /// <summary>True when the card names units and none of them exists here.</summary>
        public static bool Blocks(UpgradeDef def) => def != null && def.RequiresUnits != UnitKind.None && !HasAny(def.RequiresUnits);

        /// <summary>Logs (once per card and biome) that a card was kept out of the pool.</summary>
        public static void LogFiltered(UpgradeDef def)
        {
            var key = def.Id + "|" + Biome;
            if (Logged.Add(key))
                RogueLog.Info($"Card filtered by biome: {def.Id} (biome={CurrentBiomeName})");
        }

        public static string UnitName(UnitKind unit)
        {
            // Norse only keeps hermit-house ballistas.
            if (unit == UnitKind.Ballista && Biome == Norselands)
                return "隐士屋弩炮";
            foreach (var (kind, name) in Names)
                if (kind == unit)
                    return name;
            return unit.ToString();
        }

        /// <summary>Names of the units in <paramref name="mask"/> that exist here (all of them when none does, e.g. for a greyed-out card).</summary>
        public static string NamesOf(UnitKind mask)
        {
            var avail = Current;
            var list = Names.Where(n => (mask & n.kind) != 0 && (avail & n.kind) != 0).Select(n => UnitName(n.kind)).ToList();
            if (list.Count == 0)
                list = Names.Where(n => (mask & n.kind) != 0).Select(n => UnitName(n.kind)).ToList();
            return string.Join("、", list);
        }

        /// <summary>Static-table description of where a card can appear (for the card list export).</summary>
        public static string Describe(UnitKind mask)
        {
            if (mask == UnitKind.None)
                return "";
            var maps = new List<string>();
            for (var b = 0; b < BiomeNames.Length; b++)
                if (Table[b] != UnitKind.None && (Table[b] & mask) != UnitKind.None)
                    maps.Add(BiomeNames[b]);
            // Units found only by the runtime scan.
            if ((mask & UnitKind.Ballista) != 0 && (Table[Norselands] & mask) == UnitKind.None)
                maps.Add("Norse Lands(仅本岛有隐士屋弩炮时)");
            if ((mask & UnitKind.Bomb) != 0 && (Table[Greece] & mask) == UnitKind.None)
                maps.Add("Call of Olympus(仅本岛有炸弹时)");
            return string.Join("、", maps);
        }

        public static string Dump() => $"biome={CurrentBiomeName} units=[{string.Join(",", Names.Where(n => Has(n.kind)).Select(n => n.kind))}]";
    }
}
