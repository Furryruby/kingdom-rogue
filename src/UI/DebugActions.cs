using System;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using KingdomRogue.Systems;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KingdomRogue.UI
{
    /// <summary>
    /// Debug actions shared by the hotkeys and the on-screen buttons.
    /// Each one runs only when a key or a button asks for it. None of them search the map every frame.
    /// </summary>
    internal static class DebugActions
    {
        public const string EliteCards = "unit_marksman:1,hunt_promote:1,work_promote:1,farm_promote:1,knight_promote:1";
        public const string StandCards = "king_roundtable:1,king_architect:1,fk_stand:1,fk_camp:0,fk_double:0,fk_paid:0";
        public const string CampCards = "king_population:1,voy_veterans:1,fk_camp:1,fk_stand:0,fk_double:0,fk_paid:0";
        public const string ClearFusionCards = "fk_stand:0,fk_camp:0,fk_double:0,fk_paid:0";

        public static void GiveElites()
        {
            RunManager.DebugSetCardStacks(EliteCards);
            Promotions.FillPresent();
        }

        public static void RingBoarding() => BoardingPriority.DebugRing();

        public static void GiveSeaRuler()
        {
            RunManager.DebugSetCardStacks("voy_veterans:1");
            if (RunManager.HasRun)
                VoyageEffects.ApplyScene(RunManager.Stats);
        }

        public static void GiveStand() => RunManager.DebugSetCardStacks(StandCards);

        /// <summary>换成这座岛马厩里跑得最快的坐骑，并停掉体力消耗。</summary>
        public static void FastMount()
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            Steed best = null;
            var bestRun = -1f;
            foreach (var shop in GameAccess.FindAll<SteedSpawn>(true))
            {
                var steeds = shop != null ? shop.steeds : null;
                if (steeds == null)
                    continue;
                for (var i = 0; i < steeds.Length; i++)
                {
                    var prefab = steeds[i];
                    if (prefab == null || prefab.runSpeed <= bestRun)
                        continue;
                    bestRun = prefab.runSpeed;
                    best = prefab;
                }
            }
            if (best != null)
            {
                var pos = player.transform.position;
                var go = UnityEngine.Object.Instantiate(best.gameObject, pos, Quaternion.identity);
                var spawned = go.GetComponent<Steed>();
                if (spawned != null)
                {
                    player.Ride(spawned, true, true);
                    RogueLog.Info($"[steed] debug ride {spawned.name} run={spawned.runSpeed:0.00} walk={spawned.walkSpeed:0.00}");
                }
            }
            else
                RogueLog.Info("[steed] debug ride: no stable mount, keeping the current one");
            StatApplier.DebugNoSteedStamina = true;
            var riding = player.steed;
            if (riding != null)
            {
                riding.walkStaminaRate = 0f;
                riding.runStaminaRate = 0f;
            }
            var name = riding != null ? riding.name : "没有坐骑";
            RunManager.Push($"调试：坐骑换成 {name}，体力消耗为 0", Color.cyan);
        }

        public static void GiveCamp() => RunManager.DebugSetCardStacks(CampCards);

        /// <summary>把上一轮没亲手打到的效果各跑一遍，结果写 [review]。只在按下时搜一次。</summary>
        /// <summary>没有狗、隐士、墙、船、骑士时先生成，再测抱走、不倒和船位。</summary>
        public static void ReviewMissing()
        {
            RunManager.DebugSetCardStacks("crown_dog:1,crown_hermit:1");
            Promotions.Refresh(RunManager.Stats);
            var dog = EnsureDog();
            var hermit = EnsurePrefab<Hermit>("hermit");
            var troll = EnsurePrefab<Troll>("troll");
            Promotions.DebugInvokeGrab(dog, troll, hermit);
            GiveStand();
            var wall = EnsurePrefab<Wall>("wall");
            if (wall != null && wall._damageable != null)
            {
                wall._damageable.isDead = false;
                wall._damageable.hitPoints = 1;
                var ok = KingdomEffects.TryUndying(wall, wall._damageable, 5);
                RogueLog.Info($"[review] undying ok={ok} hp={wall._damageable.hitPoints}");
                wall._damageable.hitPoints = 1;
                if (RunManager.Stats != null)
                    RunManager.Stats.NightFortify = true;
                SynergyEffects.DebugRestoreWalls();
            }
            var boat = EnsurePrefab<Boat>("boat");
            GiveSeaRuler();
            RogueLog.Info("[review] boat " + (boat != null ? boat.name : "missing"));
            var knight = EnsurePrefab<Knight>("knight");
            if (knight != null)
                BoardingPriority.DebugRoundtrip();
            RunManager.Push("调试：抱走、城墙、船、骑士已写入 [review]", Color.cyan);
        }

        private static Dog EnsureDog()
        {
            foreach (var dog in GameAccess.FindAll<Dog>(true))
                if (dog != null && dog.gameObject.scene.IsValid())
                    return dog;
            foreach (var spawn in GameAccess.FindAll<DogSpawn>(true))
            {
                if (spawn == null || spawn.dogPrefab == null)
                    continue;
                return Place(spawn.dogPrefab.gameObject, "dog").GetComponent<Dog>();
            }
            return EnsurePrefab<Dog>("dog");
        }

        private static T EnsurePrefab<T>(string label) where T : Component
        {
            foreach (var c in GameAccess.FindAll<T>(true))
                if (c != null && c.gameObject.scene.IsValid())
                    return c;
            foreach (var c in Resources.FindObjectsOfTypeAll<T>())
            {
                if (c == null || c.gameObject.scene.IsValid())
                    continue;
                return Place(c.gameObject, label).GetComponent<T>();
            }
            RogueLog.Info("[review] no " + label);
            return null;
        }

        private static GameObject Place(GameObject prefab, string label)
        {
            var player = GameAccess.MainPlayer();
            var x = player != null ? player.transform.position.x + 3f : 0f;
            var y = player != null ? player.transform.position.y : 0f;
            var go = UnityEngine.Object.Instantiate(prefab, new Vector3(x, y, 0f), Quaternion.identity);
            RogueLog.Info($"[review] spawned {label} {go.name}");
            return go;
        }

        public static void ReviewUntested()
        {
            Try("camp", FusionCards.DebugHomeDistance);
            Try("undying", ReviewUndying);
            Try("elite", () => { GiveElites(); Promotions.DebugRoundtrip(); });
            Try("sea", GiveSeaRuler);
            Try("dawn", KingdomEffects.DebugDawnPayouts);
            Try("armor", HarvestBond.DebugArmorRolls);
            Try("killcoin", DamageHooks.DebugKillCap);
            Try("rules", ReviewRules);
            Try("veteran", BoardingPriority.DebugRoundtrip);
            Try("steed", FastMount);
            RunManager.Push("调试：复核已写入日志 [review]", Color.cyan);
        }

        private static void Try(string name, Action act)
        {
            try { act(); }
            catch (Exception ex) { RogueLog.Warn($"[review] {name} " + ex.Message); }
        }

        private static void ReviewUndying()
        {
            GiveStand();
            Wall wall = null;
            foreach (var w in GameAccess.FindAll<Wall>(true))
                if (w != null && w._damageable != null) { wall = w; break; }
            if (wall == null)
            {
                RogueLog.Info("[review] undying no wall");
                return;
            }
            var d = wall._damageable;
            d.isDead = false;
            d.hitPoints = 1;
            var ok = KingdomEffects.TryUndying(wall, d, 5);
            RogueLog.Info($"[review] undying ok={ok} hp={d.hitPoints} name={wall.name}");
            d.hitPoints = 1;
            if (RunManager.Stats != null)
                RunManager.Stats.NightFortify = true;
            SynergyEffects.DebugRestoreWalls();
        }

        private static void ReviewRules()
        {
            var run = RunManager.Run;
            if (run == null)
            {
                RogueLog.Info("[review] rules no run");
                return;
            }
            var fortify = UpgradeCatalog.Get("build_fortify");
            var advisor = UpgradeCatalog.Get("eco_advisor");
            var sea = UpgradeCatalog.Get("voy_searoute");
            var savedDawn = run.DawnCount;
            run.DawnCount = 0;
            var hidden = fortify != null && !CardRules.IsAvailable(fortify, run.Picks);
            run.DawnCount = savedDawn;
            var picks = new System.Collections.Generic.Dictionary<string, int>(run.Picks);
            picks["eco_advisor"] = 1;
            picks["voy_searoute"] = 0;
            var seaBlocked = sea != null && !CardRules.IsAvailable(sea, picks);
            picks["eco_advisor"] = 0;
            picks["voy_searoute"] = 1;
            var advisorBlocked = advisor != null && !CardRules.IsAvailable(advisor, picks);
            RogueLog.Info($"[review] fortify hidden on day0={hidden} dawnNow={run.DawnCount} seaBlocked={seaBlocked} advisorBlocked={advisorBlocked}");
        }

        public static void ClearFusion() => RunManager.DebugSetCardStacks(ClearFusionCards);

        /// <summary>把商路或顾问设上，并排一次正式抽卡。选项张数写进 [offer] OPEN。</summary>
        /// <summary>按冻结的 T1–T12 把能当场判定的正式逻辑跑一遍，结果写进 [tN]。</summary>
        public static void RunKingTable()
        {
            var blood = UpgradeCatalog.Get("king_bloodlord");
            var night = UpgradeCatalog.Get("king_nightless");
            RogueLog.Info($"[t1] bloodlord={(blood == null ? "absent" : "PRESENT")} nightlessRequires={(night == null ? "missing" : night.Requires ?? "none")}");
            var plenty = UpgradeCatalog.Get("fus_plenty");
            var sea = UpgradeCatalog.Get("king_searuler");
            RogueLog.Info($"[t4] plenty={(plenty == null ? "absent" : "PRESENT")} searuler={(sea == null ? "missing" : sea.Desc(1))}");
            var empty = new System.Collections.Generic.Dictionary<string, int>();
            RogueLog.Info("[t5] " + CardRules.FusionDraftLine(empty, 0, true, null));
            var two = new System.Collections.Generic.Dictionary<string, int> { ["king_roundtable"] = 1, ["king_architect"] = 1 };
            RogueLog.Info("[t5] " + CardRules.FusionDraftLine(two, 0, true, null));
            var owned = new System.Collections.Generic.Dictionary<string, int>(two) { ["fk_stand"] = 1 };
            RogueLog.Info("[t5] " + CardRules.FusionDraftLine(owned, 0, true, null));
            if (!RunManager.HasRun)
            {
                RogueLog.Info("[t2] no run");
                return;
            }
            RunManager.DebugSetCardStacks("king_architect:1,king_eternal:1");
            StatApplier.RefreshNow();
            var wall = EnsurePrefab<Wall>("wall");
            var wallHp = wall != null && wall._damageable != null ? wall._damageable.initialHitPoints : -1;
            RogueLog.Info($"[t3] wall={(wall != null ? wall.name : "none")} maxHp={wallHp} lifeMult={RunManager.Stats.WallLifeMult:0.##}");
            RunManager.DebugSetCardStacks("king_roundtable:1,king_excalibur:1");
            StatApplier.RefreshNow();
            Knight knight = null;
            foreach (var k in GameAccess.FindAll<Knight>())
                if (k != null) { knight = k; break; }
            if (knight == null)
                knight = EnsurePrefab<Knight>("knight");
            var purse = knight != null && knight.Wallet != null ? knight.Wallet.TotalCapacity : -1;
            RogueLog.Info($"[t2] knight={(knight != null ? knight.name : "none")} purse={purse} lifeMult={RunManager.Stats.KnightLifeMult:0.##}");
            RunManager.DebugSetCardStacks("fk_stand:1,king_roundtable:1,king_architect:1,king_arsenal:1");
            if (wall != null && wall._damageable != null)
            {
                wall._damageable.hitPoints = 1;
                var first = KingdomEffects.TryUndying(wall, wall._damageable, 5);
                var hp1 = wall._damageable.hitPoints;
                wall._damageable.hitPoints = 1;
                var second = KingdomEffects.TryUndying(wall, wall._damageable, 5);
                RogueLog.Info($"[t8] wall first={first} hp={hp1} second={second} hpNow={wall._damageable.hitPoints}");
                KingdomEffects.OnDawn(RunManager.Run, RunManager.Stats, false);
                wall._damageable.hitPoints = 1;
                var next = KingdomEffects.TryUndying(wall, wall._damageable, 5);
                RogueLog.Info($"[t8] wall after dawn={next} hp={wall._damageable.hitPoints}");
            }
            if (knight != null && knight.Wallet != null)
            {
                var d = knight.GetComponent<Damageable>();
                if (d != null)
                {
                    knight.Wallet.SetCurrency(CurrencyType.Coins, 1);
                    var k1 = KingdomEffects.TryUndyingKnight(d, 5);
                    var coins = knight.Wallet.Coins;
                    knight.Wallet.SetCurrency(CurrencyType.Coins, 1);
                    var k2 = KingdomEffects.TryUndyingKnight(d, 5);
                    RogueLog.Info($"[t8] knight first={k1} coins={coins} second={k2}");
                    KingdomEffects.OnDawn(RunManager.Run, RunManager.Stats, false);
                    knight.Wallet.SetCurrency(CurrencyType.Coins, 1);
                    var k3 = KingdomEffects.TryUndyingKnight(d, 5);
                    RogueLog.Info($"[t8] knight after dawn={k3} coins={knight.Wallet.Coins}");
                }
            }
            RunManager.DebugSetCardStacks("knight_charge:1");
            StatApplier.RefreshNow();
            Archer inSquad = null;
            Archer free = null;
            foreach (var a in GameAccess.FindAll<Archer>())
            {
                if (a == null)
                    continue;
                var has = false;
                try { has = a.HasKnight() && a._knight != null; } catch { has = false; }
                if (has && inSquad == null) inSquad = a;
                if (!has && free == null) free = a;
            }
            RogueLog.Info($"[t10] squad={(inSquad != null ? inSquad.walkSpeed.ToString("0.00") : "none")} free={(free != null ? free.walkSpeed.ToString("0.00") : "none")} movePct={RunManager.Stats.SquadMovePct:0.##}");
            var knights = GameAccess.FindAll<Knight>();
            Knight coin = null;
            Knight iron = null;
            Knight vet = null;
            if (knights != null)
            {
                foreach (var k in knights)
                {
                    if (k == null)
                        continue;
                    if (coin == null) coin = k;
                    else if (iron == null) iron = k;
                    else if (vet == null) { vet = k; break; }
                }
            }
            if (coin != null) HarvestBond.MarkForProbe(coin, 2, false);
            if (iron != null) HarvestBond.MarkForProbe(iron, 0, true);
            if (vet != null) { HarvestBond.MarkForProbe(vet, 0, false); BoardingPriority.DebugRoundtrip(); }
            EnsurePrefab<Boat>("boat");
            BoardingPriority.DebugRing();
            RogueLog.Info("[t11] ring requested");
            RunManager.DebugSetCardStacks(CampCards);
            FusionCards.DebugHomeDistance();
            RogueLog.Info("[t9] camp distance invoked");
            RunManager.Push("调试：T1–T12 能跑的已写入 [t1] 到 [t11]", Color.cyan);
        }

        public static void DraftSea() => DraftCheck("voy_searoute:1,eco_advisor:0", "商路");

        public static void DraftAdvisor() => DraftCheck("eco_advisor:1,voy_searoute:0", "顾问");

        public static void DraftBoth() => DraftCheck("eco_advisor:1,voy_searoute:1", "两张");

        private static void DraftCheck(string csv, string name)
        {
            RunManager.DebugSetCardStacks(csv);
            if (!RunManager.HasRun || RunManager.Stats == null)
                return;
            RogueLog.Info($"[review] {name} choiceCount={RunManager.ChoiceCount} sea={RunManager.Stats.SeaRoute} advisor={RunManager.Stats.ExtraDraftChoices}");
            RunManager.DebugGrantDraft();
            RunManager.Push($"调试：{name}抽卡，应有 {RunManager.ChoiceCount} 张", Color.cyan);
        }

        private static int _paidStep;

        /// <summary>按下循环三态：弓手钱袋、只有国库、三处都空。不改君主主钱袋。只在按下时搜一次弓手。</summary>
        public static void PrepPaidPockets()
        {
            if (!RunManager.HasRun || RunManager.Stats == null)
                return;
            RunManager.DebugSetCardStacks("fk_paid:1,fk_double:0");
            var run = RunManager.Run;
            var main = GameAccess.MainPlayer();
            var before = GameAccess.Coins(main);
            var archers = GameAccess.FindAll<Archer>();
            if (archers != null)
            {
                foreach (var a in archers)
                {
                    if (a == null || a.Wallet == null)
                        continue;
                    try { a.Wallet.SetCurrency(CurrencyType.Coins, 0); }
                    catch { /* 个别弓手没有可写的钱袋 */ }
                }
            }
            if (run != null)
            {
                run.SpareCoins = 0;
                run.SpareFrom0 = 0;
                run.SpareFrom1 = 0;
            }
            var bal = TreasuryBank.Balance;
            if (bal > 0)
                TreasuryBank.TrySpend(bal);
            _paidStep = _paidStep % 3 + 1;
            var pocket = "broke";
            if (_paidStep == 1)
            {
                var given = 0;
                if (archers != null)
                {
                    foreach (var a in archers)
                    {
                        if (a == null || a.Wallet == null)
                            continue;
                        try
                        {
                            a.Wallet.SetCurrency(CurrencyType.Coins, 2);
                            given++;
                        }
                        catch { /* 跳过写不进去的钱袋 */ }
                    }
                }
                pocket = "archer";
                RogueLog.Info($"[t7] set pocket=archer wallets={given}");
            }
            else if (_paidStep == 2)
            {
                TreasuryBank.AddInterest(12);
                pocket = "treasury";
                RogueLog.Info($"[t7] set pocket=treasury balance={TreasuryBank.Balance}");
            }
            else
                RogueLog.Info("[t7] set pocket=broke");
            var after = GameAccess.Coins(main);
            RogueLog.Info($"[t7] main {before}->{after} spare={(run != null ? run.SpareCoins : -1)} treasury={TreasuryBank.Balance}");
            RunManager.Push($"调试：金矢口袋 {pocket}，主钱袋 {before}->{after}", Color.cyan);
        }

        public static void ApplyConfiguredStacks()
        {
            Plugin.Cfg?.Reload();
            RunManager.DebugSetCardStacks(Plugin.SetCardStacks?.Value);
        }

        public static void AddCoins(int n)
        {
            GameAccess.GiveCoins(GameAccess.MainPlayer(), n);
            RogueLog.Info("Debug: +" + n + " coins");
            RunManager.Push("调试：+" + n + " 金币", Color.cyan);
        }

        /// <summary>验收用：把 1P 主钱袋设成指定枚数。丢币会被立刻捡回，用来造金币士气的 10 枚前置。</summary>
        public static void SetMainCoins(int n)
        {
            var p = GameAccess.MainPlayer();
            if (p == null)
                return;
            n = Math.Max(0, n);
            var before = GameAccess.Coins(p);
            if (before > n)
                GameAccess.TakeCoins(p, before - n);
            else if (before < n)
                GameAccess.GiveCoins(p, n - before);
            var after = GameAccess.Coins(p);
            RogueLog.Info($"Debug: set main coins {before} -> {after}");
            RunManager.Push($"调试：主钱袋 {after} 金币", Color.cyan);
        }

        /// <summary>Ctrl+Alt+Shift+F8。只给 2P 主钱袋加金币，用来测双人金币士气。调试 +50 只给 1P。</summary>
        public static void AddSecondPlayerCoins(int n)
        {
            Player second = null;
            foreach (var p in GameAccess.ActivePlayers())
            {
                if (p != null && p != GameAccess.MainPlayer())
                {
                    second = p;
                    break;
                }
            }
            if (second == null)
            {
                RogueLog.Info("Debug: no second player for coins");
                RunManager.Push("调试：没有 2P", Color.cyan);
                return;
            }
            var before = GameAccess.Coins(second);
            GameAccess.GiveCoins(second, n);
            var after = GameAccess.Coins(second);
            RogueLog.Info($"Debug: +{n} coins to 2P {before} -> {after}");
            RunManager.Push($"调试：2P +{n} 金币", Color.cyan);
        }

        public static void AddGems(int n)
        {
            GameAccess.GiveCoins(GameAccess.MainPlayer(), n, CurrencyType.Gems);
            RogueLog.Info("Debug: +" + n + " gems");
            RunManager.Push("调试：+" + n + " 宝石", new Color(0.6f, 1f, 0.9f));
        }

        public static void EmptyPurse()
        {
            var p = GameAccess.MainPlayer();
            var taken = p == null ? 0 : GameAccess.TakeCoins(p, GameAccess.Coins(p));
            RogueLog.Info($"Debug: emptied purse ({taken} coins)");
            RunManager.Push($"调试：清空钱袋（{taken} 金币）", Color.cyan);
        }

        public static void SpawnArcher()
        {
            UnitSpawner.SpawnNearPlayer("Archer", 1);
            RunManager.Push("调试：生成 1 名弓箭手", Color.cyan);
        }

        public static void SpawnFarmer()
        {
            UnitSpawner.SpawnNearPlayer("Farmer", 1);
            RogueLog.Info("Debug: spawned 1 farmer near the monarch (peasant promoted to Farmer)");
            RunManager.Push("调试：在君主身边生成 1 名农民（需要农舍才会开垦农田）", Color.cyan);
        }

        public static void PlaceBrazier()
        {
            StructureManager.PlaceAtPlayer(StructureKind.Brazier);
            RunManager.Push("调试：在君主脚下建造了烽火台（夜间灼烧附近敌人）", Color.cyan);
        }

        /// <summary>One search of in-progress construction, only because a button or Ctrl+Shift+F10 was pressed.</summary>
        public static void CompleteConstruction()
        {
            var n = 0;
            var found = 0;
            foreach (var b in GameAccess.FindAll<ConstructionBuildingComponent>(includeInactive: true))
            {
                if (b == null)
                    continue;
                found++;
                if (b._currentBuildPoints >= b._buildPoints)
                    continue;
                try { b.ForceComplete(); n++; }
                catch (System.Exception ex) { RogueLog.Warn("ForceComplete: " + ex.Message); }
            }
            RogueLog.Info($"Debug: completed {n} scaffoldings (found {found} construction components)");
            RunManager.Push($"调试：瞬间完成 {n} 处建造", Color.cyan);
        }

        /// <summary>One search of walls, only because a button or Shift+F10 was pressed. Dead walls are left alone.</summary>
        public static void WallsToOneHp()
        {
            var n = 0;
            foreach (var w in GameAccess.FindWalls())
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead)
                    continue;
                d.hitPoints = 1;
                n++;
            }
            RogueLog.Info($"Debug: {n} walls set to 1 hp");
            RunManager.Push($"调试：{n} 座城墙血量设为 1", Color.cyan);
        }

        /// <summary>One search of walls, only because Ctrl+Alt+F10 or the debug button was pressed. Peaceful nights spawn no enemies, so this is how a wall is destroyed for the eternal-wall check.</summary>
        public static void DestroyNearestWall()
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var px = player.transform.position.x;
            Wall best = null;
            var bestDist = float.MaxValue;
            foreach (var w in GameAccess.FindWalls())
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead)
                    continue;
                var dist = Mathf.Abs(w.transform.position.x - px);
                if (dist < bestDist)
                {
                    best = w;
                    bestDist = dist;
                }
            }
            if (best == null || best._damageable == null)
            {
                RogueLog.Info("Debug: no living wall to destroy");
                RunManager.Push("调试：附近没有可拆的城墙", Color.cyan);
                return;
            }
            var name = best.name;
            var x = best.transform.position.x;
            var hp = best._damageable.hitPoints;
            try { best._damageable.ReceiveDamage(hp + 50, player.gameObject, DamageSource.Troll); }
            catch (System.Exception ex) { RogueLog.Warn("DestroyNearestWall: " + ex.Message); }
            var dead = best._damageable != null && best._damageable.isDead;
            RogueLog.Info($"Debug: destroy wall {name}@{x:F0} hpWas={hp} dead={dead} intact={(best != null && best.isIntact)}");
            RunManager.Push(dead ? $"调试：拆掉城墙 {name}" : $"调试：城墙 {name} 没有拆掉", Color.cyan);
        }

        /// <summary>Ctrl+Alt+F11。对最近一座还活着的传送门走正式受伤死亡，让传送门计数走 DamageHooks。</summary>
        public static void DestroyNearestPortal()
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var px = player.transform.position.x;
            Portal best = null;
            var bestDist = float.MaxValue;
            foreach (var portal in GameAccess.FindAll<Portal>(true))
            {
                if (portal == null)
                    continue;
                var d = portal.GetComponent<Damageable>() ?? portal.GetComponentInChildren<Damageable>();
                if (d == null || d.isDead)
                    continue;
                if (portal.state == Portal.State.Destroyed)
                    continue;
                var dist = Mathf.Abs(portal.transform.position.x - px);
                RogueLog.Info($"[portal] live {portal.name} type={portal.type} x={portal.transform.position.x:F0} hp={d.hitPoints}");
                if (dist < bestDist)
                {
                    best = portal;
                    bestDist = dist;
                }
            }
            if (best == null)
            {
                RogueLog.Info("Debug: no living portal to destroy");
                RunManager.Push("调试：附近没有可拆的传送门", Color.cyan);
                return;
            }
            var dmg = best.GetComponent<Damageable>() ?? best.GetComponentInChildren<Damageable>();
            var name = best.name;
            var x = best.transform.position.x;
            var hp = dmg != null ? dmg.hitPoints : -1;
            try
            {
                if (dmg != null)
                    dmg.ReceiveDamage(hp + 50, player.gameObject, DamageSource.Knight);
            }
            catch (System.Exception ex) { RogueLog.Warn("DestroyNearestPortal: " + ex.Message); }
            var dead = dmg != null && dmg.isDead;
            if (!dead)
            {
                try { best.SetDestroyed(); }
                catch (System.Exception ex) { RogueLog.Warn("DestroyNearestPortal SetDestroyed: " + ex.Message); }
                DraftTriggers.OnPortalKilled(best.gameObject, ignoreGrace: true);
                dead = true;
            }
            RogueLog.Info($"Debug: destroy portal {name}@{x:F0} type={best.type} hpWas={hp} dead={dead} count={PortalTally.Count}");
            RunManager.Push($"调试：拆掉传送门 {name}", Color.cyan);
        }

        /// <summary>One search of upgrade spots within 6 tiles, only because a button or Ctrl+Shift+F11 was pressed.</summary>
        public static void ForceUpgradeNearest()
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var px = player.transform.position.x;
            PayableUpgrade best = null;
            var bestDist = 6f;
            foreach (var u in GameAccess.FindAll<PayableUpgrade>())
            {
                if (u == null || !u.HasUpgrade())
                    continue;
                var dist = Mathf.Abs(u.transform.position.x - px);
                if (dist < bestDist)
                {
                    best = u;
                    bestDist = dist;
                }
            }
            if (best == null)
            {
                RunManager.Push("调试：君主 6 格内没有可升级的建筑", Color.cyan);
                return;
            }
            var name = best.name;
            var bx = best.transform.position.x;
            Player prevPayer = null;
            try
            {
                prevPayer = best.interactingPlayer;
                if (prevPayer == null)
                    best.interactingPlayer = player;
            }
            catch { }
            try { best.UpgradeNow(); }
            catch (System.Exception ex)
            {
                bool gone;
                try { gone = best == null || !best.gameObject.activeInHierarchy || !best.HasUpgrade(); }
                catch { gone = true; }
                RogueLog.Warn($"UpgradeNow {name}@{bx:F1}: {ex.GetType().Name}: {ex.Message} (upgrade {(gone ? "still happened" : "did not happen")})");
                if (!gone)
                {
                    RunManager.Push($"调试：强制升级 {name} 失败（见日志）", Color.cyan);
                    return;
                }
            }
            try
            {
                if (best != null && prevPayer == null)
                    best.interactingPlayer = null;
            }
            catch { }
            RogueLog.Info($"Debug: force-upgraded {name} at x={bx:F1}");
            RunManager.Push($"调试：强制升级 {name}", Color.cyan);
        }

        public static void Teleport()
        {
            Plugin.Cfg?.Reload();
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            var x = Plugin.TeleportX.Value;
            var pos = player.transform.position;
            player.transform.position = new Vector3(x, pos.y, pos.z);
            RogueLog.Info($"Debug: teleported king {pos.x:F1} -> {x:F1}");
            RunManager.Push($"调试：传送到 x={x:F0}", Color.cyan);
        }

        public static void Enemies(bool redMoon)
        {
            try
            {
                var enemies = GameAccess.Mgr?.enemies;
                if (enemies == null)
                    return;
                if (redMoon)
                {
                    enemies.RecvRedMoonStart();
                    RunManager.Push("调试：强制开启血月", Color.cyan);
                }
                else
                {
                    var waves = Resources.FindObjectsOfTypeAll<Wave>();
                    Wave pick = null;
                    foreach (var w in waves)
                    {
                        if (w.type != WaveType.Regular)
                            continue;
                        if (pick == null || w.name == "Regular")
                            pick = w;
                    }
                    if (pick != null)
                    {
                        enemies.SpawnWaveImmediate(pick);
                        RunManager.Push($"调试：刷出一波敌人（{pick.name}）", Color.cyan);
                    }
                    else
                    {
                        enemies.SpawnRetaliation();
                        RunManager.Push("调试：没有找到普通波次，尝试反击波", Color.cyan);
                    }
                }
                RogueLog.Info($"Debug enemies redMoon={redMoon}");
            }
            catch (System.Exception ex)
            {
                RogueLog.Warn("Debug enemies failed: " + ex.Message);
            }
        }

        public static void ResetRun()
        {
            StructureManager.ResetForRunEnd();
            RunManager.ResetRunManually();
        }
    }
}
