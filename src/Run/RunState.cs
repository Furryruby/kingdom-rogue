using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using KingdomRogue.Core;
using KingdomRogue.Data;

namespace KingdomRogue.Run
{
    internal sealed class StructureRecord
    {
        public int Land { get; set; }
        public string Kind { get; set; }
        public float X { get; set; }
        public int Counter { get; set; }
    }

    /// <summary>One stack of a K8/K9 negative effect.</summary>
    internal sealed class NegativeGain
    {
        public string Id { get; set; }
        /// <summary>Run dawn count when it was drawn.</summary>
        public int Day { get; set; }
    }

    internal sealed class HarvestDrop
    {
        public int Land { get; set; }
        public float X { get; set; }
    }

    internal sealed class VeteranBuffRecord
    {
        public int Id { get; set; }
        public int Land { get; set; }
        public string Kind { get; set; }
        public float X { get; set; }
        public int Stacks { get; set; }
    }

    internal sealed class VeteranPerson
    {
        public int Land { get; set; }
        public string Kind { get; set; }
        public float X { get; set; }
    }

    internal sealed class ElitePerson
    {
        public int Land { get; set; }
        public string School { get; set; }
        public float X { get; set; }
    }

    /// <summary>出航时记下的乘客。换岛会生成新人，靠种类和船位认回来。</summary>
    internal sealed class PendingSailor
    {
        public string Kind { get; set; } = "";
        public int Slot { get; set; } = -1;
        public int Stacks { get; set; }
        public int VeteranId { get; set; }
        public bool InSquad { get; set; }
        public bool Grant { get; set; }
        public string School { get; set; } = "";
        public float X { get; set; }
        public int Land { get; set; }
    }

