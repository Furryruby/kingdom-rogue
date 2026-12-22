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

        private static readonly Dictionary<IntPtr, int[]> BoatBase = new();
        private static readonly Dictionary<IntPtr, int> WharfBase = new();
        private static int _savedFreeParts = -1;

        public static void Patch(Harmony harmony)
        {
            var awake = AccessTools.Method(typeof(Boat), nameof(Boat.Awake));
            if (awake != null)
                harmony.Patch(awake, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(BoatAwake_Postfix)));
            var onEnable = AccessTools.Method(typeof(Boat), nameof(Boat.OnEnable));
            if (onEnable != null)
                harmony.Patch(onEnable, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(BoatAwake_Postfix)));
            var carry = AccessTools.Method(typeof(CampaignSaveData), "SpawnCarryForwardUnits");
            if (carry != null)
                harmony.Patch(carry, postfix: new HarmonyMethod(typeof(VoyageEffects), nameof(CarryForward_Postfix)));
            else
                RogueLog.Warn("[voyage] CampaignSaveData.SpawnCarryForwardUnits not found");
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

        private static float _nextPurse;

        public static void Tick()
        {
            if (!RunManager.HasRun)
                return;
            if (GameAccess.IsPlaying && RunManager.Run.CampaignKey == GameAccess.CampaignKey && Time.time >= _nextPurse)
            {
                _nextPurse = Time.time + 0.5f;
                try { ApplyPurse(RunManager.Stats); }
                catch (Exception ex) { RogueLog.Debug("ApplyPurse: " + ex.Message); }
            }
        }

        /// <summary>Boat and wharf numbers, from the same moments as the other stat refresh. Not on a timer.</summary>
        public static void ApplyScene(RogueStats s)
        {
            if (s == null || !GameAccess.IsPlaying)
                return;
            foreach (var b in GameAccess.FindAll<Boat>())
                if (b != null)
                    ApplyCapacity(b, s);
            foreach (var w in GameAccess.FindAll<Wharf>())
                if (w != null)
                    ApplyWharfWork(w, s);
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
            if (s.SquadArchersUncapped && want.ContainsKey("Archer"))
                want["Archer"] += SquadArchers();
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
            LogMainSlots(slots);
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

        /// <summary>跟着骑士的弓手。只在改船位时数一次，好让小队弓手不受坑位上限限制。</summary>
        private static int SquadArchers()
        {
            var n = 0;
            var archers = GameAccess.FindAll<Archer>();
            if (archers == null)
                return 0;
            foreach (var archer in archers)
            {
                if (archer == null)
                    continue;
                try
                {
                    if (archer.HasKnight())
                        n++;
                }
                catch { }
            }
            return n;
        }

        private static string _lastSlots;

        private static void LogMainSlots(Il2CppSystem.Collections.Generic.Dictionary<Il2CppSystem.Type, Il2CppSystem.Collections.Generic.List<EmbarkeeSlot>> slots)
        {
            if (slots == null)
                return;
            int Count(string name)
            {
                foreach (var kv in slots)
                    if (kv.Key != null && kv.Key.Name == name && kv.Value != null)
                        return kv.Value.Count;
                return 0;
            }
            var line = $"[voyage] slots main archer={Count("Archer")} worker={Count("Worker")} farmer={Count("Farmer")} pikeman={Count("Pikeman")} knight={Count("Knight")}";
            if (line == _lastSlots)
                return;
            _lastSlots = line;
            RogueLog.Info(line);
        }

        private static void CarryForward_Postfix([HarmonyArgument(1)] CampaignSaveData.CarryForward data)
        {
            static int Sum(Il2CppSystem.Collections.Generic.List<int> list)
            {
                if (list == null)
                    return 0;
                var n = 0;
                for (var i = 0; i < list.Count; i++)
                    n += list[i];
                return n;
            }
            var knights = data.knightCoinCounts != null ? data.knightCoinCounts.Count : 0;
            var squires = data.squireCoinCounts != null ? data.squireCoinCounts.Count : 0;
            RogueLog.Info($"[voyage] carry-forward spawned Archer={Sum(data.numArchers)} Worker={Sum(data.numWorkers)} Farmer={data.numFarmers} Pikeman={data.numPikeman} Knight={knights} Squire={squires}");
            VeteranLook.Poke();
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

        private static void SailAway_Prefix(Boat __instance)
        {
            try
            {
                if (!RunManager.HasRun)
                    return;
                var counts = CountPassengers();
                var run = RunManager.Run;
                run.LastVoyage = counts;
                BoardingPriority.MarkEmbarkedKnights();
                VeteranLook.RememberPassengers();
                RunManager.MarkDirty();
                RogueLog.Info("Sail away with " + Describe(counts));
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

        public const int SeaRouteMax = 1;
        private static int _landingBattleFrame = -1;
        public static bool LandingBattleSameFrame => _landingBattleFrame == Time.frameCount;

        public static bool RushOn =>
            Window(RunManager.Run, RunManager.Stats?.ShoreRush == true, RunManager.Run?.ShoreMoveLeft ?? 0);

        public static float HuntGoldMult =>
            Window(RunManager.Run, RunManager.Stats?.ShoreHunt == true, RunManager.Run?.ShoreHuntLeft ?? 0) ? 1.5f : 1f;

        private static bool Window(RunState run, bool card, int left) =>
            card && run != null && left > 0 && run.ShoreLand == GameAccess.CurrentLand;

        private static void StartShore(RunState run, RogueStats s)
        {
            var land = GameAccess.CurrentLand;
            run.ShoreLand = land;
            run.ShoreMoveLeft = s.ShoreRush ? 1 : 0;
            run.ShoreHuntLeft = s.ShoreHunt ? 3 : 0;
            run.ShorePayLeft = s.ShorePay ? 3 : 0;
            _landingBattleFrame = Time.frameCount;
            if (s.ShoreRush)
                RunManager.Push("顺风：今天部队、工人、农民、隐者移速 +100%，君主 +30%。怪物不加速", RunManager.SchoolColor(School.Voyage), 8f);
            if (s.ShoreHunt)
                RunManager.Push("猎物丰登：前 3 天猎杀野生动物的金币 +50%", RunManager.SchoolColor(School.Voyage), 8f);
            if (s.ShorePay)
                RunManager.Push("登陆饷：从明天起，连续 3 个黎明各 +15 金币", RunManager.SchoolColor(School.Voyage), 8f);
            if (s.ShoreRush || s.ShoreHunt || s.ShorePay)
                RogueLog.Info($"[landing] shore land={land} move={run.ShoreMoveLeft} hunt={run.ShoreHuntLeft} pay={run.ShorePayLeft}");
        }

        /// <summary>Advance the landing-day windows. The dawn of the arrival frame does not count.</summary>
        public static void TickShore()
        {
            var run = RunManager.Run;
            if (run == null || run.ShoreLand < 0)
                return;
            if (LandingBattleSameFrame)
            {
                RogueLog.Info("[landing] shore dawn skipped, still the arrival day");
                return;
            }
            if (GameAccess.CurrentLand != run.ShoreLand)
            {
                run.ShoreMoveLeft = run.ShoreHuntLeft = run.ShorePayLeft = 0;
                run.ShoreLand = -1;
                return;
            }
            if (run.ShoreMoveLeft > 0)
                run.ShoreMoveLeft--;
            if (run.ShoreHuntLeft > 0)
                run.ShoreHuntLeft--;
            if (run.ShorePayLeft > 0 && RunManager.Stats?.ShorePay == true)
            {
                GameAccess.GiveCoins(GameAccess.MainPlayer(), 15);
                run.ShorePayLeft--;
                RunManager.Push("登陆饷：+15 金币", RunManager.SchoolColor(School.Voyage));
                RogueLog.Info($"[landing] 登陆饷 +15, left {run.ShorePayLeft}");
            }
            RogueLog.Info($"[landing] shore move={run.ShoreMoveLeft} hunt={run.ShoreHuntLeft} pay={run.ShorePayLeft}");
            if (run.ShoreMoveLeft <= 0 && run.ShoreHuntLeft <= 0 && run.ShorePayLeft <= 0)
                run.ShoreLand = -1;
        }

        /// <summary>岛志：每座岛只记一次。回到一座还没记过的岛也加。加成在随后的 RebuildStats 里写上。</summary>
        private static void NoteIslandLog(RunState run, RogueStats s)
        {
            if (run == null || s == null || !s.IslandLog)
                return;
            run.IslandLogLands ??= new HashSet<int>();
            var land = GameAccess.CurrentLand;
            if (!run.IslandLogLands.Add(land))
            {
                RogueLog.Info($"[islandlog] land {land} already recorded, count {run.IslandLogLands.Count}");
                return;
            }
            var n = run.IslandLogLands.Count;
            RogueLog.Info($"[islandlog] land {land} recorded, count {n}");
            if (n > 6)
                return;
            RunManager.Push($"岛志：这座岛记下了。攻速与双倍伤害概率 +5%（已记 {n} 座，最多 6 座）", RunManager.SchoolColor(School.Voyage), 8f);
        }

        public static void OnLanding(RunState run, RogueStats s, bool newLand)
        {
            ClearSpare(run);
            NoteIslandLog(run, s);
            if (!newLand && s.LandingBattle)
            {
                run.LandingBattleLand = GameAccess.CurrentLand;
                run.LandingBattleLeft = 3;
                _landingBattleFrame = Time.frameCount;
                RunManager.Push("登陆战：回到旧岛，前 3 天全体友军 30% 概率双倍伤害、30% 概率挡下伤害", RunManager.SchoolColor(School.Voyage), 8f);
                RogueLog.Info($"[landing] 登陆战 land={run.LandingBattleLand} days=3");
            }
            else
            {
                run.LandingBattleLand = -1;
                run.LandingBattleLeft = 0;
            }
            StartShore(run, s);
            VeteranLook.OnLanded(newLand);
            // 远洋商路的 +1 选项在选卡时就固定生效，登岛不再另加。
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
                var traders = GameAccess.ActivePlayers().Where(p => p != null).ToList();
                var c0 = traders.Count > 0 ? GameAccess.Coins(traders[0]) : 0;
                var c1 = traders.Count > 1 ? GameAccess.Coins(traders[1]) : 0;
                var coop = traders.Count >= 2;
                var coins = coop
                    ? Mathf.FloorToInt((c0 + c1) * s.LandingTradePct * 0.5f)
                    : Mathf.FloorToInt(c0 * s.LandingTradePct);
                if (coins > 0)
                {
                    var split = CoopPayout.Give(coins);
                    if (coop)
                        RogueLog.Info($"[voyage] seatrade coop base={c0}+{c1} -> {coins} ({split.a}/{split.b})");
                    else
                        RogueLog.Info($"[voyage] seatrade base={c0} -> {coins}");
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
            // 海上霸主只加倍舰队船位，登岛不再多给抽卡。
            run.LastVoyage = new Dictionary<string, int>();
        }

        public static void ApplyVeterans(RunState run, RogueStats s)
        {
            // Additive per head: total bonus = headcount x per-head value, added to the card percentages (K6 chances).
            s.ArrowDamageMult += ArcherMult(s, V(run, "Archer")) - 1f;
            s.KnightTakenMult -= 1f - KnightTakenFactor(s, V(run, "Knight"));
            s.PikeDamageMult += PikemanMult(s, V(run, "Pikeman")) - 1f;
            if (s.IslandLog)
                s.IslandLogBonus = 0.05f * Math.Min(6, run.IslandLogLands != null ? run.IslandLogLands.Count : 0);
            if (s.VeteranWorkerPct > 0f)
                s.WorkerWorkTimeMult *= WorkerFactor(s, V(run, "Worker"));
            if (s.VeteranFarmers)
                s.FarmYieldBonus += FarmerCoins(V(run, "Farmer"));
        }

        private static int V(RunState run, string kind) => Math.Min(VeteranCap, Count(run.Veterans, kind));
        private static float ArcherMult(RogueStats s, int n) => 1f + Mathf.Min(0.3f, s.VeteranArcherPct * n);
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

        private static readonly bool[] _purseSeen = new bool[2];
        private static CurrencyBagHandler _purseHandler;

        private static void ApplyPurse(RogueStats s)
        {
            var key = RunManager.Run?.CampaignKey;
            var meta = RunManager.Meta;
            var kingdom = GameAccess.Kingdom;
            if (key == null || meta == null || kingdom == null)
                return;
            if (_purseHandler == null)
                _purseHandler = GameAccess.FindAll<CurrencyBagHandler>().FirstOrDefault(h => h != null);
            var handler = _purseHandler;
            if (handler == null)
                return;
            var anyHermes = false;
            for (var i = 0; i < 2; i++)
            {
                Player player = null;
                try { player = kingdom.GetPlayer(i); } catch { }
                var active = player != null && player.isActiveAndEnabled;
                var joined = active && !_purseSeen[i];
                _purseSeen[i] = active;
                if (!active || player.wallet == null)
                    continue;
                var bought = meta.HermesBoughtFor(key, i);
                var forced = meta.HermesForcedFor(key, i);
                var wantHermes = s.HermesPurse || bought;
                if (wantHermes)
                    anyHermes = true;
                var have = BagName(player.wallet);
                if (wantHermes && have != "Hermes")
                {
                    if (s.HermesPurse && !forced && !bought)
                        meta.MarkHermesForced(key, i);
                    handler.ChangeCurrencyBag(CurrencyBagType.Hermes, i);
                    var reason = i == 1 && joined ? "p2 joined" : "purse level 1";
                    RogueLog.Info($"[purse] player={i} bag {have}->Hermes reason={reason}");
                    if (i == 0)
                        RunManager.Push("赫尔墨斯钱袋：钱袋扩容了", RunManager.SchoolColor(School.Treasury));
                    RunStore.SaveMeta(meta);
                }
                else if (!wantHermes && have == "Hermes" && !bought && key.StartsWith("ch0_", StringComparison.Ordinal))
                {
                    handler.ChangeCurrencyBag(CurrencyBagType.Bag, i);
                    meta.ClearHermesForced(key, i);
                    RogueLog.Info($"[purse] player={i} bag Hermes->Bag reason=no purse card");
                    RunStore.SaveMeta(meta);
                }
                else if (i == 1 && joined && have == "Hermes" && wantHermes)
                    RogueLog.Info($"[purse] player=1 bag Hermes reason=p2 joined");
            }
            if (!anyHermes)
            {
                try
                {
                    if (CampaignSaveData.current != null && CampaignSaveData.current.unlockedCurrencyBagType == CurrencyBagType.Hermes)
                        CampaignSaveData.current.unlockedCurrencyBagType = CurrencyBagType.Bag;
                }
                catch (Exception ex) { RogueLog.Debug("reset unlockedCurrencyBagType: " + ex.Message); }
            }
        }

        private static string BagName(Wallet wallet)
        {
            try
            {
                var n = wallet != null && wallet._currencyBag != null ? wallet._currencyBag.name : "";
                if (n.IndexOf("Hermes", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "Hermes";
            }
            catch { }
            return "Bag";
        }

        private static void BagPay_Postfix(CurrencyBagPayable __instance, Player player)
        {
            try
            {
                var key = GameAccess.CampaignKey;
                var meta = RunManager.Meta;
                if (__instance == null || key == null || meta == null || __instance.UnlocksCurrencyBagType != CurrencyBagType.Hermes)
                    return;
                var idx = Math.Max(0, GameAccess.PlayerIndex(player));
                if (!meta.HermesBoughtFor(key, idx))
                {
                    meta.MarkHermesBought(key, idx);
                    RunStore.SaveMeta(meta);
                }
                RogueLog.Info($"[purse] player={idx} bought Hermes (kept) ({key})");
            }
            catch (Exception ex) { RogueLog.Debug("BagPay_Postfix: " + ex.Message); }
        }

        // ───────────── Debug ─────────────

        /// <summary>登岛把备用钱袋清成 0。已经存进快照的也一起清，避免读档又加回来。</summary>
        private static void ClearSpare(RunState run)
        {
            if (run == null)
                return;
            var before = run.SpareCoins;
            run.SpareCoins = 0;
            run.SpareFrom0 = 0;
            run.SpareFrom1 = 0;
            run.SpareCoinsAtSave = 0;
            RogueLog.Info($"[purse] landing cleared spare {before} -> 0");
        }

        /// <summary>只跑清备用这一步，测完把原来的枚数放回去。</summary>
        public static void DebugClearSpare()
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            var coins = run.SpareCoins;
            var from0 = run.SpareFrom0;
            var from1 = run.SpareFrom1;
            var saved = run.SpareCoinsAtSave;
            ClearSpare(run);
            run.SpareCoins = coins;
            run.SpareFrom0 = from0;
            run.SpareFrom1 = from1;
            run.SpareCoinsAtSave = saved;
            RogueLog.Info($"[purse] landing spare restored {run.SpareCoins} snapshot={run.SpareCoinsAtSave}");
        }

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
            VeteranLook.RememberLiveUnits();
            OnLanding(run, RunManager.Stats, true);
            SynergyEffects.OnLanding(run, RunManager.Stats, true);
            RunManager.RebuildStats();
            RunManager.MarkDirty();
        }

        /// <summary>F3: launch every unlaunched wharf. With no wharf, spawn one boat from a lighthouse or sail point, or reapply capacity to a boat already on the island.</summary>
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
            if (n > 0)
            {
                RunManager.Push($"调试：码头直接造好了船（{n}）", Color.cyan);
                return;
            }
            var boats = GameAccess.FindAll<Boat>(includeInactive: true);
            var haveBoat = false;
            if (boats != null)
            {
                foreach (var b in boats)
                    if (b != null)
                        haveBoat = true;
            }
            if (haveBoat)
            {
                ApplyScene(RunManager.Stats);
                RogueLog.Info("Debug: boat already on the island, capacity reapplied");
                RunManager.Push("调试：岛上已有船，已重写船位", Color.cyan);
                return;
            }
            if (TrySpawnDebugBoat())
                RunManager.Push("调试：灯塔造了一艘船", Color.cyan);
            else
                RunManager.Push("调试：没有可下水的码头", Color.cyan);
        }

        /// <summary>Pressed only. Uses the lighthouse or sail point's own SpawnBoat, then the boat's awake hook writes the slot log.</summary>
        private static bool TrySpawnDebugBoat()
        {
            foreach (var light in GameAccess.FindAll<Lighthouse>(includeInactive: true))
            {
                if (light == null)
                    continue;
                try
                {
                    var boat = light.SpawnBoat();
                    RogueLog.Info($"Debug: lighthouse SpawnBoat={(boat != null ? boat.name : "null")} x={(boat != null ? boat.transform.position.x : light.transform.position.x):F0}");
                    if (boat != null)
                        return true;
                }
                catch (Exception ex) { RogueLog.Warn("lighthouse SpawnBoat: " + ex.Message); }
            }
            foreach (var sail in GameAccess.FindAll<BoatSailPosition>(includeInactive: true))
            {
                if (sail == null)
                    continue;
                try
                {
                    var boat = sail.SpawnBoat();
                    RogueLog.Info($"Debug: sail SpawnBoat={(boat != null ? boat.name : "null")} x={(boat != null ? boat.transform.position.x : sail.transform.position.x):F0}");
                    if (boat != null)
                        return true;
                }
                catch (Exception ex) { RogueLog.Warn("sail SpawnBoat: " + ex.Message); }
            }
            RogueLog.Info("Debug: no lighthouse or sail position spawned a boat");
            return false;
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
