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

    internal sealed class RunState
    {
        public int Version { get; set; } = 1;
        public string CampaignKey { get; set; }
        public string RunId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public Dictionary<string, int> Picks { get; set; } = new();
        public List<string> PickOrder { get; set; } = new();
        public int PendingDrafts { get; set; }
        public List<string> CurrentOffer { get; set; } = new();
        public int FreeRerolls { get; set; }
        public int PaidRerolls { get; set; }
        public HashSet<string> RewardedDawns { get; set; } = new();
        public int DawnCount { get; set; }
        public int LastIslandDay { get; set; } = -1;
        public int LastLand { get; set; } = -1;
        public List<StructureRecord> Structures { get; set; } = new();
        public int Kills { get; set; }
        public int GemShards { get; set; }
        public int RedMoonsSurvived { get; set; }
        public bool RedMoonTonight { get; set; }
        public bool SacrificeActive { get; set; }
        public int LoanDawnsLeft { get; set; }
        public int GreedNightsLeft { get; set; }
        public int PendingContracts { get; set; }
        public bool OfferIsContract { get; set; }
        public int DestinyUsedLand { get; set; } = -1;
        public bool Ended { get; set; }
        public Dictionary<string, int> LastVoyage { get; set; } = new();
        public Dictionary<string, int> Veterans { get; set; } = new();
        public int Voyages { get; set; }
        public HashSet<int> VisitedLands { get; set; } = new();
        /// <summary>Special buildings waiting to be placed by hand (key = StructureKind name).</summary>
        public Dictionary<string, int> Backpack { get; set; } = new();

        // ───────────── Spare purse (H2, economy bond level II+) ─────────────
        /// <summary>Coins in the spare purse (the only bond state that is saved: it is not derivable from the cards).</summary>
        public int SpareCoins { get; set; }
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

        public static MetaState LoadMeta()
        {
            try
            {
                if (File.Exists(MetaPath))
                {
                    // Old meta.json files have no legacy-shop fields: the property initialisers give empty/0 defaults.
                    var meta = JsonSerializer.Deserialize<MetaState>(File.ReadAllText(MetaPath), Json) ?? new MetaState();
                    LegacyShop.Sanitize(meta);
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
