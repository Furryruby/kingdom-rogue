using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 晋升计数只写在触发那一下的本人身上。没拿对应的卡时，挂钩只看一个整数就返回。
    /// 满员后计数不停。有人阵亡就从已经攒够的人里补一个，阵亡者自己的晋升清掉。
    /// </summary>
    internal static class Promotions
    {
        private const int NeedArrows = 30;
        private const int NeedKills = 30;
        private const int NeedFarmGold = 50;
        private const int NeedHammer = 50;
        private const int NeedCoins = 30;

        private static int _archery, _hunt, _worker, _farmer, _knight;
        private static bool _dog, _hermit;
        private static int _land = int.MinValue;
        private static readonly Dictionary<string, int> Used = new();
        private static readonly Dictionary<IntPtr, Rec> People = new();
        private static readonly List<Farmer> Farmers = new();

        private sealed class Rec
        {
            public Component Unit;
            public int Progress;
            public bool Promoted;
            public bool Ready;
            public string School;
            public IntPtr Squad;
        }

        public static void Refresh(RogueStats s)
        {
            _archery = s?.ArcherElite ?? 0;
            _hunt = s?.HuntElite ?? 0;
            _worker = s?.WorkerElite ?? 0;
            _farmer = s?.FarmerElite ?? 0;
            _knight = s?.KnightElite ?? 0;
            _dog = s != null && s.InvincibleDog;
            _hermit = s != null && s.InvincibleHermit;
        }

        public static void Tick()
        {
            var land = GameAccess.CurrentLand;
            if (land == _land)
                return;
            _land = land;
            Used.Clear();
            RogueLog.Info($"[elite] charges reset on land {land}");
        }

        public static bool IsPromoted(GameObject go)
        {
            if (go == null)
                return false;
            var unit = go.GetComponent<Archer>() as Component
                       ?? go.GetComponent<Farmer>()
                       ?? go.GetComponent<Worker>()
                       ?? (Component)go.GetComponent<Knight>();
            return unit != null && People.TryGetValue(unit.Pointer, out var rec) && rec.Promoted;
        }

        public static void OnArrow(Archer archer)
        {
            if (_archery <= 0 || archer == null)
                return;
            try
            {
                if (!archer.HasKnight() || archer._knight == null)
                    return;
                Touch(archer, archer.Pointer, "Archery", NeedArrows, archer._knight.Pointer);
            }
            catch (Exception ex) { RogueLog.Warn("[elite] arrow count failed: " + ex.Message); }
        }

        /// <summary>已晋升的弓手：没连珠时 50% 再来一支；有连珠时不掷骰，直接再来两支。</summary>
        public static int EliteExtraShots(Archer archer)
        {
            if (archer == null || !People.TryGetValue(archer.Pointer, out var rec) || !rec.Promoted)
                return -1;
            if (!RunManager.HasRun)
                return -1;
            if (RunManager.Stats.ExtraArrowChance > 0f)
                return 2;
            return UnityEngine.Random.value < 0.5f ? 1 : 0;
        }

        public static void OnHuntKill(GameObject attacker)
        {
            if (_hunt <= 0 || attacker == null)
                return;
            var archer = attacker.GetComponent<Archer>();
            if (archer == null)
                return;
            Touch(archer, archer.Pointer, "Hunt", NeedKills, IntPtr.Zero);
        }

        public static void OnHammer(Worker worker)
        {
            if (_worker <= 0 || worker == null)
                return;
            Touch(worker, worker.Pointer, "Worker", NeedHammer, IntPtr.Zero);
        }

        public static void OnKnightCoin(Knight knight)
        {
            if (_knight <= 0 || knight == null)
                return;
            Touch(knight, knight.Pointer, "Knight", NeedCoins, IntPtr.Zero);
        }

        public static void OnFarm(Farmland farm)
        {
            if (_farmer <= 0 || farm == null)
                return;
            var farmer = NearestFarmer(farm.transform.position.x);
            if (farmer == null)
                return;
            var gold = 1;
            try { gold = Mathf.Max(1, farm.coinYield); }
            catch { gold = 1; }
            var rec = Get(farmer, farmer.Pointer);
            if (!rec.Promoted)
            {
                rec.Progress += gold;
                if (rec.Progress >= NeedFarmGold)
                    TryPromote(rec, "Farmer", IntPtr.Zero);
            }
            else
            {
                var extra = Mathf.Max(1, gold / 2);
                GameAccess.DropCoin(farm.transform.position, extra);
                RogueLog.Info($"[elite] farm bonus +{extra} from {farmer.name}");
            }
        }

        public static bool FarmBonusNear(float x) => _farmer > 0 && NearestPromotedFarmer(x) != null;

        public static void OnDied(GameObject go)
        {
            if (go == null)
                return;
            var unit = go.GetComponent<Archer>() as Component
                       ?? go.GetComponent<Farmer>()
                       ?? go.GetComponent<Worker>()
                       ?? (Component)go.GetComponent<Knight>();
            if (unit == null || !People.TryGetValue(unit.Pointer, out var rec))
                return;
            var school = rec.School;
            var was = rec.Promoted;
            People.Remove(unit.Pointer);
            if (!was)
                return;
            if (Used.TryGetValue(school, out var n) && n > 0)
                Used[school] = n - 1;
            RogueLog.Info($"[elite] {go.name} died, {school} charge returned");
            PromoteReady(school);
        }

        public static bool BlockGrab(GameObject go)
        {
            if (go == null)
                return false;
            if (_dog && go.GetComponent<Dog>() != null)
                return true;
            if (_hermit && go.GetComponent<Hermit>() != null)
                return true;
            return false;
        }

        public static void Patch(Harmony harmony)
        {
            Post(harmony, typeof(Worker), "OnAnimHammerHit", nameof(Hammer_Postfix));
            Post(harmony, typeof(Knight), "HandleOnPickupCurrency", nameof(KnightCoin_Postfix));
            var farm = AccessTools.Method(typeof(Farmland), "ReceiveFarming");
            if (farm != null)
                harmony.Patch(farm, prefix: new HarmonyMethod(typeof(Promotions), nameof(Farm_Prefix)),
                    postfix: new HarmonyMethod(typeof(Promotions), nameof(Farm_Postfix)));
            Post(harmony, typeof(Farmer), "OnEnable", nameof(FarmerOn_Postfix));
            Post(harmony, typeof(Farmer), "OnDisable", nameof(FarmerOff_Postfix));
            var dog = AccessTools.Method(typeof(Troll), "PickupDog");
            if (dog != null)
                harmony.Patch(dog, prefix: new HarmonyMethod(typeof(Promotions), nameof(PickupDog_Prefix)));
            var stolen = AccessTools.Method(typeof(Hermit), "SendHermitStolen");
            if (stolen != null)
                harmony.Patch(stolen, prefix: new HarmonyMethod(typeof(Promotions), nameof(HermitStolen_Prefix)));
            var squid = AccessTools.Method(typeof(Squid), "ShouldGrabCitizen");
            if (squid != null)
                harmony.Patch(squid, postfix: new HarmonyMethod(typeof(Promotions), nameof(SquidGrab_Postfix)));
        }

        /// <summary>给场上的人直接灌满计数，用来看满员、补位和这一帧要多久。</summary>
        public static void Exercise()
        {
            Refresh(RunManager.HasRun ? RunManager.Stats : null);
            var watch = Stopwatch.StartNew();
            var archers = GameAccess.FindAll<Archer>();
            var pumped = 0;
            if (archers != null)
            {
                foreach (var archer in archers)
                {
                    if (archer == null || pumped >= 5)
                        break;
                    for (var i = 0; i < NeedKills; i++)
                        OnHuntKill(archer.gameObject);
                    pumped++;
                }
            }
            watch.Stop();
            var promoted = 0;
            var ready = 0;
            foreach (var rec in People.Values)
            {
                if (rec.Promoted) promoted++;
                if (rec.Ready) ready++;
            }
            RogueLog.Info($"[elite] exercise archers={pumped} promoted={promoted} ready={ready} huntStacks={_hunt} {watch.Elapsed.TotalMilliseconds:0.00}ms");
            Component spare = null;
            foreach (var rec in People.Values)
                if (rec.Ready && rec.Unit != null)
                    spare = rec.Unit;
            Component dead = null;
            foreach (var rec in People.Values)
                if (rec.Promoted && rec.Unit != null)
                    dead = rec.Unit;
            if (dead != null)
                OnDied(dead.gameObject);
            var spareNow = spare != null && People.TryGetValue(spare.Pointer, out var after) && after.Promoted;
            RogueLog.Info($"[elite] after death sparePromoted={spareNow} name={(spare != null ? spare.name : "none")}");
        }

        private static void Touch(Component unit, IntPtr ptr, string school, int need, IntPtr squad)
        {
            var stacks = Stacks(school);
            if (stacks <= 0 || unit == null)
                return;
            var rec = Get(unit, ptr);
            rec.Squad = squad;
            if (rec.Promoted)
                return;
            rec.Progress++;
            if (rec.Progress >= need)
                TryPromote(rec, school, squad);
        }

        private static void TryPromote(Rec rec, string school, IntPtr squad)
        {
            if (rec.Promoted)
                return;
            var stacks = Stacks(school);
            if (stacks <= 0)
                return;
            if (school == "Archery" && squad != IntPtr.Zero && SquadPromoted(squad) >= stacks)
            {
                rec.Ready = true;
                rec.School = school;
                return;
            }
            Used.TryGetValue(school, out var used);
            if (used >= 4 * stacks)
            {
                rec.Ready = true;
                rec.School = school;
                RogueLog.Info($"[elite] {rec.Unit.name} ready but {school} is full ({used}/{4 * stacks}) progress={rec.Progress}");
                return;
            }
            rec.Promoted = true;
            rec.Ready = false;
            rec.School = school;
            Used[school] = used + 1;
            Flash(rec.Unit.gameObject);
            StatApplier.ForceNextTick();
            RogueLog.Info($"[elite] promoted {school} {rec.Unit.name} progress={rec.Progress} used={used + 1}/{4 * stacks}");
        }

        private static void PromoteReady(string school)
        {
            foreach (var rec in People.Values)
            {
                if (!rec.Ready || rec.School != school || rec.Unit == null)
                    continue;
                TryPromote(rec, school, rec.Squad);
                if (rec.Promoted)
                    return;
            }
        }

        private static int SquadPromoted(IntPtr squad)
        {
            var n = 0;
            foreach (var rec in People.Values)
                if (rec.Promoted && rec.School == "Archery" && rec.Squad == squad)
                    n++;
            return n;
        }

        private static Rec Get(Component unit, IntPtr ptr)
        {
            if (!People.TryGetValue(ptr, out var rec))
            {
                rec = new Rec { Unit = unit };
                People[ptr] = rec;
            }
            rec.Unit = unit;
            return rec;
        }

        private static int Stacks(string school) => school switch
        {
            "Archery" => _archery,
            "Hunt" => _hunt,
            "Worker" => _worker,
            "Farmer" => _farmer,
            "Knight" => _knight,
            _ => 0
        };

        private static void Flash(GameObject go)
        {
            try { go.GetComponent<Character>()?.UpgradeTransitionFX(); }
            catch (Exception ex) { RogueLog.Warn("[elite] flash failed: " + ex.Message); }
        }

        private static Farmer NearestFarmer(float x)
        {
            Farmer best = null;
            var bestDist = 3f;
            for (var i = Farmers.Count - 1; i >= 0; i--)
            {
                var farmer = Farmers[i];
                if (farmer == null)
                {
                    Farmers.RemoveAt(i);
                    continue;
                }
                var dist = Mathf.Abs(farmer.transform.position.x - x);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = farmer;
                }
            }
            return best;
        }

        private static Farmer NearestPromotedFarmer(float x)
        {
            var farmer = NearestFarmer(x);
            return farmer != null && People.TryGetValue(farmer.Pointer, out var rec) && rec.Promoted ? farmer : null;
        }

        private static void Post(Harmony harmony, Type type, string name, string postfix)
        {
            var method = AccessTools.Method(type, name);
            if (method == null)
            {
                RogueLog.Warn($"[elite] {type.Name}.{name} not found");
                return;
            }
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(Promotions), postfix));
        }

        private static void Farm_Prefix(Farmland __instance, out int __state)
        {
            __state = __instance != null ? __instance.currentFarmPoints : -1;
        }

        private static void Farm_Postfix(Farmland __instance, int __state)
        {
            if (__instance == null || __state < 0 || __instance.currentFarmPoints >= __state)
                return;
            OnFarm(__instance);
        }

        private static void Hammer_Postfix(Worker __instance) => OnHammer(__instance);
        private static void KnightCoin_Postfix(Knight __instance) => OnKnightCoin(__instance);
        private static void FarmerOn_Postfix(Farmer __instance) { if (__instance != null && !Farmers.Contains(__instance)) Farmers.Add(__instance); }
        private static void FarmerOff_Postfix(Farmer __instance) => Farmers.Remove(__instance);

        private static bool PickupDog_Prefix()
        {
            if (!_dog)
                return true;
            RogueLog.Info("[elite] blocked a monster picking up the dog");
            return false;
        }

        private static bool HermitStolen_Prefix()
        {
            if (!_hermit)
                return true;
            RogueLog.Info("[elite] blocked a monster stealing the hermit");
            return false;
        }

        private static void SquidGrab_Postfix(Squid __instance, ref bool __result)
        {
            if (!__result || __instance == null || __instance._grabTarget == null)
                return;
            if (BlockGrab(__instance._grabTarget.gameObject))
            {
                __result = false;
                RogueLog.Info("[elite] squid left " + __instance._grabTarget.name);
            }
        }
    }
}
