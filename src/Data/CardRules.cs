using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KingdomRogue.Core;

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

        /// <summary>占用王卡上限的流派数。同一流派的普通王卡和进阶王卡合计只占 1。</summary>
        public static int KingCards(IReadOnlyDictionary<string, int> picks)
        {
            var schools = new HashSet<School>();
            foreach (var d in Owned(picks))
                if (d.IsKing && !d.FusionKing)
                    schools.Add(d.School);
            return schools.Count;
        }

        public static bool KingSchoolOwned(IReadOnlyDictionary<string, int> picks, School school) =>
            Owned(picks).Any(d => d.IsKing && !d.FusionKing && d.HasSchool(school));

        /// <summary>A card whose required card is no longer owned (e.g. taken by the old 背叛之约) stays in the run but has no effect.</summary>
        public static bool IsDormant(UpgradeDef def, IReadOnlyDictionary<string, int> picks)
        {
            if (def == null || def.Requires == null)
                return false;
            if (def.Id == "build_iron" && TechUnlocked(iron: false))
                return false;
            return !picks.TryGetValue(def.Requires, out var r) || r <= 0;
        }

        private static void WriteFlags(Kingdom kingdom, bool wantStone, bool wantIron)
        {
            try { kingdom.SendTechState(wantStone, wantIron); }
            catch { }
            kingdom.StoneBuildingUnlocked = wantStone;
            kingdom.IronBuildingUnlocked = wantIron;
            kingdom.clientsideStoneTechCapture = wantStone;
            kingdom.clientsideIronTechCapture = wantIron;
        }

        /// <summary>DebugTools cannot be used as a generic argument; its singleton base fails to load. Find the behaviour by name.</summary>
        private static bool PressAge(string method)
        {
            try
            {
                var hinted = new List<string>();
                foreach (var b in GameAccess.FindAll<UnityEngine.MonoBehaviour>(includeInactive: true))
                {
                    if (b == null)
                        continue;
                    Type type;
                    try { type = b.GetType(); }
                    catch { continue; }
                    if (type.Name.IndexOf("Debug", StringComparison.Ordinal) >= 0 || type.Name.IndexOf("Tech", StringComparison.Ordinal) >= 0)
                    {
                        if (hinted.Count < 12 && !hinted.Contains(type.Name))
                            hinted.Add(type.Name);
                    }
                    if (type.Name != "DebugTools")
                        continue;
                    var found = type.GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (found == null)
                    {
                        RogueLog.Info("[tech] " + method + " missing");
                        return false;
                    }
                    found.Invoke(b, null);
                    RogueLog.Info("[tech] pressed " + method);
                    return true;
                }
                RogueLog.Info("[tech] DebugTools not in scene hints=" + string.Join(",", hinted));
                return false;
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[tech] press " + method + ": " + ex.GetType().Name + " " + ex.Message);
                return false;
            }
        }

        private static bool Reach(Kingdom kingdom, bool wantStone, bool wantIron, bool allowRaise)
        {
            var button = !wantStone && !wantIron ? "OnButtonSetTechAgeNone"
                : wantStone && !wantIron ? "OnButtonSetTechAgeStone"
                : "OnButtonSetTechAgeIron";
            PressAge(button);
            WriteFlags(kingdom, wantStone, wantIron);
            if (kingdom.StoneBuildingUnlocked == wantStone && kingdom.IronBuildingUnlocked == wantIron)
                return true;
            if (!allowRaise || (!wantStone && !wantIron))
            {
                RogueLog.Info($"[tech] could not reach stone={wantStone} iron={wantIron} now stone={kingdom.StoneBuildingUnlocked} iron={kingdom.IronBuildingUnlocked}");
                return false;
            }
            foreach (TechnologyAge age in Enum.GetValues(typeof(TechnologyAge)))
            {
                try { kingdom.SetMinimumTechAge(age); }
                catch { continue; }
                WriteFlags(kingdom, wantStone, wantIron);
                if (kingdom.StoneBuildingUnlocked == wantStone && kingdom.IronBuildingUnlocked == wantIron)
                    return true;
            }
            RogueLog.Info($"[tech] could not reach stone={wantStone} iron={wantIron} now stone={kingdom.StoneBuildingUnlocked} iron={kingdom.IronBuildingUnlocked}");
            return false;
        }

        private static bool TechUnlocked(bool iron)
        {
            var kingdom = GameAccess.Kingdom;
            if (kingdom == null)
                return false;
            try { return iron ? kingdom.IronBuildingUnlocked : kingdom.StoneBuildingUnlocked; }
            catch { return false; }
        }

        /// <summary>石头已解锁则石匠卡退出；钢铁已解锁则铁匠卡退出；只有石头时铁匠卡不必先抽到石匠技艺。</summary>
        public static void DebugTechPool()
        {
            var kingdom = GameAccess.Kingdom;
            var run = Run.RunManager.Run;
            if (kingdom == null || run == null)
            {
                RogueLog.Info("[tech] no kingdom");
                return;
            }
            var stone = false;
            var iron = false;
            try
            {
                stone = kingdom.StoneBuildingUnlocked;
                iron = kingdom.IronBuildingUnlocked;
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[tech] read: " + ex.Message);
                return;
            }
            var picks = run.Picks;
            bool Had(string id, out int n) => picks.TryGetValue(id, out n);
            var hadWall = Had("war_wall", out var wall);
            var hadStone = Had("build_stone", out var stoneCard);
            var hadIron = Had("build_iron", out var ironCard);
            UpgradeDef Card(string id) => UpgradeCatalog.Get(id);
            var canLower = false;
            try
            {
                picks["war_wall"] = Math.Max(1, wall);
                picks.Remove("build_stone");
                picks.Remove("build_iron");
                RogueLog.Info($"[tech] start stone={stone} iron={iron}");
                var pressedNone = PressAge("OnButtonSetTechAgeNone");
                WriteFlags(kingdom, false, false);
                var cleared = !kingdom.StoneBuildingUnlocked && !kingdom.IronBuildingUnlocked;
                canLower = pressedNone && cleared;
                RogueLog.Info($"[tech] clear pressed={pressedNone} cleared={cleared} stone={kingdom.StoneBuildingUnlocked} iron={kingdom.IronBuildingUnlocked}");
                var stoneOff = IsAvailable(Card("build_stone"), picks);
                var ironOff = IsAvailable(Card("build_iron"), picks);
                var stoneOn = false;
                var ironOn = false;
                var ironDone = true;
                if (canLower)
                {
                    if (Reach(kingdom, true, false, allowRaise: true))
                    {
                        stoneOn = IsAvailable(Card("build_stone"), picks);
                        ironOn = IsAvailable(Card("build_iron"), picks);
                    }
                    if (Reach(kingdom, true, true, allowRaise: true))
                        ironDone = IsAvailable(Card("build_iron"), picks);
                }
                RogueLog.Info($"[tech] flags stone={kingdom.StoneBuildingUnlocked} iron={kingdom.IronBuildingUnlocked} canLower={canLower} noTech stoneCard={stoneOff} ironCard={ironOff} stoneUnlocked stoneCard={stoneOn} ironCard={ironOn} ironUnlocked ironCard={ironDone}");
            }
            finally
            {
                try
                {
                    if (canLower || stone || iron)
                        Reach(kingdom, stone, iron, allowRaise: stone || iron);
                }
                catch (Exception ex) { RogueLog.Warn("[tech] restore: " + ex.Message); }
                if (hadWall)
                    picks["war_wall"] = wall;
                else
                    picks.Remove("war_wall");
                if (hadStone)
                    picks["build_stone"] = stoneCard;
                else
                    picks.Remove("build_stone");
                if (hadIron)
                    picks["build_iron"] = ironCard;
                else
                    picks.Remove("build_iron");
            }
        }

        /// <summary>A held card whose units do not exist on this island: kept, still counted for school points, but has nothing to act on (F6 shows 本岛无效).</summary>
        public static bool IsMapInvalid(UpgradeDef def) => MapUnits.Blocks(def);

        /// <summary>一次性赠送。熬过第二个血月之后不再进入抽卡；已经拿在手里的不收回。</summary>
        private static readonly HashSet<string> GiftOnce = new()
        {
            "unit_merc", "fus_loan",
            "struct_mint", "struct_barracks", "struct_banner", "struct_brazier",
        };

        public static void DebugGiftPool()
        {
            var run = Run.RunManager.Run;
            if (run == null)
            {
                RogueLog.Info("[gift] no run");
                return;
            }
            var survived = run.RedMoonsSurvived;
            var before = string.Join(",", GiftOnce.Select(id => id + "=" + (run.Picks.TryGetValue(id, out var n) ? n : 0)));
            string Line(int moons)
            {
                run.RedMoonsSurvived = moons;
                var parts = GiftOnce.Select(id =>
                {
                    var def = UpgradeCatalog.Get(id);
                    return id + "=" + (def != null && IsAvailable(def, run.Picks));
                });
                return string.Join(" ", parts);
            }
            try
            {
                var one = Line(1);
                var two = Line(2);
                RogueLog.Info($"[gift] moons1 {one}");
                RogueLog.Info($"[gift] moons2 {two}");
            }
            finally
            {
                run.RedMoonsSurvived = survived;
            }
            var after = string.Join(",", GiftOnce.Select(id => id + "=" + (run.Picks.TryGetValue(id, out var n) ? n : 0)));
            RogueLog.Info($"[gift] held before {before} after {after} restoredMoons={run.RedMoonsSurvived}");
        }

        /// <summary>Set only while building the blood-moon king offer. Normal drafts hide every king, advanced king and fusion king.</summary>
        public static bool AllowKings { get; set; }

        public static bool IsAvailable(UpgradeDef def, IReadOnlyDictionary<string, int> picks)
        {
            var have = picks.TryGetValue(def.Id, out var n) ? n : 0;
            if (have >= def.MaxStacks)
                return false;
            if (GiftOnce.Contains(def.Id) && (Run.RunManager.Run?.RedMoonsSurvived ?? 0) >= 2)
                return false;
            if (MapUnits.Blocks(def))
            {
                MapUnits.LogFiltered(def);
                return false;
            }
            if (def.Id == "build_stone" && TechUnlocked(iron: false))
                return false;
            if (def.Id == "build_iron" && TechUnlocked(iron: true))
                return false;
            if (def.Requires != null && !(def.Id == "build_iron" && TechUnlocked(iron: false))
                && (!picks.TryGetValue(def.Requires, out var r) || r == 0))
                return false;
            if (def.Id == "build_fortify" && (Run.RunManager.Run == null || Run.RunManager.Run.DawnCount <= 0))
                return false;
            if (def.Id == "eco_advisor" && picks.TryGetValue("voy_searoute", out var sea) && sea > 0)
                return false;
            if (def.Id == "voy_searoute" && picks.TryGetValue("eco_advisor", out var advisor) && advisor > 0)
                return false;
            if ((def.Id == "voy_supply" || def.Id == "fus_seatrade") && Systems.SynergyEffects.PurseLevelOf(picks) < 2)
                return false;
            if (def.Id == "rnd_fusion")
                return picks.TryGetValue("rnd_basic", out var basic) && basic > 0
                    && picks.TryGetValue("rnd_advanced", out var advanced) && advanced > 0;
            if ((def.IsKing || def.FusionKing) && !AllowKings)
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
                    return (KingSchoolOwned(picks, def.School) || KingCards(picks) < KingCap) &&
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
            if (def.Id == "fk_whim")
                return HasKing(picks, School.Random)
                    && Owned(picks).Count(d => d.HasSchool(School.Siege) && !d.IsKing && !d.FusionKing) >= 2;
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

        /// <summary>传承「流派偏好」的四条路线，和四张融合王卡的流派一致。守城已含原来的血月。</summary>
        public static readonly FusionPref[] FusionPrefs =
        {
            new() { Id = "fk_camp", Name = "登岛民兵", Schools = new[] { School.Harvest, School.Voyage } },
            new() { Id = "fk_double", Name = "连珠", Schools = new[] { School.Archery, School.Hunt } },
            new() { Id = "fk_stand", Name = "不倒", Schools = new[] { School.Knight, School.Bulwark } },
            new() { Id = "fk_paid", Name = "金矢", Schools = new[] { School.Treasury, School.Crown } },
            new() { Id = "fk_whim", Name = "奇思妙想", Schools = new[] { School.Siege, School.Random } },
        };

        /// <summary>Accepts a fusion-line id or an older single-school name. 血月并进守城，归到「不倒」。</summary>
        public static FusionPref FusionPrefOf(string token)
        {
            if (string.IsNullOrEmpty(token))
                return null;
            foreach (var line in FusionPrefs)
                if (line.Id == token)
                    return line;
            if (!Enum.TryParse<School>(token, out var school))
                return null;
            if (school == School.Blood)
                school = School.Siege;
            foreach (var line in FusionPrefs)
                if (line.Schools.Contains(school))
                    return line;
            return null;
        }

        public static string FusionPrefText(FusionPref line) =>
            line == null ? "" : line.Name + "（" + string.Join("、", line.Schools.Select(UpgradeCatalog.SchoolName)) + "）";

        /// <summary>选定路线上的王卡权重 ×5，方便凑出对应的融合王卡。</summary>
        public static bool KingWeightBoost(Run.RunState run, UpgradeDef def)
        {
            if (run == null || def == null || !def.IsKing)
                return false;
            var line = FusionPrefOf(run.PreferredSchool);
            if (line == null)
                return false;
            return line.Schools.Contains(def.School);
        }

        /// <summary>传承里选定路线时，写出这条路线上的流派。</summary>
        public static string PartnerText(FusionPref line)
        {
            if (line == null)
                return "";
            return FusionPrefText(line) + "。这些流派的卡权重 ×1.5，它们的王卡再 ×5";
        }

        /// <summary>已经有一张普通王卡，再看到另一张王卡时，写出能不能融合。</summary>
        public static string SecondKingHint(IReadOnlyDictionary<string, int> picks, UpgradeDef offered)
        {
            if (offered == null || !offered.IsKing || offered.FusionKing)
                return "";
            var owned = Owned(picks).Where(d => d.IsKing && !d.FusionKing).ToList();
            if (owned.Count != 1)
                return "";
            var have = owned[0];
            if (!Partners(have.School).Contains(offered.School))
                return $"不能与已有王卡「{have.Name}」融合";
            var fusion = UpgradeCatalog.All.FirstOrDefault(d => d != null && d.FusionKing && d.HasSchool(have.School) && d.HasSchool(offered.School));
            return fusion != null
                ? $"可以与「{have.Name}」融合成「{fusion.Name}」"
                : $"可以与「{have.Name}」融合";
        }

        internal sealed class FusionPref
        {
            public string Id;
            public string Name;
            public School[] Schools;
        }

        private static School[] Partners(School school) => school switch
        {
            School.Harvest => new[] { School.Voyage },
            School.Voyage => new[] { School.Harvest },
            School.Archery => new[] { School.Hunt },
            School.Hunt => new[] { School.Archery },
            School.Knight => new[] { School.Bulwark },
            School.Bulwark => new[] { School.Knight },
            School.Siege => new[] { School.Random },
            School.Random => new[]
            {
                School.Treasury, School.Harvest, School.Hunt, School.Archery, School.Bulwark,
                School.Knight, School.Siege, School.Crown, School.Voyage,
            },
            School.Treasury => new[] { School.Crown },
            School.Crown => new[] { School.Treasury },
            _ => Array.Empty<School>(),
        };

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
