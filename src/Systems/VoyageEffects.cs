using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime;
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
                harmony.Patch(awake, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(BoatAwake_Postfix)));
            var on = AccessTools.Method(typeof(Boat), "OnEnable");
            if (on != null)
                harmony.Patch(on, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(BoatAwake_Postfix)));
            var spawn = AccessTools.Method(typeof(CampaignSaveData), "SpawnCarryForwardUnits");
            if (spawn != null)
                harmony.Patch(spawn, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(SpawnCarry_Postfix)));
            var canEmbark = AccessTools.PropertyGetter(typeof(EmbarkableRegistrar), nameof(EmbarkableRegistrar.CanPikemenAndFarmersEmbarkMainBoat));
            if (canEmbark != null)
                harmony.Patch(canEmbark, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(CanPikemenAndFarmersEmbark_Postfix)));
            var sail = AccessTools.Method(typeof(Boat), nameof(Boat.SailAway));
            if (sail != null)
                harmony.Patch(sail, prefix: new HarmonyMethod(typeof(VoyageEffects), nameof(SailAway_Prefix)));
            var start = AccessTools.Method(typeof(Wharf), nameof(Wharf.Start));
            if (start != null)
                harmony.Patch(start, prefix: new HarmonyMethod(typeof(VoyageEffects), nameof(WharfStart_Prefix)),
                    postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(WharfStart_Postfix)));
            var bagPay = AccessTools.Method(typeof(CurrencyBagPayable), nameof(CurrencyBagPayable.OnPayHandler));
            if (bagPay != null)
                harmony.Patch(bagPay, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(BagPay_Postfix)));
        }

        public static void Tick()
        {
            if (!RunManager.HasRun || Time.time < _nextTick)
                return;
            _nextTick = Time.time + TickInterval;
            // Between a campaign switch and RunManager reloading, Run/Stats still belong to the previous campaign; ChangeCurrencyBag would
            // write that campaign's Hermes bag into the new campaign's save.
            if (!GameAccess.IsPlaying || RunManager.Run.CampaignKey != GameAccess.CampaignKey)
                return;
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

        private static void BoatAwake_Postfix(Boat __instance)
        {
            try
            {
                if (RunManager.HasRun && __instance != null)
                    ApplyCapacity(__instance, RunManager.Stats);
            }
            catch (Exception ex) { RogueLog.Debug("BoatAwake_Postfix: " + ex.Message); }
        }

        private static bool? _vanillaFarmersEmbark;

        // Pikemen are no longer added by the fleet (J2); only the fleet's farmer slots need the vanilla "farmers may board the main boat" switch.
        private static bool FarmersMayEmbark(RogueStats s) => s.BoatExtraFarmers > 0;

        /// <summary>
        /// Peasants and special units (ninja, berserker) have no Embarkee/IEmbarkeeOwner and cannot be given a boat slot
        /// (docs/调研/v3调研_单位.md §1), so their fleet slots become archer slots. Set to true only once such a unit can really board.
        /// </summary>
        internal const bool PeasantSlotsSupported = false;
        internal const bool SpecialSlotsSupported = false;

        private static readonly Dictionary<IntPtr, int> ArcherBase = new();
        private static readonly HashSet<IntPtr> _slotLogged = new();

        private struct SlotCounts
        {
            public int Archer, Worker, Farmer, Pikeman, Knight;
        }

        private static SlotCounts SlotCountsOf(Il2CppSystem.Collections.Generic.Dictionary<Il2CppSystem.Type, Il2CppSystem.Collections.Generic.List<EmbarkeeSlot>> slots)
        {
            var c = new SlotCounts();
            if (slots == null)
                return c;
            foreach (var kv in slots)
            {
                var n = kv.Value != null ? kv.Value.Count : 0;
                switch (kv.Key?.Name)
                {
                    case "Archer": c.Archer = n; break;
                    case "Worker": c.Worker = n; break;
                    case "Farmer": c.Farmer = n; break;
                    case "Pikeman": c.Pikeman = n; break;
                    case "Knight": c.Knight = n; break;
                }
            }
            return c;
        }

        /// <summary>Extra archer slots the fleet gives before the 海上霸主 multiplier: archers, plus the peasant/special fallbacks.</summary>
        private static int ArcherExtra(RogueStats s) =>
            s.BoatExtraArchers
            + (PeasantSlotsSupported ? 0 : s.BoatExtraPeasants)
            + (!SpecialSlotsSupported && MapUnits.HasSpecialUnit ? s.BoatExtraSpecials : 0);

        // Outside challenge islands (OptionalBehaviours.PikemenAndFarmersCanEmbark) farmers and pikemen never board the main boat.
        private static void CanPikemenAndFarmersEmbark_Postfix(ref bool __result)
        {
            _vanillaFarmersEmbark ??= __result;
            if (!__result && RunManager.HasRun && FarmersMayEmbark(RunManager.Stats))
                __result = true;
        }

        // Boat.Awake turns maxFarmers/maxWorkers/... into EmbarkeeSlot lists on its Embarkable (RegisterUnitSlots<T>) and never
        // reads the fields again, so capacity is changed by resizing those lists.
        private static void ApplyCapacity(Boat b, RogueStats s)
        {
            var emb = b._embarkable;
            var slots = emb != null ? emb._slots : null;
            if (slots == null)
                return;
            if (!BoatBase.TryGetValue(b.Pointer, out var baseCaps))
            {
                if (_vanillaFarmersEmbark == null)
                    foreach (var r in GameAccess.FindAll<EmbarkableRegistrar>())
                        if (r != null)
                        {
                            _ = r.CanPikemenAndFarmersEmbarkMainBoat; // the getter postfix records the vanilla value
                            break;
                        }
                var farmersVanilla = _vanillaFarmersEmbark == true;
                baseCaps = new[] { farmersVanilla ? b.maxFarmers : 0, b.maxWorkers, farmersVanilla ? b.maxPikemen : 0, b.maxKnights };
                BoatBase[b.Pointer] = baseCaps;
            }
            // J2: only the fleet bonus is multiplied by 海上霸主; vanilla slots stay as they are.
            int Cap(int baseValue, int extra) => baseValue + Mathf.RoundToInt(extra * s.BoatFleetMult);
            var want = new Dictionary<string, int>
            {
                ["Farmer"] = Cap(baseCaps[0], s.BoatExtraFarmers),
                ["Worker"] = Cap(baseCaps[1], s.BoatExtraWorkers),
                ["Pikeman"] = Cap(baseCaps[2], 0),
                ["Knight"] = Cap(baseCaps[3], s.BoatExtraKnights),
            };
            // Archer slots: vanilla count = the boat's archer positions (recorded once, before we ever resize the list).
            if (!ArcherBase.ContainsKey(b.Pointer))
            {
                var archerPositions = b._archerPositions != null ? b._archerPositions.Length : 0;
                foreach (var kv in slots)
                    if (kv.Key != null && kv.Key.Name == "Archer" && kv.Value != null)
                    {
                        ArcherBase[b.Pointer] = archerPositions > 0 ? archerPositions : kv.Value.Count;
                        break;
                    }
            }
            if (ArcherBase.TryGetValue(b.Pointer, out var archerBase))
                want["Archer"] = Cap(archerBase, ArcherExtra(s));
            var present = new HashSet<string>();
            foreach (var kv in slots)
                if (kv.Key != null)
                    present.Add(kv.Key.Name);
            var addedTypes = new List<Il2CppSystem.Type>();
            foreach (var type in new[] { Il2CppType.Of<Farmer>(), Il2CppType.Of<Pikeman>() })
            {
                if (present.Contains(type.Name) || want[type.Name] <= 0)
                    continue;
                slots[type] = new Il2CppSystem.Collections.Generic.List<EmbarkeeSlot>();
                addedTypes.Add(type);
            }
            var changed = new List<string>();
            var evict = new Il2CppSystem.Collections.Generic.List<EmbarkeeSlot>();
            foreach (var kv in slots)
            {
                var type = kv.Key;
                var list = kv.Value;
                if (type == null || list == null || !want.TryGetValue(type.Name, out var target))
                    continue;
                var before = list.Count;
                while (list.Count < target)
                    list.Add(new EmbarkeeSlot(emb, type, list.Count));
                while (list.Count > target && list.Count > 0)
                {
                    var last = list[list.Count - 1];
                    if (last != null && last.IsOccupied)
                    {
                        // Removed later, once the passenger has stepped off.
                        for (var i = target; i < list.Count; i++)
                            if (list[i] != null && list[i].IsOccupied)
                                evict.Add(list[i]);
                        break;
                    }
                    list.RemoveAt(list.Count - 1);
                }
                if (list.Count != before)
                    changed.Add($"{type.Name} {before}->{list.Count}");
            }
            if (evict.Count > 0)
            {
                RogueLog.Info($"Boat capacity reduced: disembarking {evict.Count} passengers from removed slots");
                emb.DisembarkUnitsInSlots(evict);
            }
            if (b.HasSummonedPassengers)
                GrantBoarding(emb, slots);
            var counts = SlotCountsOf(slots);
            if (changed.Count == 0 && _slotLogged.Contains(b.Pointer))
                return;
            _slotLogged.Add(b.Pointer);
            RogueLog.Info($"[voyage] slots main archer={counts.Archer} worker={counts.Worker} farmer={counts.Farmer} pikeman={counts.Pikeman} knight={counts.Knight}");
            if (changed.Count == 0)
                return;
            RogueLog.Info($"Boat slots {string.Join(", ", changed)} (base farmers/workers/pikemen/knights/archers {string.Join("/", baseCaps)}/{(ArcherBase.TryGetValue(b.Pointer, out var ab) ? ab : -1)}, " +
                          $"fleet extra farmers/workers/knights/archers {s.BoatExtraFarmers}/{s.BoatExtraWorkers}/{s.BoatExtraKnights}/{ArcherExtra(s)} " +
                          $"(archers {s.BoatExtraArchers} + peasants {s.BoatExtraPeasants} + specials {s.BoatExtraSpecials} [folded into archers]), fleet mult {s.BoatFleetMult:F1})");
            ReseatPassengers(emb, slots);
            foreach (var r in GameAccess.FindAll<EmbarkableRegistrar>())
            {
                if (r == null)
                    continue;
                // The registrar indexes embarkables per unit type (RegisterEmbarkable<T>); new slot types need an entry too.
                var index = r._embarkables;
                foreach (var type in addedTypes)
                {
                    if (index == null)
                        break;
                    if (!index.ContainsKey(type))
                        index[type] = new Il2CppSystem.Collections.Generic.HashSet<Embarkable>();
                    index[type].Add(emb);
                }
                if (b.HasSummonedPassengers)
                    r.DistributeEmbarkees();
            }
        }

        // A loaded save restores passengers (IsEmbarked + SlotID) during Boat.Awake, before the run is loaded and the extra
        // slots exist; those passengers stay on deck without a slot and would be left behind, so seat them once the slots exist.
        private static void ReseatPassengers(Embarkable emb, Il2CppSystem.Collections.Generic.Dictionary<Il2CppSystem.Type, Il2CppSystem.Collections.Generic.List<EmbarkeeSlot>> slots)
        {
            int seated = 0;
            foreach (var e in GameAccess.FindAll<Embarkee>())
            {
                if (e == null || !e.IsEmbarked || e._embarkable == null || e._embarkable.Pointer != emb.Pointer)
                    continue;
                foreach (var kv in slots)
                {
                    if (e.GetComponent(kv.Key) == null)
                        continue;
                    var list = kv.Value;
                    int id = e.SlotID;
                    if (id >= 0 && id < list.Count && !list[id].IsOccupied)
                    {
                        list[id].OccupyBy(e);
                        seated++;
                    }
                    break;
                }
            }
            if (seated > 0)
                RogueLog.Info($"Boat: seated {seated} restored passengers in their slots");
        }

        // The bell only opens boarding for the types the boat had at that moment; added farmer/pikeman slots need it too.
        private static void GrantBoarding(Embarkable emb, Il2CppSystem.Collections.Generic.Dictionary<Il2CppSystem.Type, Il2CppSystem.Collections.Generic.List<EmbarkeeSlot>> slots)
        {
            var perms = emb._boardingPermissions;
            foreach (var type in new[] { Il2CppType.Of<Farmer>(), Il2CppType.Of<Pikeman>() })
            {
                if (!slots.ContainsKey(type) || slots[type].Count == 0)
                    continue;
                if (perms != null && perms.ContainsKey(type) && perms[type])
                    continue;
                emb.ToggleBoardingPermission(type, true, true);
                RogueLog.Info($"Boat boarding opened for {type.Name}");
            }
        }

        // ───────────── Passengers ─────────────

        private static void SpawnCarry_Postfix(CampaignSaveData.CarryForward __1)
        {
            try
            {
                var archers = __1.numArchers != null ? __1.numArchers.Count : 0;
                var workers = __1.numWorkers != null ? __1.numWorkers.Count : 0;
                var knights = __1.knightCoinCounts != null ? __1.knightCoinCounts.Count : 0;
                var squires = __1.squireCoinCounts != null ? __1.squireCoinCounts.Count : 0;
                RogueLog.Info($"[voyage] carry-forward spawned Archer={archers} Worker={workers} Farmer={__1.numFarmers} Pikeman={__1.numPikeman} Knight={knights} Squire={squires}");
            }
            catch (Exception ex) { RogueLog.Debug("SpawnCarry_Postfix: " + ex.Message); }
        }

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
                RogueLog.Info("[voyage] sail purse coins1P=" + GameAccess.Coins(GameAccess.PlayerAt(0)) + " coins2P=" + GameAccess.Coins(GameAccess.PlayerAt(1)));
                DumpEmbarkables();
            }
            catch (Exception ex) { RogueLog.Warn("SailAway_Prefix: " + ex.Message); }
        }

        private static Dictionary<string, int> CountPassengers()
        {
            var counts = new Dictionary<string, int>();
            // Units seated in a boat slot are what actually sails; Embarkee.IsEmbarked alone can stay set on units without a seat.
            foreach (var emb in GameAccess.FindAll<Embarkable>())
            {
                if (emb == null || emb._slots == null || emb.GetComponent<Boat>() == null)
                    continue;
                foreach (var kv in emb._slots)
                {
                    var list = kv.Value;
                    for (var i = 0; list != null && i < list.Count; i++)
                        if (list[i] != null && list[i].IsOccupied)
                        {
                            var name = kv.Key?.Name ?? "Other";
                            counts[name] = counts.TryGetValue(name, out var n) ? n + 1 : 1;
                        }
                }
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

        public const int SeaRouteMax = 2;

        public static void OnLanding(RunState run, RogueStats s, bool newLand)
        {
            if (newLand && s.LandingBattle)
            {
                run.LandingBattleTonight = true;
                RunManager.Push("登陆战：今晚全体友军 30% 概率双倍伤害、30% 概率挡下伤害", RunManager.SchoolColor(School.Voyage), 8f);
                RogueLog.Info("[landing] 登陆战 active until the next dawn");
            }
            if (newLand && s.SeaRoute && run.SeaRouteBonus < SeaRouteMax)
            {
                run.SeaRouteBonus++;
                RunManager.Push($"远洋商路：定期抽卡选项 +{run.SeaRouteBonus}", RunManager.SchoolColor(School.Voyage), 8f);
                RogueLog.Info($"[landing] 远洋商路 periodic draft choices +{run.SeaRouteBonus}");
            }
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
                GameAccess.SumWallets(out var c0, out var c1, out _, out _);
                var coop = DifficultyManager.CoopNow;
                var rate = coop ? s.LandingTradePct * 0.5f : s.LandingTradePct;
                var baseCoins = coop ? c0 + c1 : GameAccess.Coins(player);
                var coins = Mathf.FloorToInt(baseCoins * rate);
                if (coins > 0)
                {
                    if (coop)
                    {
                        var second = coins / 2;
                        var first = coins - second;
                        GameAccess.GiveCoins(GameAccess.PlayerAt(0) ?? player, first);
                        GameAccess.GiveCoins(GameAccess.PlayerAt(1), second);
                        RogueLog.Info($"[voyage] seatrade coop base={c0}+{c1} -> {coins} ({first}/{second})");
                        RunManager.Push($"海外贸易：+{coins} 金币（{first}/{second}）", RunManager.SchoolColor(School.Voyage));
                    }
                    else
                    {
                        GameAccess.GiveCoins(player, coins);
                        RogueLog.Info($"[voyage] seatrade base={baseCoins} -> {coins}");
                        RunManager.Push($"海外贸易：+{coins} 金币", RunManager.SchoolColor(School.Voyage));
                    }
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
            // Additive per head: total bonus = headcount x per-head value, added to the card percentages (K6 chances).
            s.ArrowDamageMult += ArcherMult(s, V(run, "Archer")) - 1f;
            s.KnightTakenMult -= 1f - KnightTakenFactor(s, V(run, "Knight"));
            s.SiegeDamageMult += PikemanMult(s, V(run, "Pikeman")) - 1f;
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

        /// <summary>Resolved totals for the landing toast, e.g. "弓手 12 名 → 弓箭双倍伤害概率 +60%".</summary>
        private static List<string> DescribeVeteranBonuses(RunState run, RogueStats s)
        {
            var parts = new List<string>();
            var a = V(run, "Archer");
            if (a > 0 && s.VeteranArcherPct > 0f)
                parts.Add($"弓手 {a} 名 → 弓箭双倍伤害概率 +{Mathf.RoundToInt((ArcherMult(s, a) - 1f) * 100f)}%");
            var k = V(run, "Knight");
            if (k > 0 && s.VeteranKnightPct > 0f)
                parts.Add($"骑士 {k} 名 → 挡下伤害概率 +{Mathf.RoundToInt((1f - KnightTakenFactor(s, k)) * 100f)}%");
            var w = V(run, "Worker");
            if (w > 0 && s.VeteranWorkerPct > 0f)
                parts.Add($"工人 {w} 名 → 工时 -{Mathf.RoundToInt((1f - WorkerFactor(s, w)) * 100f)}%");
            var p = V(run, "Pikeman");
            if (p > 0 && s.VeteranPikemanPct > 0f)
                parts.Add($"长枪兵 {p} 名 → 攻城双倍伤害概率 +{Mathf.RoundToInt((PikemanMult(s, p) - 1f) * 100f)}%");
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

        private static int _seenPlayers;
        private static readonly HashSet<int> _purseWaitLogged = new();

        private static string PlayerKey(string campaign, int player) => campaign + ":" + player;

        private static bool Marked(HashSet<string> set, string campaign, int player) =>
            set != null && (set.Contains(PlayerKey(campaign, player)) || set.Contains(campaign));

        private static void ApplyPurse(RogueStats s)
        {
            var key = RunManager.Run?.CampaignKey;
            var meta = RunManager.Meta;
            if (key == null || meta == null)
                return;
            meta.HermesForcedCampaigns ??= new HashSet<string>();
            meta.HermesBoughtCampaigns ??= new HashSet<string>();
            var handler = GameAccess.FindAll<CurrencyBagHandler>().FirstOrDefault(h => h != null);
            if (handler == null)
                return;
            var players = GameAccess.ActivePlayers().ToList();
            var joined = _seenPlayers > 0 && players.Count > _seenPlayers;
            _seenPlayers = players.Count;
            var shopBlocks = s.HermesPurse && GameAccess.FindAll<CurrencyBagPayable>(includeInactive: true).Any(p => p != null);
            foreach (var player in players)
            {
                var index = GameAccess.PlayerIndex(player);
                if (index < 0)
                    continue;
                var wallet = player.wallet;
                if (wallet == null)
                    continue;
                var forced = Marked(meta.HermesForcedCampaigns, key, index);
                var bought = Marked(meta.HermesBoughtCampaigns, key, index);
                var stray = !s.HermesPurse && !forced && !bought && key.StartsWith("ch0_", StringComparison.Ordinal);
                if (!s.HermesPurse && !forced && !bought && !stray)
                    continue;
                var current = BagName(wallet);
                if (stray && current != "Hermes")
                    continue;
                if (shopBlocks && !forced && !bought)
                {
                    if (_purseWaitLogged.Add(index))
                        RogueLog.Info($"[purse] player={index} waiting: currency bag shop still present");
                    continue;
                }
                var want = s.HermesPurse || bought ? CurrencyBagType.Hermes : CurrencyBagType.Bag;
                var wantName = want == CurrencyBagType.Hermes ? "Hermes" : "Bag";
                if (s.HermesPurse && !forced && !bought)
                {
                    meta.HermesForcedCampaigns.Add(PlayerKey(key, index));
                    RunStore.SaveMeta(meta);
                    forced = true;
                }
                else if (!s.HermesPurse && !bought && forced)
                {
                    meta.HermesForcedCampaigns.Remove(PlayerKey(key, index));
                    meta.HermesForcedCampaigns.Remove(key);
                    RunStore.SaveMeta(meta);
                }
                if (current == wantName)
                    continue;
                var target = handler.GetCurrencyBagByType(want, index);
                if (target == null)
                {
                    RogueLog.Warn($"[purse] player={index} bag {current}->{wantName} failed reason=no bag asset");
                    continue;
                }
                handler.ChangeCurrencyBag(want, index);
                if (want == CurrencyBagType.Bag && index == 0)
                {
                    try
                    {
                        if (CampaignSaveData.current != null && CampaignSaveData.current.unlockedCurrencyBagType != CurrencyBagType.Bag)
                            CampaignSaveData.current.unlockedCurrencyBagType = CurrencyBagType.Bag;
                    }
                    catch (Exception ex) { RogueLog.Debug("reset unlockedCurrencyBagType: " + ex.Message); }
                }
                var reason = joined && index == 1 && s.HermesPurse ? "p2 joined"
                    : bought && !s.HermesPurse ? "vanilla shop"
                    : s.HermesPurse ? $"purse level {s.PurseLevel}"
                    : "purse level 0";
                RogueLog.Info($"[purse] player={index} bag {current}->{wantName} reason={reason}");
                if (s.HermesPurse && index == 0)
                    RunManager.Push("赫尔墨斯钱袋：钱袋扩容了", RunManager.SchoolColor(School.Treasury));
            }
        }

        private static string BagName(Wallet wallet)
        {
            try
            {
                var n = wallet != null && wallet._currencyBag != null ? wallet._currencyBag.name : "";
                return n.IndexOf("Hermes", StringComparison.OrdinalIgnoreCase) >= 0 ? "Hermes" : "Bag";
            }
            catch { return "Bag"; }
        }

        private static void BagPay_Postfix(CurrencyBagPayable __instance)
        {
            try
            {
                var key = GameAccess.CampaignKey;
                var meta = RunManager.Meta;
                if (__instance == null || key == null || meta == null || __instance.UnlocksCurrencyBagType != CurrencyBagType.Hermes)
                    return;
                meta.HermesBoughtCampaigns ??= new HashSet<string>();
                var index = 0;
                try
                {
                    var nearest = GameAccess.Kingdom?.GetNearestPlayer(__instance.transform.position.x);
                    var found = GameAccess.PlayerIndex(nearest);
                    if (found >= 0)
                        index = found;
                }
                catch { }
                if (meta.HermesBoughtCampaigns.Add(key + ":" + index))
                    RunStore.SaveMeta(meta);
                RogueLog.Info($"[purse] player={index} bag bought in the vanilla shop ({key})");
            }
            catch (Exception ex) { RogueLog.Debug("BagPay_Postfix: " + ex.Message); }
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
            SynergyEffects.OnLanding(run, RunManager.Stats, true);
            RunManager.RebuildStats();
            RunManager.MarkDirty();
        }

        /// <summary>F3: launch the boat of every wharf that has not launched yet (skips collecting parts and building).</summary>
        public static void DebugLaunchBoat()
        {
            var n = 0;
            foreach (var w in GameAccess.FindAll<Wharf>(includeInactive: true))
            {
                if (w == null || w._boatLaunched)
                    continue;
                try
                {
                    w.LaunchBoat();
                    n++;
                    RogueLog.Info($"Debug: launched boat at wharf x={w.transform.position.x:F0}");
                }
                catch (Exception ex) { RogueLog.Warn("LaunchBoat: " + ex.Message); }
            }
            RunManager.Push(n > 0 ? $"调试：码头直接造好了船（{n}）" : "调试：没有可下水的码头", Color.cyan);
        }

        /// <summary>Ctrl+Shift+F3: spawn 8 farmers, workers, pikemen, knights and archers at the monarch (boat capacity tests).</summary>
        public static void DebugSpawnCrew()
        {
            foreach (var tag in new[] { "Farmer", "Worker", "Pikeman", "Knight", "Archer" })
                UnitSpawner.SpawnNearPlayer(tag, 8);
            RogueLog.Info("Debug: spawned 8 x Farmer/Worker/Pikeman/Knight/Archer");
            RunManager.Push("调试：生成农民/工人/长枪兵/骑士/弓手各 8 名", Color.cyan);
        }

        /// <summary>F2: sail the boat away now (Boat.SailAway, as if the monarch paid on deck).</summary>
        public static void DebugSail()
        {
            var player = GameAccess.MainPlayer();
            foreach (var b in GameAccess.FindAll<Boat>())
            {
                if (b == null)
                    continue;
                try { b.SailAway(player); RogueLog.Info($"Debug: SailAway at x={b.transform.position.x:F0} state={b.state}"); }
                catch (Exception ex) { RogueLog.Warn("SailAway: " + ex.Message); }
            }
        }

        /// <summary>Ctrl+F3: ring the boat bell (summon passengers) on every boat.</summary>
        public static void DebugSummon()
        {
            foreach (var b in GameAccess.FindAll<Boat>())
            {
                if (b == null)
                    continue;
                try { b.OnBoatSummonBellRang(); RogueLog.Info($"Debug: rang boat bell at x={b.transform.position.x:F0}"); }
                catch (Exception ex) { RogueLog.Warn("OnBoatSummonBellRang: " + ex.Message); }
            }
        }

        /// <summary>Slot capacity and occupancy per unit type for every Embarkable (boats, Trojan horse, ...).</summary>
        public static void DumpEmbarkables()
        {
            foreach (var r in GameAccess.FindAll<EmbarkableRegistrar>())
            {
                if (r == null)
                    continue;
                var idx = new List<string>();
                try
                {
                    if (r._embarkables != null)
                        foreach (var kv in r._embarkables)
                            idx.Add($"{kv.Key?.Name}={kv.Value?.Count}");
                    if (r._embarkees != null)
                        foreach (var kv in r._embarkees)
                            idx.Add($"embarkees.{kv.Key?.Name}={kv.Value?.Count}");
                }
                catch (Exception ex) { idx.Add("err " + ex.Message); }
                RogueLog.Info($"[embark] registrar farmersPikemenMainBoat={r.CanPikemenAndFarmersEmbarkMainBoat} (vanilla {_vanillaFarmersEmbark}) {string.Join(" ", idx)}");
            }
            foreach (var e in GameAccess.FindAll<Embarkable>(includeInactive: true))
            {
                if (e == null)
                    continue;
                var parts = new List<string>();
                try
                {
                    if (e._slots != null)
                        foreach (var kv in e._slots)
                        {
                            var list = kv.Value;
                            var occ = 0;
                            for (var i = 0; list != null && i < list.Count; i++)
                                if (list[i] != null && list[i].IsOccupied)
                                    occ++;
                            parts.Add($"{kv.Key?.Name}={occ}/{list?.Count}");
                        }
                }
                catch (Exception ex) { parts.Add("slots err " + ex.Message); }
                var counts = new List<string>();
                try
                {
                    if (e._unitCounts != null)
                        foreach (var kv in e._unitCounts)
                            counts.Add($"{kv.Key?.Name}={kv.Value}");
                }
                catch { }
                var perms = new List<string>();
                try
                {
                    if (e._boardingPermissions != null)
                        foreach (var kv in e._boardingPermissions)
                            perms.Add($"{kv.Key?.Name}={(kv.Value ? 1 : 0)}");
                }
                catch { }
                var boat = e.GetComponent<Boat>();
                var boatInfo = boat != null ? $" boat(max f/w/p/k={boat.maxFarmers}/{boat.maxWorkers}/{boat.maxPikemen}/{boat.maxKnights} archerPos={boat._archerPositions?.Length} summoned={boat.HasSummonedPassengers} state={boat.state})" : "";
                RogueLog.Info($"[embark] {e.name}@{e.transform.position.x:F0} active={e.gameObject.activeInHierarchy} group={e._sailAwayGroup}{boatInfo} slots[{string.Join(" ", parts)}] counts[{string.Join(" ", counts)}] perms[{string.Join(" ", perms)}] embarked[{Describe(CountPassengers())}]");
            }
        }

        public static void Dump()
        {
            try { DumpEmbarkables(); }
            catch (Exception ex) { RogueLog.Warn("DumpEmbarkables: " + ex.Message); }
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