    internal sealed class RunState
    {
        public int Version { get; set; } = 1;
        public string CampaignKey { get; set; }
        public string RunId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        /// <summary>CampaignSaveData.realStartDateTime of the game this run was started in; 0 = unknown (runs saved before v0.5.3).</summary>
        public int CampaignStamp { get; set; }
        public Dictionary<string, int> Picks { get; set; } = new();
        public List<string> PickOrder { get; set; } = new();
        /// <summary>Cards chosen from a draft. Random grants are not listed, so they do not move school weights.</summary>
        public List<string> WeightPicks { get; set; } = new();
        /// <summary>How many stacks of each card arrived through a random grant.</summary>
        public Dictionary<string, int> RandomStacks { get; set; } = new();
        /// <summary>奇思妙想今天的四个原始百分比：移速、攻速、工作、生命。没有这张卡时为空。</summary>
        public List<int> WhimRaw { get; set; } = new();
        /// <summary>Each player-facing school starts at 10. Rebuilt from <see cref="WeightPicks"/>.</summary>
        public List<int> SchoolWeight { get; set; } = new();
        public int PendingDrafts { get; set; }
        public List<string> CurrentOffer { get; set; } = new();
        /// <summary>Obsolete (v2 free rerolls). Only read from old saves and moved into <see cref="RerollCharges"/> once (<see cref="RerollMigrated"/>).</summary>
        public int FreeRerolls { get; set; }
        /// <summary>Rerolls spent on the current island (drives the price: 2 + 2 per reroll); reset on every new island.</summary>
        public int PaidRerolls { get; set; }
        /// <summary>J4: reroll charges left. +3 per new island (+bond/legacy extras), carried over; a reroll also costs coins.</summary>
        public int RerollCharges { get; set; }
        /// <summary>FreeRerolls of an old save were already moved into RerollCharges.</summary>
        public bool RerollMigrated { get; set; }
        public HashSet<string> RewardedDawns { get; set; } = new();
        public int DawnCount { get; set; }
        public int LastIslandDay { get; set; } = -1;
        public int LastLand { get; set; } = -1;
        public List<StructureRecord> Structures { get; set; } = new();
        public int Kills { get; set; }
        public int KillCoinDay { get; set; } = -1;
        public int KillCoinsToday { get; set; }
        public int GemShards { get; set; }
        /// <summary>狩猎图腾、皮货贸易、宝石矿脉已经给出的宝石数，最多 10。</summary>
        public int CardGemsGained { get; set; }
        /// <summary>本局摧毁过的传送门。键是岛号、名字和横坐标。</summary>
        public HashSet<string> DestroyedPortals { get; set; } = new();
        /// <summary>老兵传承已经触发过的岛。</summary>
        public HashSet<int> VeteranLands { get; set; } = new();
        /// <summary>战利品架累计的全体攻速，单位是百分点，0 到 10。每天黎明有这张卡时 +1，到 10 停止。</summary>
        public int TrophySpeed { get; set; }
        public int RedMoonsSurvived { get; set; }
        public bool RedMoonTonight { get; set; }
        public bool SacrificeActive { get; set; }
        public int LoanDawnsLeft { get; set; }
        /// <summary>Obsolete (K7: contracts removed). Only read from old saves by the contract migration, then zeroed.</summary>
        public int GreedNightsLeft { get; set; }
        /// <summary>Obsolete (K7), see <see cref="GreedNightsLeft"/>.</summary>
        public int PendingContracts { get; set; }
        /// <summary>Obsolete (K7), see <see cref="GreedNightsLeft"/>.</summary>
        public bool OfferIsContract { get; set; }
        public int DestinyUsedLand { get; set; } = -1;
        public bool Ended { get; set; }
        public Dictionary<string, int> LastVoyage { get; set; } = new();
        public Dictionary<string, int> Veterans { get; set; } = new();
        /// <summary>Which people are veterans for boarding. Saved in the mod run file. Pointers do not survive a reload, so each record is the land, the unit kind and the x when they were marked.</summary>
        public List<VeteranPerson> VeteranPeople { get; set; } = new();
        /// <summary>老兵传承：具体的人身上的层数。换岛、读档后按种类和位置认回来。</summary>
        public List<VeteranBuffRecord> VeteranBuffs { get; set; } = new();
        public int VeteranNextId { get; set; }
        /// <summary>这次出航的乘客。登岛认回之前不要清。</summary>
        public List<PendingSailor> PendingSailors { get; set; } = new();
        /// <summary>已经出航、还没登岛。登岛之前不要把乘客套到新人身上。</summary>
        public bool AwaitingSailorLand { get; set; }
        /// <summary>精英晋升的具体的人。同岛读档按坐标认回。换岛后随船的人按出航记录认回。</summary>
        public List<ElitePerson> ElitePeople { get; set; } = new();
        /// <summary>每种职业已经攒下、还没花掉的全局晋升计数。</summary>
        public Dictionary<string, int> EliteProgress { get; set; } = new();
        /// <summary>这一局已经结束，战役开始时间没变之前不开始下一局的抽卡。</summary>
        public bool AwaitingNewGame { get; set; }
        public int Voyages { get; set; }
        public HashSet<int> VisitedLands { get; set; } = new();
        /// <summary>Special buildings waiting to be placed by hand (key = StructureKind name).</summary>
        public Dictionary<string, int> Backpack { get; set; } = new();
        /// <summary>流民归心: vagrants called on the day that began with dawn number RallyDawn.</summary>
        public int RallyCalls { get; set; }
        public int RallyDawn { get; set; } = -1;

        // ───────────── Spare purse (H2, economy bond level II+) ─────────────
        /// <summary>Coins in the spare purse (the only bond state that is saved: it is not derivable from the cards).</summary>
        public int SpareCoins { get; set; }
        /// <summary>How much of <see cref="SpareCoins"/> came out of 1P. Old saves leave this 0 and the whole pool is treated as 1P's.</summary>
        public int SpareFrom0 { get; set; }
        /// <summary>How much of <see cref="SpareCoins"/> came out of 2P.</summary>
        public int SpareFrom1 { get; set; }
        /// <summary>SpareCoins at the last game save (IslandSaveData.SerializeObjects); restored when the game loads from a save.</summary>
        public int SpareCoinsAtSave { get; set; }

