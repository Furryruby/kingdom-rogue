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
            // Shogun 有投石机和弩炮，墙边是忍者，没有长矛兵。
            [Shogun] = UnitKind.Catapult | UnitKind.Ballista | UnitKind.Bomb | UnitKind.Ninja,
            [Deadlands] = Core4,
            // 北欧公开页没有投石机、弩炮塔、长矛兵。火焰塔不在这张单位表里。
            [Norselands] = UnitKind.Bomb | UnitKind.Berserker | UnitKind.Ghost,
            [K80s] = Core4,
            // 奥林匹斯的陆地弩炮两份资料对不上，长矛兵公开页是重装步兵。留下弩炮、去掉长矛，使现在的出卡结果保持不变。
            [Greece] = UnitKind.Catapult | UnitKind.Ballista | UnitKind.Ghost,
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

        // ───────────── J6: defense unit / special unit (one each per map) ─────────────

        /// <summary>
        /// 守城单位: the unit the siege cards act on. Oak/Dead Lands/80s/Olympus = catapult, Shogun = pikeman, Norse = hermit-house ballista
        /// (Norse has neither catapults nor pikemen). <see cref="UnitKind.None"/> for an unknown biome.
        /// </summary>
        public static UnitKind DefenseUnit(int biome)
        {
            switch (biome)
            {
                case OakAndBirch:
                case Deadlands:
                case K80s:
                case Greece:
                    return UnitKind.Catapult;
                case Shogun:
                    return UnitKind.Pikeman;
                case Norselands:
                    return UnitKind.None;
                default:
                    return UnitKind.None;
            }
        }

        /// <summary>特殊单位: Shogun = ninja, Norse = berserker, every other map has none (ghosts no longer count).</summary>
        public static UnitKind SpecialUnit(int biome) => biome == Shogun ? UnitKind.Ninja : biome == Norselands ? UnitKind.Berserker : UnitKind.None;

        public static UnitKind DefenseUnit() => DefenseUnit(Biome);

        public static UnitKind SpecialUnit() => SpecialUnit(Biome);

        /// <summary>True when the current map has a special unit.</summary>
        public static bool HasSpecialUnit => SpecialUnit(Biome) != UnitKind.None;

        /// <summary>
        /// Whether the map's special unit can join a knight squad. Berserkers can (<c>Berserker.TryRecruit</c>); ninjas have no follow path
        /// (docs/调研/v3调研_单位.md §2.2), so Shogun squads take the archer fallback instead. Flip this when ninjas get a follow driver.
        /// </summary>
        public static bool SquadSpecialJoins(int biome) => (SpecialUnit(biome) & UnitKind.Berserker) != UnitKind.None;

        /// <summary>Units a siege card may target on <paramref name="biome"/>: the defense unit plus the special unit.</summary>
        public static UnitKind CardUnits(int biome) => DefenseUnit(biome) | SpecialUnit(biome);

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

        /// <summary>
        /// True when the card names units and none of them is this map's defense unit or special unit (J6). The card is then kept out of the pool
        /// (units that merely exist on the island, e.g. tower ballistas on an oak map, do not count). An unreadable map blocks nothing.
        /// </summary>
        public static bool Blocks(UpgradeDef def)
        {
            if (def == null || def.RequiresUnits == UnitKind.None)
                return false;
            var biome = Biome;
            if (biome < 0)
                return false;
            // 卡上写到的单位，静态表里至少要有一种。场上临时扫到的单位不参与挡卡。
            if (!Table.TryGetValue(biome, out var table))
                return true;
            return (table & def.RequiresUnits) == UnitKind.None;
        }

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

        /// <summary>Names of the units in <paramref name="mask"/> this map's siege cards target (all of them when none does, e.g. for a greyed-out card).</summary>
        public static string NamesOf(UnitKind mask)
        {
            var biome = Biome;
            var avail = biome >= 0 && Table.TryGetValue(biome, out var table) ? table : UnitKind.All;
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
                if (Table.TryGetValue(b, out var table) && (table & mask) != UnitKind.None)
                    maps.Add(BiomeNames[b]);
            return maps.Count == 0 ? "不会出现（既不是守城单位也不是特殊单位）" : string.Join("、", maps);
        }

        public static string Dump() => $"biome={CurrentBiomeName} units=[{string.Join(",", Names.Where(n => Has(n.kind)).Select(n => n.kind))}]";
    }
}
