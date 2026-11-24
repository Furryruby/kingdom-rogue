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

        public int Stacks(string id) => id != null && Picks.TryGetValue(id, out var n) ? n : 0;
    }

    internal sealed class MetaState
    {
        public int Legacy { get; set; }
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
                    return JsonSerializer.Deserialize<MetaState>(File.ReadAllText(MetaPath), Json) ?? new MetaState();
            }
            catch (Exception ex)
            {
                RogueLog.Warn("LoadMeta failed: " + ex.Message);
            }
            return new MetaState();
        }

        public static void SaveMeta(MetaState meta)
        {
            try { File.WriteAllText(MetaPath, JsonSerializer.Serialize(meta, Json)); }
            catch (Exception ex) { RogueLog.Warn("SaveMeta failed: " + ex.Message); }
        }
    }
}