        // ───────────── Legacy shop (F) ─────────────
        /// <summary>The legacy panel is waiting for this new dynasty (game paused, no draft is generated until confirmed).</summary>
        public bool LegacyOpen { get; set; }
        /// <summary>Start-of-run legacy effects were handed out once; never again (also not after reloading the save).</summary>
        public bool LegacyApplied { get; set; }
        /// <summary>Heirloom offers (3 random basic cards, pick 1) still to show.</summary>
        public int PendingHeirloom { get; set; }
        /// <summary>The open offer is an heirloom offer (not rerollable).</summary>
        public bool OfferIsHeirloom { get; set; }
        /// <summary>Consecutive picked drafts whose offer held no Epic card (for the 史诗保底 legacy item).</summary>
        public int PityMisses { get; set; }
        /// <summary>School id (School enum name) with ×1.5 draft weight this dynasty; empty = none.</summary>
        public string PreferredSchool { get; set; } = "";

        // ───────────── Difficulty manager (王冠等级) ─────────────
        /// <summary>The crown-level selection panel is waiting (opens after the legacy shop; no draft is generated until confirmed).</summary>
        public bool CrownOpen { get; set; }
        /// <summary>The crown level of this run was chosen (or this is an old run, treated as level 0); it never changes afterwards.</summary>
        public bool CrownLocked { get; set; }
        /// <summary>Crown level of this run (0 = vanilla 非常困难). Practice mode ignores it, see <see cref="DifficultyManager.Level"/>.</summary>
        public int CrownLevel { get; set; }
        /// <summary>The three start blessings on offer (ids), rolled once when the panel first opens.</summary>
        public List<string> BlessingOffer { get; set; } = new();
        /// <summary>Chosen start blessing id; empty = none yet.</summary>
        public string BlessingId { get; set; } = "";
        /// <summary>Shuffled start-penalty ids rolled once; the first N (N = penalties of the crown level) are active.</summary>
        public List<string> PenaltyPool { get; set; } = new();
        /// <summary>The one-shot start effects of blessing/penalties were handed out (never twice).</summary>
        public bool CrownApplied { get; set; }
        /// <summary>The campaign was won (Game.DefeatGreed) and the points were settled.</summary>
        public bool Won { get; set; }

        // ───────────── v4 cards ─────────────
        /// <summary>Of <see cref="PendingDrafts"/>, how many came from the periodic dawn draft (远洋商路 adds choices to those).</summary>
        public int PendingPeriodic { get; set; }
        /// <summary>Of <see cref="PendingDrafts"/>, how many are the blood-moon king offers (consumed first).</summary>
        public int PendingKingDrafts { get; set; }
        /// <summary>The open offer is the blood-moon king draft (kept through rerolls).</summary>
        public bool OfferIsKingDraft { get; set; }
        /// <summary>Tonight's red moon is a scheduled boss day, not only a retaliation moon.</summary>
        public bool ScheduledBloodMoon { get; set; }
        /// <summary>The open offer is a periodic draft (kept through rerolls).</summary>
        public bool OfferIsPeriodic { get; set; }
        /// <summary>远洋商路: new islands landed on while owning the card (capped at VoyageEffects.SeaRouteMax).</summary>
        public int SeaRouteBonus { get; set; }
        /// <summary>登陆战: land index of the old island just returned to, or -1.</summary>
        public int LandingBattleLand { get; set; } = -1;
        /// <summary>登陆战: dawns still covered on <see cref="LandingBattleLand"/>, counting the arrival day.</summary>
        public int LandingBattleLeft { get; set; }
        /// <summary>顺风 / 猎物丰登 / 登陆饷 share the island of the latest landing.</summary>
        public int ShoreLand { get; set; } = -1;
        /// <summary>顺风: arrival day still running.</summary>
        public int ShoreMoveLeft { get; set; }
        /// <summary>猎物丰登: days of extra hunt gold still running, counting the arrival day.</summary>
        public int ShoreHuntLeft { get; set; }
        /// <summary>登陆饷: dawn payments still owed. The arrival day does not pay.</summary>
        public int ShorePayLeft { get; set; }
        /// <summary>K7: the contract/curse migration already ran on this save.</summary>
        public bool ContractsMigrated { get; set; }

