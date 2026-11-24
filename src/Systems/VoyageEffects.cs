using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Voyage school: boat capacity, wharf parts, landing rewards, veterans and the Hermes purse.</summary>
    internal static class VoyageEffects
    {
        internal static int VeteranCap => SynergyEffects.VeteranCap; // 15; 25 with the voyage bond II
        internal static readonly string[] VeteranKinds = { "Archer", "Knight", "Worker", "Pikeman", "Farmer" };
        private const float TickInterval = 2f;

        private static readonly Dictionary<IntPtr, int[]> BoatBase = new();
        private static readonly Dictionary<IntPtr, int> WharfBase = new();
        private static float _nextTick;
        private static int _savedFreeParts = -1;

        public static void Patch(Harmony harmony)
        {
            var awake = AccessTools.Method(typeof(Boat), nameof(Boat.Awake));
            if (awake != null)
                harmony.Patch(awake, prefix: new HarmonyMethod(typeof(VoyageEffects), nameof(BoatAwake_Prefix)));
            var sail = AccessTools.Method(typeof(Boat), nameof(Boat.SailAway));
            if (sail != null)
                harmony.Patch(sail, prefix: new HarmonyMethod(typeof(VoyageEffects), nameof(SailAway_Prefix)));
            var start = AccessTools.Method(typeof(Wharf), nameof(Wharf.Start));
            if (start != null)
                harmony.Patch(start, prefix: new HarmonyMethod(typeof(VoyageEffects), nameof(WharfStart_Prefix)),
                    postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(WharfStart_Postfix)));
        }

        public static void Tick()
        {
            if (!RunManager.HasRun || Time.time < _nextTick)
                return;
            _nextTick = Time.time + TickInterval;
            var s = RunManager.Stats;
            try
            {
                foreach (var b in GameAccess.FindAll<Boat>())
                    if (b != null)
                        ApplyCapacity(b, s);
                foreach (var w in GameAccess.FindAll<Wharf>())
                    if (w != null)
                        ApplyWharfWork(w, s);
                ApplyPurse(s);
            }
            catch (Exception ex)
            {
                RogueLog.Debug("VoyageEffects.Tick: " + ex.Message);
            }
        }

        // ───────────── Boat capacity ─────────────

        private static void BoatAwake_Prefix(Boat __instance)
        {
            try
            {
                if (RunManager.HasRun && __instance != null)
                    ApplyCapacity(__instance, RunManager.Stats);
            }
            catch (Exception ex) { RogueLog.Debug("BoatAwake_Prefix: " + ex.Message); }
        }

        private static void ApplyCapacity(Boat b, RogueStats s)
        {
            if (!BoatBase.TryGetValue(b.Pointer, out var baseCaps))
            {
                baseCaps = new[] { b.maxFarmers, b.maxWorkers, b.maxPikemen, b.maxKnights };
                BoatBase[b.Pointer] = baseCaps;
            }
            int Cap(int baseValue, int extra) => Mathf.RoundToInt((baseValue + extra) * s.BoatCapacityMult);
            var farmers = Cap(baseCaps[0], s.BoatExtraFarmers);
            var workers = Cap(baseCaps[1], s.BoatExtraWorkers);
            var pikemen = Cap(baseCaps[2], s.BoatExtraPikemen);
            var knights = Cap(baseCaps[3], s.BoatExtraKnights);
            if (b.maxFarmers == farmers && b.maxWorkers == workers && b.maxPikemen == pikemen && b.maxKnights == knights)
                return;
            b.maxFarmers = farmers;
            b.maxWorkers = workers;
            b.maxPikemen = pikemen;
            b.maxKnights = knights;
            RogueLog.Info($"Boat capacity farmers={farmers} workers={workers} pikemen={pikemen} knights={knights} (base {string.Join("/", baseCaps)})");
        }

        // ───────────── Passengers ─────────────

        private static void SailAway_Prefix(Boat __instance)
        {
            try
            {
                if (!RunManager.HasRun)
                    return;
                var counts = CountPassengers();
                var run = RunManager.Run;
                run.LastVoyage = counts;
                RunManager.MarkDirty();
                RogueLog.Info("Sail away with " + Describe(counts));
            }
            catch (Exception ex) { RogueLog.Warn("SailAway_Prefix: " + ex.Message); }
        }

        private static Dictionary<string, int> CountPassengers()
        {
            var counts = new Dictionary<string, int>();
            foreach (var e in GameAccess.FindAll<Embarkee>(includeInactive: true))
            {
                if (e == null || !e.IsEmbarked)
                    continue;
                var go = e.gameObject;
                string kind =
                    go.GetComponent<Archer>() != null ? "Archer" :
                    go.GetComponent<Knight>() != null ? "Knight" :
                    go.GetComponent<Pikeman>() != null ? "Pikeman" :
                    go.GetComponent<Worker>() != null ? "Worker" :
                    go.GetComponent<Farmer>() != null ? "Farmer" :
                    go.GetComponent<Peasant>() != null ? "Peasant" : "Other";
                counts[kind] = counts.TryGetValue(kind, out var n) ? n + 1 : 1;
            }
            return counts;
        }

        private static string Describe(Dictionary<string, int> counts) =>
            counts == null || counts.Count == 0 ? "(none)" : string.Join(" ", counts.Select(kv => $"{kv.Key}={kv.Value}"));

        private static readonly Dictionary<string, string> KindNames = new()
        {
            ["Archer"] = "弓手", ["Knight"] = "骑士", ["Worker"] = "工人", ["Farmer"] = "农民",
            ["Pikeman"] = "长枪兵", ["Peasant"] = "平民", ["Other"] = "其他",
        };

        private static string DescribeCn(Dictionary<string, int> counts) =>
            counts == null || counts.Count == 0 ? "无" :
            string.Join("、", counts.Select(kv => $"{(KindNames.TryGetValue(kv.Key, out var n) ? n : kv.Key)} {kv.Value}"));

        private static int Count(Dictionary<string, int> counts, string kind) =>
            counts != null && counts.TryGetValue(kind, out var n) ? n : 0;

        public static void OnLanding(RunState run, RogueStats s, bool newLand)
        {
            run.Veterans ??= new Dictionary<string, int>();
            var voyage = run.LastVoyage ?? new Dictionary<string, int>();
            var player = GameAccess.MainPlayer();
            var total = voyage.Where(kv => kv.Key != "Other").Sum(kv => kv.Value);
            if (total == 0 && !newLand)
            {
                RogueLog.Info("Landing on a visited land without recorded passengers: no voyage rewards");
                return;
            }
            run.Voyages++;
            RogueLog.Info($"Landing #{run.Voyages} (new={newLand}) with {Describe(voyage)}");

            if (s.LandingCoinsPerPassenger > 0 && total > 0 && player != null)
            {
                var coins = total * s.LandingCoinsPerPassenger;
                GameAccess.GiveCoins(player, coins);
                RunManager.Push($"随船补给：{total} 名随行者带来 {coins} 金币", RunManager.SchoolColor(School.Voyage));
            }
            if (newLand && s.LandingTradePct > 0f && player != null)
            {
                var coins = Mathf.FloorToInt(GameAccess.Coins(player) * s.LandingTradePct);
                if (coins > 0)
                {
                    GameAccess.GiveCoins(player, coins);
                    RunManager.Push($"海外贸易：+{coins} 金币", RunManager.SchoolColor(School.Voyage));
                }
            }
            var farmers = Count(voyage, "Farmer");
            if (s.MigrantsPerFarmer > 0 && farmers > 0)
            {
                var x = player != null ? player.transform.position.x : 0f;
                UnitSpawner.SpawnAt("Peasant", x, farmers * s.MigrantsPerFarmer);
                RunManager.Push($"移民潮：{farmers * s.MigrantsPerFarmer} 名平民随船而来", RunManager.SchoolColor(School.Voyage));
            }
            foreach (var kind in VeteranKinds)
            {
                var n = Count(voyage, kind);
                if (n > 0)
                    run.Veterans[kind] = Math.Min(VeteranCap, Count(run.Veterans, kind) + n);
            }
            if (s.VeteranArcherPct + s.VeteranKnightPct + s.VeteranWorkerPct + s.VeteranPikemanPct > 0f && total > 0)
            {
                var resolved = DescribeVeteranBonuses(run, s);
                RunManager.Push($"老兵传承：本局老兵 {DescribeCn(run.Veterans)}", RunManager.SchoolColor(School.Voyage), 9f);
                foreach (var line in resolved)
                    RunManager.Push("老兵传承：" + line, RunManager.SchoolColor(School.Voyage), 9f);
                RogueLog.Info("Veterans resolved: " + string.Join("; ", resolved));
            }
            if (newLand && s.LandingExtraDrafts > 0)
            {
                run.PendingDrafts += s.LandingExtraDrafts;
                RunManager.Push($"海上霸主：额外 {s.LandingExtraDrafts} 次抽卡", RunManager.SchoolColor(School.Voyage));
            }
            run.LastVoyage = new Dictionary<string, int>();
        }

        public static void ApplyVeterans(RunState run, RogueStats s)
        {
            // Additive per head: total bonus = headcount x per-head value, applied once as a single multiplier.
            s.ArrowDamageMult *= ArcherMult(s, V(run, "Archer"));
            s.KnightTakenMult *= KnightTakenFactor(s, V(run, "Knight"));
            s.SiegeDamageMult *= PikemanMult(s, V(run, "Pikeman"));
            if (s.VeteranWorkerPct > 0f)
                s.WorkerWorkTimeMult *= WorkerFactor(s, V(run, "Worker"));
            if (s.VeteranFarmers)
                s.FarmYieldBonus += FarmerCoins(V(run, "Farmer"));
        }

        private static int V(RunState run, string kind) => Math.Min(VeteranCap, Count(run.Veterans, kind));
        private static float ArcherMult(RogueStats s, int n) => 1f + s.VeteranArcherPct * n;
        private static float PikemanMult(RogueStats s, int n) => 1f + s.VeteranPikemanPct * n;
        private static float KnightTakenFactor(RogueStats s, int n) => Mathf.Max(0.2f, 1f - s.VeteranKnightPct * n);
        private static float WorkerFactor(RogueStats s, int n) => Mathf.Max(0.5f, 1f - s.VeteranWorkerPct * n);
        private static int FarmerCoins(int n) => n / 5;

        /// <summary>Resolved totals for the landing toast, e.g. "弓手 12 名 → 弓箭伤害 +60%".</summary>
        private static List<string> DescribeVeteranBonuses(RunState run, RogueStats s)
        {
            var parts = new List<string>();
            var a = V(run, "Archer");
            if (a > 0 && s.VeteranArcherPct > 0f)
                parts.Add($"弓手 {a} 名 → 弓箭伤害 +{Mathf.RoundToInt((ArcherMult(s, a) - 1f) * 100f)}%");
            var k = V(run, "Knight");
            if (k > 0 && s.VeteranKnightPct > 0f)
                parts.Add($"骑士 {k} 名 → 受到伤害 -{Mathf.RoundToInt((1f - KnightTakenFactor(s, k)) * 100f)}%");
            var w = V(run, "Worker");
            if (w > 0 && s.VeteranWorkerPct > 0f)
                parts.Add($"工人 {w} 名 → 工时 -{Mathf.RoundToInt((1f - WorkerFactor(s, w)) * 100f)}%");
            var p = V(run, "Pikeman");
            if (p > 0 && s.VeteranPikemanPct > 0f)
                parts.Add($"长枪兵 {p} 名 → 攻城伤害 +{Mathf.RoundToInt((PikemanMult(s, p) - 1f) * 100f)}%");
            var f = V(run, "Farmer");
            if (f > 0 && s.VeteranFarmers)
                parts.Add($"农民 {f} 名 → 每块农田收获 +{FarmerCoins(f)} 金币");
            return parts;
        }

        // ───────────── Wharf ─────────────

        private static void WharfStart_Prefix(Wharf __instance)
        {
            try
            {
                _savedFreeParts = -1;
                if (!RunManager.HasRun || __instance == null || __instance._wasLoaded)
                    return;
                var extra = RunManager.Stats.ExtraBoatParts;
                var cfg = GameAccess.Mgr?.game?.currentLevelConfig;
                if (extra <= 0 || cfg == null)
                    return;
                _savedFreeParts = cfg.freeBoatParts;
                cfg.freeBoatParts = _savedFreeParts + extra;
                RogueLog.Info($"Wharf start: free boat parts {_savedFreeParts} -> {cfg.freeBoatParts}");
            }
            catch (Exception ex) { RogueLog.Debug("WharfStart_Prefix: " + ex.Message); }
        }

        private static void WharfStart_Postfix(Wharf __instance)
        {
            try
            {
                var cfg = GameAccess.Mgr?.game?.currentLevelConfig;
                if (_savedFreeParts >= 0 && cfg != null)
                    cfg.freeBoatParts = _savedFreeParts;
                _savedFreeParts = -1;
                if (RunManager.HasRun && __instance != null)
                    ApplyWharfWork(__instance, RunManager.Stats);
            }
            catch (Exception ex) { RogueLog.Debug("WharfStart_Postfix: " + ex.Message); }
        }

        private static void ApplyWharfWork(Wharf w, RogueStats s)
        {
            if (!WharfBase.TryGetValue(w.Pointer, out var baseWork))
            {
                baseWork = w.workPerPart;
                WharfBase[w.Pointer] = baseWork;
            }
            var work = Mathf.Max(1, Mathf.RoundToInt(baseWork * s.WharfWorkMult));
            if (w.workPerPart == work)
                return;
            w.workPerPart = work;
            RogueLog.Info($"Wharf work per part {baseWork} -> {work}");
        }

        // ───────────── Purse ─────────────

        private static void ApplyPurse(RogueStats s)
        {
            var key = RunManager.Run?.CampaignKey;
            var meta = RunManager.Meta;
            if (key == null || meta == null)
                return;
            meta.HermesForcedCampaigns ??= new HashSet<string>();
            var forced = meta.HermesForcedCampaigns.Contains(key);
            if (!s.HermesPurse && !forced)
                return;
            var player = GameAccess.MainPlayer();
            var wallet = player != null ? player.wallet : null;
            var handler = GameAccess.FindAll<CurrencyBagHandler>().FirstOrDefault(h => h != null);
            if (wallet == null || handler == null)
                return;
            var want = s.HermesPurse ? CurrencyBagType.Hermes : CurrencyBagType.Bag;
            if (s.HermesPurse && !forced)
            {
                if (GameAccess.FindAll<CurrencyBagPayable>(includeInactive: true).Any(p => p != null))
                    return;
                meta.HermesForcedCampaigns.Add(key);
                RunStore.SaveMeta(meta);
            }
            else if (!s.HermesPurse)
            {
                meta.HermesForcedCampaigns.Remove(key);
                RunStore.SaveMeta(meta);
            }
            var target = handler.GetCurrencyBagByType(want, 0);
            if (target == null || wallet._currencyBag == target)
                return;
            handler.ChangeCurrencyBag(want, 0);
            if (!s.HermesPurse)
            {
                // ChangeCurrencyBag also writes the campaign save; put it back so a reload does not bring Hermes back.
                try
                {
                    if (CampaignSaveData.current != null && CampaignSaveData.current.unlockedCurrencyBagType != CurrencyBagType.Bag)
                        CampaignSaveData.current.unlockedCurrencyBagType = CurrencyBagType.Bag;
                }
                catch (Exception ex) { RogueLog.Debug("reset unlockedCurrencyBagType: " + ex.Message); }
            }
            RogueLog.Info($"Purse switched to {want} ({wallet._currencyBag?.name}), saved bag={CampaignSaveData.current?.unlockedCurrencyBagType}");
            if (s.HermesPurse)
                RunManager.Push("赫尔墨斯钱袋：钱袋扩容了", RunManager.SchoolColor(School.Treasury));
        }

        // ───────────── Debug ─────────────

        public static void DebugSimulateLanding()
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            var counts = new Dictionary<string, int>
            {
                ["Archer"] = GameAccess.FindAll<Archer>().Count(u => u != null),
                ["Knight"] = GameAccess.FindAll<Knight>().Count(u => u != null),
                ["Worker"] = GameAccess.FindAll<Worker>().Count(u => u != null),
                ["Farmer"] = GameAccess.FindAll<Farmer>().Count(u => u != null),
                ["Pikeman"] = GameAccess.FindAll<Pikeman>().Count(u => u != null),
            };
            foreach (var k in counts.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList())
                counts.Remove(k);
            run.LastVoyage = counts;
            RogueLog.Info("Debug: simulate landing with " + Describe(counts));
            OnLanding(run, RunManager.Stats, true);
            RunManager.RebuildStats();
            RunManager.MarkDirty();
        }

        public static void Dump()
        {
            var parts = new List<string>();
            var player = GameAccess.MainPlayer();
            var wallet = player != null ? player.wallet : null;
            if (wallet != null)
                parts.Add($"purse={wallet.Coins}/{wallet.TotalCapacity} gems={wallet.Gems} overflow={CurrencyBag.OVERFLOW_LIMIT} bag={wallet._currencyBag?.name} payTaxesAbove={wallet.payTaxesAbove}");
            try { parts.Add($"unlockedBag={CampaignSaveData.current?.unlockedCurrencyBagType}"); }
            catch { }
            foreach (var h in GameAccess.FindAll<CurrencyBagHandler>(includeInactive: true))
                if (h != null)
                    parts.Add($"bagHandler hermes={h._hermesBags?.Length} regular={h._regularBags?.Length} eggs={h._eggBaskets?.Length}");
            var cfg = GameAccess.Mgr?.game?.currentLevelConfig;
            if (cfg != null)
                parts.Add($"freeBoatParts={cfg.freeBoatParts}");
            foreach (var w in GameAccess.FindAll<Wharf>(includeInactive: true))
            {
                if (w == null)
                    continue;
                parts.Add($"wharf@{w.transform.position.x:F0} all={w._allParts?.Count} avail={w._availableParts?.Count} stacked={w._stackedParts?.Count} work={w._currentWork}/{w.workPerPart} launched={w._boatLaunched} price={w.price}");
            }
            foreach (var b in GameAccess.FindAll<Boat>(includeInactive: true))
            {
                if (b == null)
                    continue;
                parts.Add($"boat@{b.transform.position.x:F0} farmers={b.maxFarmers} workers={b.maxWorkers} pikemen={b.maxPikemen} knights={b.maxKnights} archers={b._archerPositions?.Length}");
            }
            var run = RunManager.Run;
            if (run != null)
                parts.Add($"land={run.LastLand} visited=[{string.Join(",", run.VisitedLands ?? new HashSet<int>())}] voyages={run.Voyages} last={Describe(run.LastVoyage)} veterans={Describe(run.Veterans)} embarked={Describe(CountPassengers())} hermesForced={RunManager.Meta?.HermesForcedCampaigns?.Contains(run.CampaignKey)}");
            RogueLog.Info("[voyage] " + string.Join("; ", parts));
        }
    }
}
