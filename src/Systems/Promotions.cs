using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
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
        private static readonly Dictionary<string, int> Global = new();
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

        private static bool _restoreArmed;
        private static int _restoreWait;

        public static void OnLevelLoaded()
        {
            _restoreArmed = true;
            _restoreWait = 0;
            _restoreTries = 0;
        }

        /// <summary>直接调用抱狗、抱隐者的原方法。卡开着时这些方法应被跳过，对象不改父级、不挪位置。</summary>
        public static void DebugInvokeGrab(Dog dog, Troll troll, Hermit hermit)
        {
            Refresh(RunManager.HasRun ? RunManager.Stats : null);
            if (dog != null && troll != null)
            {
                var parent = dog.transform.parent;
                var x = dog.transform.position.x;
                var method = AccessTools.DeclaredMethod(typeof(Troll), "PickupDog", new[] { typeof(Dog) });
                if (method == null)
                    RogueLog.Info("[review] dog PickupDog method missing");
                else
                {
                    try { method.Invoke(troll, new object[] { dog }); }
                    catch (Exception ex) { RogueLog.Warn("[review] dog invoke " + ex.Message); }
                }
                var moved = dog.transform.parent != parent || Mathf.Abs(dog.transform.position.x - x) > 0.25f;
                RogueLog.Info($"[review] dog grab skipped moved={moved} dog={_dog}");
            }
            if (hermit != null)
            {
                var parent = hermit.transform.parent;
                var x = hermit.transform.position.x;
                try
                {
                    hermit.SendHermitStolen();
                    hermit.RecvHermitStolen();
                }
                catch (Exception ex) { RogueLog.Warn("[review] hermit invoke " + ex.Message); }
                var moved = hermit.transform.parent != parent || Mathf.Abs(hermit.transform.position.x - x) > 0.25f;
                RogueLog.Info($"[review] hermit steal skipped moved={moved} hermit={_hermit}");
            }
        }

        /// <summary>往建筑付 1 枚真金币，再把计数推过 50 和 100。测完把工匠卡、计数和这次晋升放回去。</summary>
        public static void DebugWorkerPay()
        {
            if (!RunManager.HasRun)
                return;
            var player = GameAccess.MainPlayer();
            if (player == null)
            {
                RogueLog.Info("[elite] pay no player");
                return;
            }
            WriteSave();
            var people = RunManager.Run.ElitePeople != null
                ? new List<ElitePerson>(RunManager.Run.ElitePeople)
                : new List<ElitePerson>();
            var progress = RunManager.Run.EliteProgress != null
                ? new Dictionary<string, int>(RunManager.Run.EliteProgress)
                : new Dictionary<string, int>();
            var wasElite = RunManager.Stats.WorkerElite;
            Global.TryGetValue("Worker", out var wasGlobal);
            var beforePromoted = CountPromoted("Worker");
            RunManager.Stats.WorkerElite = Math.Max(1, wasElite);
            Refresh(RunManager.Stats);
            var coinsBefore = 0;
            try { coinsBefore = player.coins; }
            catch { }
            var paid = TryPayOne(player);
            Global.TryGetValue("Worker", out var afterReal);
            var gap = 50 - (afterReal % 50);
            if (gap == 0)
                gap = 50;
            OnBuildingCoins(gap);
            Global.TryGetValue("Worker", out var mid);
            var midPromoted = CountPromoted("Worker");
            OnBuildingCoins(50);
            Global.TryGetValue("Worker", out var end);
            var endPromoted = CountPromoted("Worker");
            RogueLog.Info($"[elite] pay real={paid} coins {coinsBefore} global {wasGlobal}->{afterReal}->{mid}->{end} promoted {beforePromoted}->{midPromoted}->{endPromoted}");
            RunManager.Run.ElitePeople = people;
            RunManager.Run.EliteProgress = progress;
            foreach (var rec in People.Values)
                rec.Promoted = false;
            Used.Clear();
            Global["Worker"] = wasGlobal;
            if (wasGlobal <= 0)
                Global.Remove("Worker");
            Restore();
            RunManager.Stats.WorkerElite = wasElite;
            Refresh(RunManager.Stats);
            RunManager.SaveNow();
            RogueLog.Info($"[elite] pay restored elite={wasElite} global={wasGlobal} promoted={CountPromoted("Worker")}");
        }

        private static bool TryPayOne(Player player)
        {
            var all = GameAccess.Mgr?.payables?.AllPayables;
            if (all == null)
                return false;
            Payable target = null;
            var best = -1;
            for (var i = 0; i < all.Length; i++)
            {
                var p = all[i];
                if (p == null)
                    continue;
                var price = 0;
                try { price = p.Price; }
                catch { continue; }
                if (price > best)
                {
                    var can = false;
                    try { can = p.CanPay(player); }
                    catch { can = false; }
                    if (!can)
                        continue;
                    best = price;
                    target = p;
                }
            }
            if (target == null)
            {
                RogueLog.Info("[elite] pay no payable");
                return false;
            }
            try
            {
                var select = AccessTools.Method(typeof(Player), "SelectPayable");
                select?.Invoke(player, new object[] { target });
                var add = AccessTools.Method(typeof(Player), "AddCurrencyToSelectedPayable");
                add?.Invoke(player, null);
                RogueLog.Info($"[elite] pay sent 1 toward {target.name}@{target.transform.position.x:0} price={best}");
                return true;
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[elite] pay: " + ex.Message);
                return false;
            }
        }

        public static void DebugRoundtrip()
        {
            WriteSave();
            var saved = RunManager.Run?.ElitePeople?.Count ?? 0;
            foreach (var rec in People.Values)
                rec.Promoted = false;
            Used.Clear();
            Restore();
            var back = 0;
            foreach (var rec in People.Values)
                if (rec.Promoted) back++;
            RogueLog.Info($"[review] elite roundtrip saved={saved} back={back}");
        }

        public static void WriteSave()
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            run.ElitePeople ??= new List<ElitePerson>();
            var land = GameAccess.CurrentLand;
            var kept = new List<ElitePerson>();
            foreach (var person in run.ElitePeople)
                if (person != null && person.Land != land)
                    kept.Add(person);
            run.ElitePeople.Clear();
            run.ElitePeople.AddRange(kept);
            run.EliteProgress ??= new Dictionary<string, int>();
            run.EliteProgress.Clear();
            foreach (var kv in Global)
                if (kv.Value > 0)
                    run.EliteProgress[kv.Key] = kv.Value;
            foreach (var rec in People.Values)
            {
                if (!rec.Promoted || rec.Unit == null)
                    continue;
                run.ElitePeople.Add(new ElitePerson
                {
                    Land = land,
                    School = rec.School,
                    X = rec.Unit.transform.position.x,
                });
            }
            RogueLog.Info($"[elite] save snapshot {run.ElitePeople.Count}");
        }

        public static void Tick()
        {
            VeteranLook.Tick();
            VeteranLook.MaybeSelfTest();
            WatchDog();
            var land = GameAccess.CurrentLand;
            if (land != _land)
            {
                _land = land;
                Used.Clear();
                RogueLog.Info($"[elite] charges reset on land {land}");
            }
            if (!_restoreArmed || !RunManager.HasRun)
                return;
            if (++_restoreWait < 60)
                return;
            _restoreWait = 0;
            if (_restoreTries++ > 20)
            {
                _restoreArmed = false;
                RogueLog.Info("[elite] restore gave up after retries");
                return;
            }
            if (Restore())
                _restoreArmed = false;
        }

        private static int _restoreTries;

        /// <summary>把已存的精英改记到另一座岛再认人，新人不应被标成精英。测完按原岛认回。</summary>
        public static void DebugOtherLand()
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            WriteSave();
            var people = run.ElitePeople;
            if (people == null || people.Count == 0)
            {
                RogueLog.Info("[elite] other-land none saved");
                return;
            }
            var lands = new int[people.Count];
            for (var i = 0; i < people.Count; i++)
                lands[i] = people[i] != null ? people[i].Land : -1;
            foreach (var person in people)
                if (person != null)
                    person.Land = 99;
            foreach (var rec in People.Values)
                rec.Promoted = false;
            Used.Clear();
            Restore();
            var marked = 0;
            foreach (var rec in People.Values)
                if (rec.Promoted)
                    marked++;
            RogueLog.Info($"[elite] other-land marked={marked} saved={people.Count} landNow={GameAccess.CurrentLand}");
            for (var i = 0; i < people.Count; i++)
                if (people[i] != null)
                    people[i].Land = lands[i];
            foreach (var rec in People.Values)
                rec.Promoted = false;
            Used.Clear();
            Restore();
            RunManager.SaveNow();
        }

        private static bool Restore()
        {
            var run = RunManager.Run;
            if (run?.EliteProgress != null)
            {
                foreach (var kv in run.EliteProgress)
                    Global[kv.Key] = kv.Value;
            }
            var people = run?.ElitePeople;
            if (people == null || people.Count == 0)
            {
                RogueLog.Info("[elite] restore none");
                return true;
            }
            var land = GameAccess.CurrentLand;
            var used = new HashSet<IntPtr>();
            var restored = 0;
            var missed = 0;
            foreach (var person in people)
            {
                if (person == null || person.Land != land || string.IsNullOrEmpty(person.School))
                    continue;
                var unit = Nearest(person.School, person.X, used);
                if (unit != null && People.TryGetValue(unit.Pointer, out var already) && already.Promoted && already.School == person.School)
                {
                    used.Add(unit.Pointer);
                    restored++;
                    continue;
                }
                if (unit == null)
                {
                    missed++;
                    RogueLog.Info($"[elite] restore missed {person.School} x={person.X:0}");
                    continue;
                }
                used.Add(unit.Pointer);
                var rec = Get(unit, unit.Pointer);
                rec.Promoted = true;
                rec.School = person.School;
                if (person.School == "Archery")
                {
                    var archer = unit as Archer;
                    if (archer != null && InSquad(archer))
                    {
                        try { rec.Squad = archer._knight.Pointer; }
                        catch { rec.Squad = IntPtr.Zero; }
                    }
                }
                Used.TryGetValue(person.School, out var n);
                Used[person.School] = n + 1;
                Mark(unit.gameObject);
                restored++;
                RogueLog.Info($"[elite] restored {person.School} {unit.name} x={unit.transform.position.x:0}");
            }
            StatApplier.ForceNextTick();
            RogueLog.Info($"[elite] restore count={restored} missed={missed}");
            return missed == 0;
        }

        private static Component Nearest(string school, float x, HashSet<IntPtr> used)
        {
            Component best = null;
            var bestDist = 15f;
            void Consider(Component unit)
            {
                if (unit == null || used.Contains(unit.Pointer))
                    return;
                var dist = Mathf.Abs(unit.transform.position.x - x);
                if (dist >= bestDist)
                    return;
                bestDist = dist;
                best = unit;
            }
            if (school == "Worker")
            {
                var all = GameAccess.FindAll<Worker>();
                if (all != null)
                    foreach (var u in all) Consider(u);
            }
            else if (school == "Farmer")
            {
                var all = GameAccess.FindAll<Farmer>();
                if (all != null)
                    foreach (var u in all) Consider(u);
            }
            else if (school == "Knight")
            {
                var all = GameAccess.FindAll<Knight>();
                if (all != null)
                    foreach (var u in all) Consider(u);
            }
            else
            {
                var all = GameAccess.FindAll<Archer>();
                if (all != null)
                    foreach (var u in all) Consider(u);
            }
            return best;
        }

        public static bool IsPromoted(GameObject go)
        {
            if (go == null)
                return false;
            var unit = UnitOf(go);
            return unit != null && People.TryGetValue(unit.Pointer, out var rec) && rec.Promoted;
        }

        public static string PromotedSchool(GameObject go)
        {
            var unit = UnitOf(go);
            if (unit == null || !People.TryGetValue(unit.Pointer, out var rec) || !rec.Promoted)
                return "";
            return rec.School ?? "";
        }

        /// <summary>换岛后的新单位重新套上精英外观，并把存档里的岛和位置改到现在。</summary>
        public static void CarryElite(GameObject go, string school, int fromLand, float oldX, HashSet<ElitePerson> used)
        {
            if (go == null || string.IsNullOrEmpty(school))
                return;
            var unit = UnitOf(go);
            if (unit == null)
                return;
            var rec = Get(unit, unit.Pointer);
            rec.Promoted = true;
            rec.School = school;
            Mark(go);
            var run = RunManager.Run;
            if (run == null)
                return;
            run.ElitePeople ??= new List<ElitePerson>();
            ElitePerson best = null;
            var bestDist = 80f;
            foreach (var person in run.ElitePeople)
            {
                if (person == null || (used != null && used.Contains(person)) || person.Land != fromLand || person.School != school)
                    continue;
                var dist = Mathf.Abs(person.X - oldX);
                if (dist >= bestDist)
                    continue;
                bestDist = dist;
                best = person;
            }
            var land = GameAccess.CurrentLand;
            var x = go.transform.position.x;
            if (best == null)
            {
                best = new ElitePerson { School = school };
                run.ElitePeople.Add(best);
            }
            used?.Add(best);
            best.Land = land;
            best.X = x;
            RogueLog.Info($"[elite] carried {school} {go.name} land={land} x={x:0}");
        }

        /// <summary>自测结束时把这个人的精英身份放回测试前。</summary>
        public static void DebugRestorePromotion(GameObject go, bool promoted, string school)
        {
            var unit = UnitOf(go);
            if (unit == null)
                return;
            var rec = Get(unit, unit.Pointer);
            rec.Promoted = promoted;
            if (promoted && !string.IsNullOrEmpty(school))
                rec.School = school;
            if (promoted)
                Mark(go);
        }

        private static Component UnitOf(GameObject go)
        {
            if (go == null)
                return null;
            return go.GetComponent<Archer>() as Component
                   ?? go.GetComponent<Farmer>()
                   ?? go.GetComponent<Worker>()
                   ?? (Component)go.GetComponent<Knight>();
        }

        public static void OnArrow(Archer archer)
        {
            if (_archery <= 0 || archer == null)
                return;
            try
            {
                if (!archer.HasKnight() || archer._knight == null)
                    return;
                AddGlobal("Archery", 1, NeedArrows);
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
            if (archer == null || InSquad(archer))
                return;
            AddGlobal("Hunt", 1, NeedKills);
        }

        private static bool _hammerSeen;

        /// <summary>工匠晋升数的是花在建筑上的金币，不数锤击。锤击挂钩只记一次，用来确认原方法还会不会被调用。</summary>
        public static void OnHammer(Worker worker)
        {
            if (_hammerSeen || worker == null)
                return;
            _hammerSeen = true;
            RogueLog.Info("[elite] hammer hit seen once; promotion uses building coins, not hammer hits");
        }

        /// <summary>建筑上花掉的金币。每满 50 枚，随机晋升一名还没晋升的工匠。</summary>
        public static void OnBuildingCoins(int coins)
        {
            if (_worker <= 0 || coins <= 0)
                return;
            RogueLog.Info($"[elite] building coins +{coins} worker");
            AddGlobal("Worker", coins, NeedHammer);
        }

        public static void OnKnightCoin(Knight knight)
        {
            if (_knight <= 0 || knight == null)
                return;
            AddGlobal("Knight", 1, NeedCoins);
        }

        public static void OnFarm(Farmland farm)
        {
            if (_farmer <= 0 || farm == null)
                return;
            var gold = 1;
            try { gold = Mathf.Max(1, farm.coinYield); }
            catch { gold = 1; }
            if (FarmBonusNear(farm.transform.position.x))
            {
                var extra = Mathf.Max(1, gold / 2);
                GameAccess.DropCoin(farm.transform.position, extra);
                RogueLog.Info($"[elite] farm bonus +{extra}");
            }
            AddGlobal("Farmer", gold, NeedFarmGold);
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
            Drain(school, NeedOf(school));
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
            PatchDogGrab(harmony, typeof(Troll));
            PatchDogGrab(harmony, typeof(Lurker));
            var blockHermit = new HarmonyMethod(typeof(Promotions), nameof(HermitStolen_Prefix));
            foreach (var name in new[] { "SendHermitStolen", "RecvHermitStolen" })
            {
                var stolen = AccessTools.Method(typeof(Hermit), name);
                if (stolen != null)
                    harmony.Patch(stolen, prefix: blockHermit);
                else
                    RogueLog.Warn("[elite] Hermit." + name + " not found");
            }
            var squid = AccessTools.Method(typeof(Squid), "ShouldGrabCitizen");
            if (squid != null)
                harmony.Patch(squid, postfix: new HarmonyMethod(typeof(Promotions), nameof(SquidGrab_Postfix)));
        }

        /// <summary>Ctrl+F2。猎手、农民、骑士、小队弓手各把全局计数打满一档，只走原来的计数方法。</summary>
        public static void DebugCrossOnce()
        {
            if (!RunManager.HasRun)
                return;
            Refresh(RunManager.Stats);
            var squadKnight = AttachForSquadTest(2);
            FreeOneArcherForHunt(squadKnight);
            Cross("Hunt", gap =>
            {
                var archer = FirstArcher(inSquad: false);
                if (archer == null)
                {
                    RogueLog.Info("[elite] cross Hunt no free archer");
                    return;
                }
                for (var i = 0; i < gap; i++)
                    OnHuntKill(archer.gameObject);
            });
            Cross("Farmer", gap =>
            {
                Farmland farm = null;
                foreach (var f in GameAccess.FindAll<Farmland>(includeInactive: true))
                    if (f != null)
                    {
                        farm = f;
                        break;
                    }
                if (farm == null)
                {
                    var x = 0f;
                    var player = GameAccess.MainPlayer();
                    if (player != null)
                        x = player.transform.position.x;
                    try
                    {
                        farm = Farmland.CreateOrFindExisting(new Vector2(x, GameAccess.GroundY()));
                        RogueLog.Info($"[elite] created farmland={(farm != null ? farm.name : "null")} x={x:0}");
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[elite] CreateOrFindExisting: " + ex.Message);
                    }
                }
                if (farm == null)
                {
                    RogueLog.Info("[elite] cross Farmer no farmland");
                    return;
                }
                var fieldYield = 1;
                try { fieldYield = Mathf.Max(1, farm.coinYield); }
                catch { fieldYield = 1; }
                RogueLog.Info($"[elite] farm harvest +{gap} fieldYield={fieldYield}");
                AddGlobal("Farmer", gap, NeedFarmGold);
            });
            Cross("Knight", gap =>
            {
                Knight knight = null;
                foreach (var k in GameAccess.FindAll<Knight>())
                    if (k != null)
                    {
                        knight = k;
                        break;
                    }
                if (knight == null)
                {
                    RogueLog.Info("[elite] cross Knight no knight");
                    return;
                }
                for (var i = 0; i < gap; i++)
                    OnKnightCoin(knight);
            });
            Cross("Archery", gap =>
            {
                var archer = FirstArcher(inSquad: true);
                if (archer == null)
                {
                    RogueLog.Info("[elite] cross Archery no squad archer");
                    return;
                }
                for (var i = 0; i < gap; i++)
                    OnArrow(archer);
            });
        }

        /// <summary>还差多少点才满一档。计数已经停在满档上时返回 0，只把这一档结算掉。</summary>
        private static int Gap(string school)
        {
            Global.TryGetValue(school, out var n);
            var need = NeedOf(school);
            if (need <= 0)
                return 0;
            if (n > 0 && n % need == 0)
                return 0;
            return need - (n % need);
        }

        private static void Cross(string school, Action<int> pump)
        {
            var before = CountPromoted(school);
            var gap = Gap(school);
            if (gap == 0)
                Drain(school, NeedOf(school));
            else
                pump(gap);
            var after = CountPromoted(school);
            RogueLog.Info($"[elite] cross {school} {before}->{after} gap={gap}");
        }

        private static int CountPromoted(string school)
        {
            var n = 0;
            foreach (var rec in People.Values)
                if (rec.Promoted && rec.School == school)
                    n++;
            return n;
        }

        private static Archer FirstArcher(bool inSquad)
        {
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer == null)
                    continue;
                if (InSquad(archer) == inSquad)
                    return archer;
            }
            return null;
        }

        /// <summary>骑士会把身边的弓手都收进小队。留出两名还没晋升的队外弓手，猎手才看得出只升其中一个。</summary>
        private static void FreeOneArcherForHunt(Knight keep)
        {
            var free = 0;
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer != null && !InSquad(archer) && !AlreadyPromoted(archer))
                    free++;
            }
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (free >= 2 || archer == null || !InSquad(archer) || AlreadyPromoted(archer))
                    continue;
                if (keep != null)
                {
                    try
                    {
                        if (archer._knight != null && archer._knight.Pointer == keep.Pointer)
                            continue;
                    }
                    catch { }
                }
                try
                {
                    archer.SetKnight(null);
                    free++;
                    RogueLog.Info($"[elite] cleared {archer.name} off the squad for the hunt test");
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("[elite] clear knight: " + ex.Message);
                    return;
                }
            }
        }

        private static bool AlreadyPromoted(Component unit)
        {
            return unit != null && People.TryGetValue(unit.Pointer, out var rec) && rec.Promoted;
        }

        /// <summary>把还没跟骑士的弓手挂到最近的骑士上，凑够小队精锐的测试人数。不生成新单位。</summary>
        private static Knight AttachForSquadTest(int want)
        {
            Knight knight = null;
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer == null || !InSquad(archer) || !AlreadyPromoted(archer))
                    continue;
                if (!People.TryGetValue(archer.Pointer, out var rec) || rec.School != "Archery")
                    continue;
                try { knight = archer._knight; }
                catch { knight = null; }
                if (knight != null)
                    break;
            }
            if (knight == null)
            {
                var best = float.MaxValue;
                var player = GameAccess.MainPlayer();
                var px = player != null ? player.transform.position.x : 0f;
                foreach (var k in GameAccess.FindAll<Knight>())
                {
                    if (k == null)
                        continue;
                    var d = Mathf.Abs(k.transform.position.x - px);
                    if (d < best)
                    {
                        best = d;
                        knight = k;
                    }
                }
            }
            if (knight == null)
            {
                RogueLog.Info("[elite] cross no knight to attach archers");
                return null;
            }
            var have = 0;
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer == null || !InSquad(archer))
                    continue;
                try
                {
                    if (archer._knight.Pointer == knight.Pointer)
                        have++;
                }
                catch { }
            }
            var attached = 0;
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer == null || InSquad(archer) || have + attached >= want)
                    continue;
                try
                {
                    archer.SetKnight(knight);
                    attached++;
                }
                catch (Exception ex) { RogueLog.Warn("[elite] SetKnight: " + ex.Message); }
            }
            RogueLog.Info($"[elite] attached {attached} archers to {knight.name}, squad now {have + attached}");
            return knight;
        }

        /// <summary>
        /// 调试按钮用。五张精英卡已经算进属性之后，把场上的人计数灌满。
        /// 小队精锐只处理跟着骑士的弓手，猎手处理其余弓手。一个人只晋升一派。
        /// 只在按下按钮时各搜一次，不在平时搜。
        /// </summary>
        public static void FillPresent()
        {
            Refresh(RunManager.HasRun ? RunManager.Stats : null);
            var archery = FillArchers(squad: true, "Archery", NeedArrows);
            var hunt = FillArchers(squad: false, "Hunt", NeedKills);
            var work = FillAll<Worker>("Worker", NeedHammer);
            var farm = FillAll<Farmer>("Farmer", NeedFarmGold);
            var knight = FillAll<Knight>("Knight", NeedCoins);
            foreach (var rec in People.Values)
            {
                if (rec.Promoted && rec.Unit != null)
                    Mark(rec.Unit.gameObject);
            }
            RogueLog.Info($"[elite] filled squadArchers={archery} huntArchers={hunt} workers={work} farmers={farm} knights={knight}");
            RunManager.Push($"调试：精英晋升 小队弓{archery} 猎手弓{hunt} 工匠{work} 农民{farm} 骑士{knight}", Color.cyan);
        }

        private static bool InSquad(Archer archer)
        {
            try { return archer != null && archer.HasKnight() && archer._knight != null; }
            catch { return false; }
        }

        private static int FillArchers(bool squad, string school, int need)
        {
            if (Stacks(school) <= 0)
                return 0;
            var all = GameAccess.FindAll<Archer>();
            if (all == null)
                return 0;
            var n = 0;
            foreach (var archer in all)
            {
                if (archer == null)
                    continue;
                var has = false;
                IntPtr squadPtr = IntPtr.Zero;
                try
                {
                    has = archer.HasKnight() && archer._knight != null;
                    if (has)
                        squadPtr = archer._knight.Pointer;
                }
                catch { has = false; }
                if (has != squad)
                    continue;
                if (FillOne(archer, archer.Pointer, school, need, squad ? squadPtr : IntPtr.Zero))
                    n++;
            }
            return n;
        }

        private static int FillAll<T>(string school, int need) where T : Component
        {
            if (Stacks(school) <= 0)
                return 0;
            var all = GameAccess.FindAll<T>();
            if (all == null)
                return 0;
            var n = 0;
            foreach (var unit in all)
            {
                if (unit != null && FillOne(unit, unit.Pointer, school, need, IntPtr.Zero))
                    n++;
            }
            return n;
        }

        private static bool FillOne(Component unit, IntPtr ptr, string school, int need, IntPtr squad)
        {
            if (unit == null || Stacks(school) <= 0)
                return false;
            if (People.TryGetValue(ptr, out var existing) && (existing.Promoted || existing.Ready))
                return false;
            var rec = Get(unit, ptr);
            rec.Progress = Math.Max(rec.Progress, need);
            TryPromote(rec, school, squad);
            return rec.Promoted;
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

        private static int NeedOf(string school) => school switch
        {
            "Archery" => NeedArrows,
            "Hunt" => NeedKills,
            "Worker" => NeedHammer,
            "Farmer" => NeedFarmGold,
            "Knight" => NeedCoins,
            _ => int.MaxValue,
        };

        private static void AddGlobal(string school, int amount, int need)
        {
            if (Stacks(school) <= 0 || amount <= 0)
                return;
            Global.TryGetValue(school, out var n);
            n += amount;
            Global[school] = n;
            RogueLog.Info($"[elite] global {school} {n}/{need}");
            Drain(school, need);
        }

        private static void Drain(string school, int need)
        {
            if (need <= 0 || Stacks(school) <= 0)
                return;
            Global.TryGetValue(school, out var n);
            var guard = 0;
            while (n >= need && guard++ < 8)
            {
                if (!PromoteRandom(school))
                    break;
                n -= need;
            }
            Global[school] = n;
        }

        private static bool PromoteRandom(string school)
        {
            var options = new List<Rec>();
            if (school == "Archery" || school == "Hunt")
            {
                var all = GameAccess.FindAll<Archer>();
                if (all == null)
                    return false;
                foreach (var archer in all)
                {
                    if (archer == null)
                        continue;
                    var squad = InSquad(archer);
                    if (school == "Archery" && !squad)
                        continue;
                    if (school == "Hunt" && squad)
                        continue;
                    var rec = Get(archer, archer.Pointer);
                    if (rec.Promoted)
                        continue;
                    IntPtr squadPtr = IntPtr.Zero;
                    if (school == "Archery")
                    {
                        try { squadPtr = archer._knight.Pointer; }
                        catch { continue; }
                        rec.Squad = squadPtr;
                        if (SquadPromoted(squadPtr) >= Stacks(school))
                        {
                            RogueLog.Info($"[elite] {archer.name} waits, this squad already has {Stacks(school)}");
                            continue;
                        }
                    }
                    options.Add(rec);
                }
            }
            else if (school == "Worker")
                Collect<Worker>(school, options);
            else if (school == "Farmer")
                Collect<Farmer>(school, options);
            else if (school == "Knight")
                Collect<Knight>(school, options);
            if (options.Count == 0)
            {
                RogueLog.Info($"[elite] global {school} ready but nobody to promote");
                return false;
            }
            var pick = options[UnityEngine.Random.Range(0, options.Count)];
            TryPromote(pick, school, pick.Squad);
            return pick.Promoted;
        }

        private static void Collect<T>(string school, List<Rec> options) where T : Component
        {
            var all = GameAccess.FindAll<T>();
            if (all == null)
                return;
            foreach (var unit in all)
            {
                if (unit == null)
                    continue;
                var rec = Get(unit, unit.Pointer);
                if (!rec.Promoted)
                    options.Add(rec);
            }
        }

        private static void TryPromote(Rec rec, string school, IntPtr squad)
        {
            if (rec.Promoted)
                return;
            var stacks = Stacks(school);
            if (stacks <= 0)
                return;
            rec.Squad = squad;
            if (school == "Archery" && squad != IntPtr.Zero && SquadPromoted(squad) >= stacks)
            {
                if (!rec.Ready)
                    RogueLog.Info($"[elite] {rec.Unit.name} waits, this squad already has {stacks}");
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
            var title = school switch
            {
                "Archery" => "小队精锐",
                "Hunt" => "猎手",
                "Worker" => "工匠",
                "Farmer" => "农民",
                "Knight" => "骑士",
                _ => school,
            };
            RunManager.Push($"{title}晋升", RunManager.SchoolColor(School.Crown), 4f);
            RogueLog.Info($"[elite] promoted {school} {rec.Unit.name} progress={rec.Progress} used={used + 1}/{4 * stacks} squad={(squad == IntPtr.Zero ? "no" : "yes")}");
            RunManager.SaveNow();
        }

        private static void PromoteReady(string school)
        {
            Rec best = null;
            var bestStacks = -1;
            foreach (var rec in People.Values)
            {
                if (!rec.Ready || rec.School != school || rec.Unit == null)
                    continue;
                var stacks = VeteranLook.StacksOf(rec.Unit.gameObject);
                if (best != null && stacks <= bestStacks)
                    continue;
                best = rec;
                bestStacks = stacks;
            }
            if (best == null)
                return;
            TryPromote(best, school, best.Squad);
            if (best.Promoted)
                RogueLog.Info($"[elite] chose {best.Unit.name} veteranStacks={bestStacks}");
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
            Mark(go);
        }

        private static void Mark(GameObject go)
        {
            if (go == null)
                return;
            try
            {
                var mark = go.GetComponent<PromotionGlow>() ?? go.AddComponent<PromotionGlow>();
                mark.Show();
                if (VeteranLook.StacksOf(go) > 0)
                    mark.ApplyVeteran(VeteranLook.StacksOf(go));
            }
            catch (Exception ex) { RogueLog.Warn("[elite] mark failed: " + ex.Message); }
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

        private static void PatchDogGrab(Harmony harmony, Type type)
        {
            var method = AccessTools.DeclaredMethod(type, "PickupDog", new[] { typeof(Dog) });
            if (method == null)
            {
                RogueLog.Warn($"[elite] {type.Name}.PickupDog(Dog) not found");
                return;
            }
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Promotions), nameof(PickupDog_Prefix)));
            RogueLog.Info($"[elite] patched {type.Name}.PickupDog");
            var blockTouch = new HarmonyMethod(typeof(Promotions), nameof(DogTrigger_Prefix));
            foreach (var name in new[] { "OnTriggerEnter2D", "OnTriggerStay2D" })
            {
                var touch = AccessTools.DeclaredMethod(type, name, new[] { typeof(Collider2D) });
                if (touch == null)
                {
                    RogueLog.Warn($"[elite] {type.Name}.{name} not found");
                    continue;
                }
                harmony.Patch(touch, prefix: blockTouch);
                RogueLog.Info($"[elite] patched {type.Name}.{name}");
            }
        }

        /// <summary>巨魔靠近时走的是碰撞，不一定进 PickupDog。卡开着就跳过这次碰撞。</summary>
        private static bool DogTrigger_Prefix(Collider2D other)
        {
            if (!_dog || other == null)
                return true;
            if (other.GetComponentInParent<Dog>() == null)
                return true;
            _grabBlocked = true;
            RogueLog.Info("[elite] blocked a monster picking up the dog");
            return false;
        }

        private static bool IgnoreCarryTarget_Prefix(Damageable damageable, ref bool __result)
        {
            if (damageable == null || (!_dog && !_hermit))
                return true;
            var go = damageable.gameObject;
            if (!IsCarryTarget(go))
                return true;
            __result = true;
            RogueLog.Info("[elite] will not chase " + go.name);
            return false;
        }

        private static void ClearCarryTarget_Postfix(ref GameObject target, ref bool __result)
        {
            if (target == null || !IsCarryTarget(target))
                return;
            RogueLog.Info("[elite] dropped charge target " + target.name);
            target = null;
            __result = false;
        }

        private static bool IsCarryTarget(GameObject go)
        {
            if (go == null)
                return false;
            if (BlockGrab(go))
                return true;
            if (_dog && go.GetComponentInParent<Dog>() != null)
                return true;
            return _hermit && go.GetComponentInParent<Hermit>() != null;
        }

        private static bool PickupDog_Prefix()
        {
            if (!_dog)
                return true;
            _grabBlocked = true;
            RogueLog.Info("[elite] blocked a monster picking up the dog");
            return false;
        }

        private static Dog _watchDog;
        private static Enemy _watchEnemy;
        private static float _watchX;
        private static float _watchUntil;
        private static bool _watchWas;
        private static bool _grabBlocked;

        /// <summary>在狗旁边放下巨魔并让它自己走过去。卡开着时抱起应被拦住，狗不挪位置。</summary>
        public static void DebugDogWalk()
        {
            if (!RunManager.HasRun)
                return;
            _watchWas = RunManager.Stats.InvincibleDog;
            RunManager.Stats.InvincibleDog = true;
            Refresh(RunManager.Stats);
            var dog = SpawnTestDog();
            if (dog == null)
            {
                RunManager.Stats.InvincibleDog = _watchWas;
                Refresh(RunManager.Stats);
                RogueLog.Info("[dog] no dog");
                return;
            }
            var x = dog.transform.position.x;
            Enemy enemy = null;
            try
            {
                var bp = new EnemyBlueprint(EnemyType.TrollWeak, 0);
                enemy = bp.Instantiate(new Vector3(x + 2.2f, dog.transform.position.y, 0f), null);
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[dog] troll: " + ex.Message);
            }
            var mover = enemy != null ? enemy.GetComponent<Mover>() : null;
            try { mover?.SetGoal(x, 2.2f); }
            catch (Exception ex) { RogueLog.Warn("[dog] goal: " + ex.Message); }
            _watchDog = dog;
            _watchEnemy = enemy;
            _watchX = x;
            _watchUntil = Time.time + 8f;
            _grabBlocked = false;
            RogueLog.Info($"[dog] walk start dogX={x:0.0} trollX={(enemy != null ? enemy.transform.position.x : -999):0.0} mover={mover != null} invincible={_dog}");
        }

        private static Dog SpawnTestDog()
        {
            var player = GameAccess.MainPlayer();
            var x = (player != null ? player.transform.position.x : 0f) + 40f;
            var y = player != null ? player.transform.position.y : 0f;
            foreach (var spawn in Resources.FindObjectsOfTypeAll<DogSpawn>())
            {
                if (spawn == null || spawn.dogPrefab == null)
                    continue;
                var go = UnityEngine.Object.Instantiate(spawn.dogPrefab.gameObject, new Vector3(x, y, 0f), Quaternion.identity);
                RogueLog.Info("[dog] spawned from DogSpawn");
                return go.GetComponent<Dog>();
            }
            foreach (var dog in Resources.FindObjectsOfTypeAll<Dog>())
            {
                if (dog == null || dog.gameObject.scene.IsValid())
                    continue;
                var go = UnityEngine.Object.Instantiate(dog.gameObject, new Vector3(x, y, 0f), Quaternion.identity);
                RogueLog.Info("[dog] spawned from prefab " + dog.name);
                return go.GetComponent<Dog>();
            }
            return null;
        }

        private static void WatchDog()
        {
            if (_watchUntil <= 0f)
                return;
            var dog = _watchDog;
            if (dog != null)
                dog.transform.position = new Vector3(_watchX, dog.transform.position.y, dog.transform.position.z);
            try { _watchEnemy?.GetComponent<Mover>()?.SetGoal(_watchX, 2.2f); }
            catch { }
            if (Time.time < _watchUntil && !_grabBlocked)
                return;
            var parent = dog != null ? dog.transform.parent : null;
            var carried = parent != null && parent.GetComponentInParent<Enemy>() != null;
            var chain = "";
            for (var hop = dog != null ? dog.transform : null; hop != null && chain.Length < 180; hop = hop.parent)
                chain += hop.name + "/";
            var trollX = _watchEnemy != null ? _watchEnemy.transform.position.x : -999f;
            RogueLog.Info($"[dog] walk end blocked={_grabBlocked} carried={carried} dogX={(dog != null ? dog.transform.position.x : -999):0.0} trollX={trollX:0.0} chain={chain}");
            if (_watchEnemy != null)
                UnityEngine.Object.Destroy(_watchEnemy.gameObject);
            if (dog != null && dog.gameObject.name.Contains("(Clone)"))
                UnityEngine.Object.Destroy(dog.gameObject);
            if (RunManager.HasRun)
            {
                RunManager.Stats.InvincibleDog = _watchWas;
                Refresh(RunManager.Stats);
            }
            _watchDog = null;
            _watchEnemy = null;
            _watchUntil = 0f;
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