        /// <summary>K8/K9: every negative stack drawn this run, in order.</summary>
        public List<NegativeGain> Negatives { get; set; } = new();
        /// <summary>先见: the two negatives offered (empty = no choice open).</summary>
        public List<string> NegativeChoice { get; set; } = new();
        /// <summary>Draws ("periodic" / "blood") waiting behind an open 先见 choice.</summary>
        public List<string> NegativeQueue { get; set; } = new();
        /// <summary>Negatives drawn since the details panel was last opened (marked 「新」).</summary>
        public List<string> NegativeNew { get; set; } = new();
        /// <summary>N6: dawn count whose noon raid already ran.</summary>
        public int NoonRaidDawn { get; set; } = -1;
        /// <summary>R6: spawn day / land of the latest 血月频繁 stack; blood moons before it keep the old interval.</summary>
        public int BloodRushAnchor { get; set; }
        public int BloodRushLand { get; set; } = -1;

        // ───────────── v5 economy ─────────────
        /// <summary>K26: royal-bank interest waiting for a banker on this island (moved into Banker._stashedCoins as soon as one exists).</summary>
        public int TreasuryPending { get; set; }
        /// <summary>K28: accumulated equivalent monster-growth days; -1 = not started (initialised from the current reign day).</summary>
        public float EquivDays { get; set; } = -1f;

        // ───────────── K33 combat bonds (BondEffects) ─────────────
        /// <summary>狩猎 3 点: rabbits (any Critter) / deer killed while the bond was active.</summary>
        public int BondHuntRabbits { get; set; }
        public int BondHuntDeer { get; set; }
        /// <summary>航海: new islands landed on with the bond at 3 points (attack speed) / 6 points (double-damage chance).</summary>
        public int BondVoyageIslands { get; set; }
        public int BondVoyageCritIslands { get; set; }
        /// <summary>岛志已经记过的岛。每座岛只加一次，回到没记过的岛也算。</summary>
        public HashSet<int> IslandLogLands { get; set; } = new();
        /// <summary>航海羁绊已经送过人的岛。每座岛只送一次。</summary>
        public HashSet<int> VoyageBroughtLands { get; set; } = new();
        /// <summary>已经打开过的正式抽卡次数（重抽不加）。王室顾问在奇数次多 1 个选项。</summary>
        public int DraftSerial { get; set; }
        /// <summary>融合王卡已经满足条件、但还没被抽到的正式抽卡次数。满 5 必须出现。</summary>
        public int FusionKingWait { get; set; }
        /// <summary>国库 3 点: dawn count whose 5-coin pay succeeded (the bonus lasts until the next dawn).</summary>
        public int BondPayDawn { get; set; } = -1;
        /// <summary>远航补给: land and the dawn count at which the price cut ends.</summary>
        public int SupplyLand { get; set; } = -1;
        public int SupplyUntilDawn { get; set; }
        /// <summary>国库 6 点 royal guard: land the guards belong to; per side -1 = alive, otherwise the dawn count at which it is (re)spawned.</summary>
        public int GuardLand { get; set; } = -1;
        public int GuardLeftDue { get; set; }
        public int GuardRightDue { get; set; }
        /// <summary>Lands whose royal guard squads were raised once (coming back adopts them instead of raising new ones).</summary>
        public HashSet<int> GuardLands { get; set; } = new();
        /// <summary>丰收 6 点: special coins held by knights / squires per land (key = land as text), handed out again after a load.</summary>
        public Dictionary<string, int> HarvestHeld { get; set; } = new();
        /// <summary>丰收 6 点: special coins lying on the ground (they are not in the game save and are spawned again after a load).</summary>
        public List<HarvestDrop> HarvestGround { get; set; } = new();

        public int Stacks(string id) => id != null && Picks.TryGetValue(id, out var n) ? n : 0;
    }

    internal sealed class MetaState
    {
        /// <summary>Total legacy points earned so far (spent points are tracked separately, available = Legacy - LegacySpent).</summary>
        public int Legacy { get; set; }
        /// <summary>Legacy shop purchases: item id -> level. Missing in old meta.json = empty.</summary>
        public Dictionary<string, int> LegacyUpgrades { get; set; } = new();
        public int LegacySpent { get; set; }
        /// <summary>Last school picked for 流派偏好 (default for the next dynasty).</summary>
        public string LegacySchool { get; set; } = "";
        public int RunsFinished { get; set; }
        public int BestDawns { get; set; }
        public int BestPicks { get; set; }
        public HashSet<string> HermesForcedCampaigns { get; set; } = new();
        /// <summary>
        /// Campaigns where a monarch bought the vanilla bag upgrade. A bare campaign key is player 0 (saves from before per-player keys).
        /// New marks are "campaign#0" / "campaign#1".
        /// </summary>
        public HashSet<string> HermesBoughtCampaigns { get; set; } = new();

        public bool HermesBoughtFor(string campaign, int player)
        {
            if (string.IsNullOrEmpty(campaign))
                return false;
            HermesBoughtCampaigns ??= new HashSet<string>();
            if (HermesBoughtCampaigns.Contains(campaign + "#" + player))
                return true;
            return player == 0 && HermesBoughtCampaigns.Contains(campaign);
        }

        public void MarkHermesBought(string campaign, int player)
        {
            HermesBoughtCampaigns ??= new HashSet<string>();
            HermesBoughtCampaigns.Add(campaign + "#" + player);
        }

        public bool HermesForcedFor(string campaign, int player)
        {
            if (string.IsNullOrEmpty(campaign))
                return false;
            HermesForcedCampaigns ??= new HashSet<string>();
            if (HermesForcedCampaigns.Contains(campaign + "#" + player))
                return true;
            return player == 0 && HermesForcedCampaigns.Contains(campaign);
        }

        public void MarkHermesForced(string campaign, int player)
        {
            HermesForcedCampaigns ??= new HashSet<string>();
            HermesForcedCampaigns.Add(campaign + "#" + player);
        }

        public void ClearHermesForced(string campaign, int player)
        {
            HermesForcedCampaigns ??= new HashSet<string>();
            HermesForcedCampaigns.Remove(campaign + "#" + player);
            if (player == 0)
                HermesForcedCampaigns.Remove(campaign);
        }

        // ───────────── Difficulty manager (§4): highest unlocked crown level and wins per level ─────────────
        /// <summary>Highest unlocked crown level (0 = only the baseline). Missing in old meta.json = 0.</summary>
        public int HighestCrown { get; set; }
        /// <summary>Wins per crown level (key = level as text).</summary>
        public Dictionary<string, int> CrownWins { get; set; } = new();
        /// <summary>Level picked last time (the default of the next selection).</summary>
        public int SelectedCrown { get; set; }
    }

    internal static class RunStore
    {
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

        public static string Dir
        {
            get
            {
                var dir = Path.Combine(BepInEx.Paths.ConfigPath, "KingdomRogue");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string RunPath(string key) => Path.Combine(Dir, $"run_{key}.json");
        private static string MetaPath => Path.Combine(Dir, "meta.json");

        public static RunState LoadRun(string key)
        {
            try
            {
                var path = RunPath(key);
                if (File.Exists(path))
                {
                    var run = JsonSerializer.Deserialize<RunState>(File.ReadAllText(path), Json);
                    if (run != null)
                    {
                        run.CampaignKey = key;
                        run.PreferredSchool ??= "";
                        run.BlessingOffer ??= new List<string>();
                        run.PenaltyPool ??= new List<string>();
                        run.BlessingId ??= "";
                        run.VeteranPeople ??= new List<VeteranPerson>();
                        run.ElitePeople ??= new List<ElitePerson>();
                        run.EliteProgress ??= new Dictionary<string, int>();
                        run.CrownLevel = DifficultyRules.Clamp(run.CrownLevel);
                        return run;
                    }
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"LoadRun({key}) failed, starting fresh: {ex.Message}");
            }
            return new RunState { CampaignKey = key };
        }

        public static void SaveRun(RunState run)
        {
            if (run?.CampaignKey == null)
                return;
            try
            {
                var path = RunPath(run.CampaignKey);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(run, Json));
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            catch (Exception ex)
            {
                RogueLog.Warn("SaveRun failed: " + ex.Message);
            }
        }

        public static void ArchiveRun(RunState run)
        {
            if (run?.CampaignKey == null)
                return;
            try
            {
                var path = RunPath(run.CampaignKey);
                if (File.Exists(path))
                    File.Move(path, Path.Combine(Dir, $"ended_{run.CampaignKey}_{run.RunId}.json"), true);
            }
            catch (Exception ex)
            {
                RogueLog.Warn("ArchiveRun failed: " + ex.Message);
            }
        }

        /// <summary>Archives the run file of <paramref name="key"/> if there is one (no legacy points). Returns the archived run id, or null.</summary>
        public static string ArchiveKey(string key)
        {
            try
            {
                var path = RunPath(key);
                if (!File.Exists(path))
                    return null;
                string id = null;
                try { id = JsonSerializer.Deserialize<RunState>(File.ReadAllText(path), Json)?.RunId; }
                catch { }
                id ??= DateTime.Now.ToString("yyyyMMddHHmmss");
                File.Move(path, Path.Combine(Dir, $"ended_{key}_{id}.json"), true);
                return id;
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"ArchiveKey({key}) failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>Renames run_ch{challenge}_c{k}.json to c{k-1} for every k above <paramref name="deletedIndex"/>, lowest first.</summary>
        public static List<string> ShiftDown(int challenge, int deletedIndex)
        {
            var moved = new List<string>();
            try
            {
                var prefix = $"run_ch{challenge}_c";
                var indices = new List<int>();
                foreach (var f in Directory.GetFiles(Dir, prefix + "*.json"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (int.TryParse(name.Substring(prefix.Length), out var k) && k > deletedIndex)
                        indices.Add(k);
                }
                indices.Sort();
                foreach (var k in indices)
                {
                    var from = RunPath($"ch{challenge}_c{k}");
                    var to = RunPath($"ch{challenge}_c{k - 1}");
                    if (File.Exists(to))
                        ArchiveKey($"ch{challenge}_c{k - 1}");
                    File.Move(from, to);
                    moved.Add($"c{k}->c{k - 1}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"ShiftDown(ch{challenge}, c{deletedIndex}) failed: {ex.Message}");
            }
            return moved;
        }

        public static MetaState LoadMeta()
        {
            try
            {
                if (File.Exists(MetaPath))
                {
                    // Old meta.json files have no legacy-shop fields: the property initialisers give empty/0 defaults.
                    var meta = JsonSerializer.Deserialize<MetaState>(File.ReadAllText(MetaPath), Json) ?? new MetaState();
                    LegacyShop.Sanitize(meta);
                    meta.CrownWins ??= new Dictionary<string, int>();
                    meta.HighestCrown = DifficultyRules.Clamp(meta.HighestCrown);
                    meta.SelectedCrown = Math.Max(0, Math.Min(meta.HighestCrown, meta.SelectedCrown));
                    return meta;
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("LoadMeta failed: " + ex.Message);
            }
            var fresh = new MetaState();
            LegacyShop.Sanitize(fresh);
            return fresh;
        }

        public static void SaveMeta(MetaState meta)
        {
            try { File.WriteAllText(MetaPath, JsonSerializer.Serialize(meta, Json)); }
            catch (Exception ex) { RogueLog.Warn("SaveMeta failed: " + ex.Message); }
        }
    }
}
