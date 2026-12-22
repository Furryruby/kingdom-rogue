using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Rolls every hit at <c>Damageable.ReceiveDamage</c> (K6): double-damage / halve chances for the kingdom's hits, block / double chances for hits on the kingdom.</summary>
    internal static class DamageHooks
    {
        private const DamageSource EnemySources =
            DamageSource.Troll | DamageSource.Ogre | DamageSource.Stealer | DamageSource.Crusher |
            DamageSource.GreedProjectile | DamageSource.BoulderEnemy | DamageSource.SerpentAttack;

        private const DamageSource SiegeSources = DamageSource.Bolt | DamageSource.Pike | DamageSource.BoulderFriendly;

        // The 3-argument overload may forward to the 4-argument one; only the outermost call is scaled.
        private static int _depth;
        private static IntPtr _lastKill;
        private static int _lastKillFrame = -1;

        /// <summary>Guards against a stuck depth counter if the original method ever throws.</summary>
        public static void EndFrame() => _depth = 0;

        /// <summary>Alt+Shift+F11。打开血月，对一名骑士打 14 点巨魔伤害，看血月甲胄有没有收成约 71%。</summary>
        public static void DebugBloodMail()
        {
            if (!RunManager.HasRun)
                return;
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("season_now"))
            {
                Seasons.DebugWalk();
                DifficultyHooks.DebugCrownGates();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("rules_now"))
            {
                ShopStock.DebugRaise();
                DifficultyHooks.DebugHpAll();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("norse_dlc"))
            {
                SynergyEffects.DebugEnlistExisting();
                DifficultyHooks.DebugCaveSpawns();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("worker_pay"))
            {
                Promotions.DebugWorkerPay();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("page_aura"))
            {
                StatApplier.DebugPage();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("dog_walk"))
            {
                Promotions.DebugDogWalk();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("quarry_pack"))
            {
                HuntEffects.DebugQuarryPack();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("stale_hold"))
            {
                RunManager.DebugHoldWindow();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("spare_land"))
            {
                VoyageEffects.DebugClearSpare();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("gift_pool"))
            {
                CardRules.DebugGiftPool();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("cave_music"))
            {
                DraftTriggers.DebugDestroyCave();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("tech_pool"))
            {
                CardRules.DebugTechPool();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("elite_land"))
            {
                Promotions.DebugOtherLand();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("guard_respawn"))
            {
                BondEffects.DebugGuardRespawn();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("interest_pending"))
            {
                DebugInterestPending();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("abandon_guard"))
            {
                RunManager.DebugAbandonWithGuardQueue();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("cleanup_neg"))
            {
                NegativeEffects.DebugRevokeDown("R1", 0);
                NegativeEffects.DebugRevokeDown("R10", 0);
                RunManager.SaveNow();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("harvest_lumber"))
            {
                DebugLumberAndEntity();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("portal_guard"))
            {
                PortalGuard.DebugWave();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("fusion_pity"))
            {
                RunManager.DebugFusionPity();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("struct_banner"))
            {
                DebugBannerBatch();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("blood_sacrifice"))
            {
                DebugSacrifice();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("fus_sappers"))
            {
                DebugWorkCap();
                return;
            }
            if ((Plugin.SetCardStacks?.Value ?? "").Contains("voy_veterans"))
            {
                DebugVeteranCap();
                return;
            }
            if (RunManager.Stats.HuntDrive)
            {
                HitDebugDrive();
                return;
            }
            if (!RunManager.IsRedMoon)
            {
                try { GameAccess.Mgr?.enemies?.RecvRedMoonStart(); }
                catch (Exception ex) { RogueLog.Warn("[mail] red moon: " + ex.Message); }
                RogueLog.Info("[mail] red moon requested, hit on the next press");
                return;
            }
            if (RunManager.Stats.BloodRampart)
            {
                HitDebugWall();
                return;
            }
            Knight knight = null;
            Damageable d = null;
            var bestHp = -1;
            foreach (var k in GameAccess.FindAll<Knight>())
            {
                if (k == null)
                    continue;
                var hp = k.GetComponent<Damageable>();
                if (hp == null || hp.hitPoints <= bestHp)
                    continue;
                bestHp = hp.hitPoints;
                knight = k;
                d = hp;
            }
            if (d == null)
            {
                RogueLog.Info("[mail] no knight");
                return;
            }
            if (d.hitPoints < 20)
                d.hitPoints = 20;
            const int amount = 14;
            var src = new GameObject("mail-test");
            try
            {
                for (var i = 0; i < 8; i++)
                {
                    var before = d.hitPoints;
                    d.ReceiveDamage(amount, src, DamageSource.Troll);
                    if (d.hitPoints < before)
                    {
                        RogueLog.Info($"[mail] dealt {amount} redMoon={RunManager.IsRedMoon} mail={RunManager.Stats.BloodMail} hp {before}->{d.hitPoints} knight={knight.name}");
                        return;
                    }
                }
                RogueLog.Info($"[mail] all 8 hits blocked redMoon={RunManager.IsRedMoon} mail={RunManager.Stats.BloodMail}");
            }
            finally
            {
                UnityEngine.Object.Destroy(src);
            }
        }

        /// <summary>没有银行家时利息记到待转入；银行家出现后再转入。测完把账和卡放回去。</summary>
        private static void DebugInterestPending()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("eco_interest", out var old);
            var pending0 = run.TreasuryPending;
            var booked = pending0;
            Banker spawned = null;
            try
            {
                SetPick("eco_interest", 1);
                RunManager.RebuildStats();
                TreasuryBank.DebugIgnoreBanker = true;
                TreasuryBank.Forget();
                EconomyEffects.OnDawn(run, RunManager.Stats);
                booked = run.TreasuryPending;
                RogueLog.Info($"[bank] booked without banker pending {pending0}->{booked}");
                TreasuryBank.DebugIgnoreBanker = false;
                TreasuryBank.Forget();
                if (GameAccess.FindAll<Banker>(true).Length == 0)
                {
                    foreach (var b in Resources.FindObjectsOfTypeAll<Banker>())
                    {
                        if (b == null || b.gameObject.scene.IsValid())
                            continue;
                        var go = UnityEngine.Object.Instantiate(b.gameObject, Vector3.zero, Quaternion.identity);
                        spawned = go.GetComponent<Banker>();
                        RogueLog.Info("[bank] spawned " + go.name);
                        break;
                    }
                }
                TreasuryBank.DebugFlushPending();
                RogueLog.Info("[bank] after banker " + TreasuryBank.Dump());
            }
            finally
            {
                TreasuryBank.DebugIgnoreBanker = false;
                var added = booked - pending0;
                run.TreasuryPending = pending0;
                if (spawned == null && added > 0)
                    TreasuryBank.DebugRevertDeposit(added);
                if (spawned != null)
                    UnityEngine.Object.Destroy(spawned.gameObject);
                TreasuryBank.Forget();
                if (had)
                    SetPick("eco_interest", old);
                else
                    ClearPick("eco_interest");
                RunManager.RebuildStats();
                RunManager.SaveNow();
            }
        }

        /// <summary>伐木砍三棵树，再在夜里击杀三只小怪，看金币是不是落在怪身上。</summary>
        private static void DebugLumberAndEntity()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("harvest_lumber", out var old);
            var wasNight = RunManager.IsNight;
            var wasRed = RunManager.IsRedMoon;
            try
            {
                SetPick("harvest_lumber", 2);
                RunManager.RebuildStats();
                HarvestEffects.DebugChop(3);
                RunManager.DebugForcePhase(true, false);
                RunManager.Stats.NightKillCoinChance = 1f;
                var x = 0f;
                if (!KingdomEffects.InsideWalls(x))
                    x = GameAccess.MainPlayer() != null ? GameAccess.MainPlayer().transform.position.x : 0f;
                RogueLog.Info($"[entity] inside={KingdomEffects.InsideWalls(x)} x={x:0}");
                for (var i = 0; i < 3; i++)
                {
                    Enemy enemy = null;
                    try
                    {
                        var bp = new EnemyBlueprint(EnemyType.TrollWeak, 0);
                        enemy = bp.Instantiate(new Vector3(x, 0f, 0f), null);
                        var d = enemy != null ? enemy.Damageable ?? enemy.GetComponent<Damageable>() : null;
                        if (d != null)
                        {
                            d.hitPoints = Math.Max(1, d.hitPoints);
                            d.ReceiveDamage(d.hitPoints + 5, null, DamageSource.Arrow);
                        }
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[entity] " + ex.Message);
                    }
                    finally
                    {
                        if (enemy != null)
                            UnityEngine.Object.Destroy(enemy.gameObject);
                    }
                }
            }
            finally
            {
                RunManager.DebugForcePhase(wasNight, wasRed);
                if (had)
                    SetPick("harvest_lumber", old);
                else
                    ClearPick("harvest_lumber");
                RunManager.RebuildStats();
            }
        }

        /// <summary>战旗、草叉、猎手之眼、血月狂热、嗜血契约、千仓万箱、齐射。测完把卡和生成物放回去。</summary>
        private static void DebugBannerBatch()
        {
            TryBatch("banner", DebugBannerAura);
            TryBatch("fork", DebugPitchfork);
            TryBatch("eye", DebugHunterEye);
            TryBatch("frenzy", DebugFrenzy);
            TryBatch("pact", DebugPact);
            TryBatch("granary", DebugGranary);
            TryBatch("volley", DebugVolley);
        }

        private static void TryBatch(string name, Action act)
        {
            try { act(); }
            catch (Exception ex) { RogueLog.Warn($"[batch] {name} " + ex); }
        }

        private static Critter EnsurePrey(string tag)
        {
            foreach (var c in GameAccess.FindAll<Critter>())
                if (c != null)
                    return c;
            foreach (var c in Resources.FindObjectsOfTypeAll<Critter>())
            {
                if (c == null || c.gameObject.scene.IsValid())
                    continue;
                var go = UnityEngine.Object.Instantiate(c.gameObject, new Vector3(0f, 0f, 0f), Quaternion.identity);
                RogueLog.Info($"[{tag}] spawned " + go.name);
                return go.GetComponent<Critter>();
            }
            return null;
        }

        private static float HitBonus(Damageable hp, GameObject attacker, DamageSource source)
        {
            if (hp != null && hp.useHitPoints)
                hp.hitPoints = 40;
            hp?.ReceiveDamage(2, attacker, source);
            return LastBonus;
        }

        private static void DebugBannerAura()
        {
            var prey = EnsurePrey("banner");
            var hp = prey != null ? prey.GetComponent<Damageable>() : null;
            if (hp == null)
            {
                RogueLog.Info("[banner] no prey");
                return;
            }
            var atk = new GameObject("banner-atk");
            atk.transform.position = new Vector3(480f, 0f, 0f);
            StructureRecord one = null;
            StructureRecord two = null;
            try
            {
                var none = HitBonus(hp, atk, DamageSource.Arrow);
                one = StructureManager.DebugPlaceBanner(480f);
                var single = HitBonus(hp, atk, DamageSource.Arrow);
                two = StructureManager.DebugPlaceBanner(482f);
                var both = HitBonus(hp, atk, DamageSource.Arrow);
                RogueLog.Info($"[banner] none={none:0.00} one=+{single - none:0.00} two=+{both - none:0.00} covered={StructureManager.InBannerAura(480f)}");
            }
            finally
            {
                StructureManager.DebugRemoveStructure(one);
                StructureManager.DebugRemoveStructure(two);
                UnityEngine.Object.Destroy(atk);
            }
        }

        private static void DebugPitchfork()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("fus_pitchfork", out var old);
            var spawned = new List<GameObject>();
            try
            {
                var prey = EnsurePrey("fork");
                var hp = prey != null ? prey.GetComponent<Damageable>() : null;
                var atk = new GameObject("fork-atk");
                try
                {
                    StatApplier.RefreshNow();
                    SpawnFarmers(6, spawned);
                    StatApplier.RefreshNow();
                    var few = StatApplier.FarmerCount;
                    ClearPick("fus_pitchfork");
                    RunManager.RebuildStats();
                    var basePike = HitBonus(hp, atk, DamageSource.Pike);
                    var baseArrow = HitBonus(hp, atk, DamageSource.Arrow);
                    SetPick("fus_pitchfork", 1);
                    RunManager.RebuildStats();
                    var fewPike = HitBonus(hp, atk, DamageSource.Pike);
                    var fewArrow = HitBonus(hp, atk, DamageSource.Arrow);
                    SpawnFarmers(18, spawned);
                    StatApplier.RefreshNow();
                    var many = StatApplier.FarmerCount;
                    var manyPike = HitBonus(hp, atk, DamageSource.Pike);
                    RogueLog.Info($"[fork] farmers {few}->{many} pikeFew=+{fewPike - basePike:0.00} arrowFew=+{fewArrow - baseArrow:0.00} pikeMany=+{manyPike - basePike:0.00}");
                }
                finally
                {
                    UnityEngine.Object.Destroy(atk);
                }
            }
            finally
            {
                foreach (var go in spawned)
                    if (go != null)
                        UnityEngine.Object.Destroy(go);
                if (had)
                    SetPick("fus_pitchfork", old);
                else
                    ClearPick("fus_pitchfork");
                RunManager.RebuildStats();
                StatApplier.RefreshNow();
            }
        }

        private static void SpawnFarmers(int want, List<GameObject> spawned)
        {
            if (StatApplier.FarmerCount >= want)
                return;
            Farmer prefab = null;
            foreach (var f in Resources.FindObjectsOfTypeAll<Farmer>())
            {
                if (f != null && !f.gameObject.scene.IsValid())
                {
                    prefab = f;
                    break;
                }
            }
            if (prefab == null)
            {
                RogueLog.Info("[fork] no farmer prefab");
                return;
            }
            var have = StatApplier.FarmerCount;
            while (have < want && spawned.Count < 24)
            {
                var go = UnityEngine.Object.Instantiate(prefab.gameObject, new Vector3(6f + spawned.Count, 0f, 0f), Quaternion.identity);
                spawned.Add(go);
                have++;
            }
        }

        private static void DebugHunterEye()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("fus_huntereye", out var old);
            GameObject enemy = null;
            var atk = new GameObject("eye-atk");
            try
            {
                var prey = EnsurePrey("eye");
                var hp = prey != null ? prey.GetComponent<Damageable>() : null;
                ClearPick("fus_huntereye");
                RunManager.RebuildStats();
                RunManager.Stats.CritChance = 0f;
                HitBonus(hp, atk, DamageSource.Arrow);
                var plain = LastMult;
                SetPick("fus_huntereye", 1);
                RunManager.RebuildStats();
                RunManager.Stats.CritChance = 0f;
                HitBonus(hp, atk, DamageSource.Arrow);
                var wild = LastMult;
                foreach (var t in Resources.FindObjectsOfTypeAll<Troll>())
                {
                    if (t == null || t.gameObject.scene.IsValid())
                        continue;
                    enemy = UnityEngine.Object.Instantiate(t.gameObject, new Vector3(500f, 0f, 0f), Quaternion.identity);
                    break;
                }
                var foe = enemy != null ? enemy.GetComponent<Damageable>() : null;
                if (foe != null && foe.useHitPoints)
                    foe.hitPoints = 40;
                foe?.ReceiveDamage(2, atk, DamageSource.Arrow);
                var other = foe != null ? LastMult : -1f;
                RogueLog.Info($"[eye] wildlife x{plain:0.00}->x{wild:0.00} other=x{other:0.00}");
            }
            finally
            {
                if (enemy != null)
                    UnityEngine.Object.Destroy(enemy);
                UnityEngine.Object.Destroy(atk);
                if (had)
                    SetPick("fus_huntereye", old);
                else
                    ClearPick("fus_huntereye");
                RunManager.RebuildStats();
            }
        }

        private static void DebugFrenzy()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("blood_frenzy", out var old);
            var wasNight = RunManager.IsNight;
            var was = RunManager.IsRedMoon;
            var prey = EnsurePrey("frenzy");
            var hp = prey != null ? prey.GetComponent<Damageable>() : null;
            var atk = new GameObject("frenzy-atk");
            try
            {
                RunManager.DebugForcePhase(true, true);
                ClearPick("blood_frenzy");
                RunManager.RebuildStats();
                var zero = HitBonus(hp, atk, DamageSource.Arrow);
                SetPick("blood_frenzy", 1);
                RunManager.RebuildStats();
                var one = HitBonus(hp, atk, DamageSource.Arrow);
                SetPick("blood_frenzy", 2);
                RunManager.RebuildStats();
                var two = HitBonus(hp, atk, DamageSource.Arrow);
                RogueLog.Info($"[frenzy] zero={zero:0.00} one=+{one - zero:0.00} two=+{two - zero:0.00} stat={RunManager.Stats.RedMoonDamageMult:0.00}");
            }
            finally
            {
                UnityEngine.Object.Destroy(atk);
                if (had)
                    SetPick("blood_frenzy", old);
                else
                    ClearPick("blood_frenzy");
                RunManager.RebuildStats();
                RunManager.DebugForcePhase(wasNight, was);
            }
        }

        private static void DebugPact()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("blood_pact", out var old);
            var survived = run.RedMoonsSurvived;
            var prey = EnsurePrey("pact");
            var hp = prey != null ? prey.GetComponent<Damageable>() : null;
            var atk = new GameObject("pact-atk");
            try
            {
                ClearPick("blood_pact");
                RunManager.RebuildStats();
                var zero = HitBonus(hp, atk, DamageSource.Arrow);
                SetPick("blood_pact", 1);
                RunManager.RebuildStats();
                run.RedMoonsSurvived = 1;
                var one = HitBonus(hp, atk, DamageSource.Arrow);
                run.RedMoonsSurvived = 2;
                var two = HitBonus(hp, atk, DamageSource.Arrow);
                run.RedMoonsSurvived = 4;
                var four = HitBonus(hp, atk, DamageSource.Arrow);
                RogueLog.Info($"[pact] zero={zero:0.00} one=+{one - zero:0.00} two=+{two - zero:0.00} four=+{four - zero:0.00}");
            }
            finally
            {
                UnityEngine.Object.Destroy(atk);
                run.RedMoonsSurvived = survived;
                if (had)
                    SetPick("blood_pact", old);
                else
                    ClearPick("blood_pact");
                RunManager.RebuildStats();
            }
        }

        private static void DebugGranary()
        {
            var run = RunManager.Run;
            var player = GameAccess.MainPlayer();
            var hadG = run.Picks.TryGetValue("king_granary", out var oldG);
            var hadP = run.Picks.TryGetValue("king_population", out var oldP);
            var shards = run.GemShards;
            var loan = run.LoanDawnsLeft;
            var sacrifice = run.SacrificeActive;
            try
            {
                SetPick("king_population", 1);
                SetPick("king_granary", 1);
                RunManager.RebuildStats();
                var flat = RunManager.Stats.FarmFlatDaily;
                ClearPick("king_granary");
                ClearPick("king_population");
                RunManager.RebuildStats();
                RunManager.Stats.FarmFlatDaily = flat;
                var before = GameAccess.Coins(player);
                KingdomEffects.OnDawn(run, RunManager.Stats, false);
                var after = GameAccess.Coins(player);
                RogueLog.Info($"[granary] flat={flat} coins {before}->{after} delta={after - before}");
                var extra = after - before;
                if (extra > 0)
                    GameAccess.TakeCoins(player, extra);
            }
            finally
            {
                run.GemShards = shards;
                run.LoanDawnsLeft = loan;
                run.SacrificeActive = sacrifice;
                if (hadG)
                    SetPick("king_granary", oldG);
                else
                    ClearPick("king_granary");
                if (hadP)
                    SetPick("king_population", oldP);
                else
                    ClearPick("king_population");
                RunManager.RebuildStats();
            }
        }

        private static void DebugVolley()
        {
            var run = RunManager.Run;
            var had = run.Picks.TryGetValue("knight_volley", out var old);
            Archer squad = null;
            Archer free = null;
            Knight borrowed = null;
            var borrowedKnight = false;
            try
            {
                foreach (var a in GameAccess.FindAll<Archer>())
                {
                    if (a == null)
                        continue;
                    var has = false;
                    try { has = a.HasKnight() && a._knight != null; } catch { has = false; }
                    if (has && squad == null)
                        squad = a;
                    else if (!has && free == null)
                        free = a;
                }
                if (squad == null && free != null)
                {
                    foreach (var k in GameAccess.FindAll<Knight>())
                    {
                        if (k != null)
                        {
                            borrowed = k;
                            break;
                        }
                    }
                    if (borrowed != null)
                    {
                        free._knight = borrowed;
                        squad = free;
                        free = null;
                        borrowedKnight = true;
                        foreach (var a in GameAccess.FindAll<Archer>())
                        {
                            if (a != null && a != squad)
                            {
                                free = a;
                                break;
                            }
                        }
                    }
                }
                if (squad == null || free == null)
                {
                    RogueLog.Info($"[volley] squad={(squad != null)} free={(free != null)}");
                    return;
                }
                ClearPick("knight_volley");
                RunManager.RebuildStats();
                StatApplier.RefreshNow();
                var squad0 = squad.shootCooldownTime;
                var free0 = free.shootCooldownTime;
                SetPick("knight_volley", 1);
                RunManager.RebuildStats();
                StatApplier.RefreshNow();
                var squad1 = squad.shootCooldownTime;
                var free1 = free.shootCooldownTime;
                SetPick("knight_volley", 2);
                RunManager.RebuildStats();
                StatApplier.RefreshNow();
                var squad2 = squad.shootCooldownTime;
                var free2 = free.shootCooldownTime;
                RogueLog.Info($"[volley] squad {squad0:0.00}->{squad1:0.00}->{squad2:0.00} free {free0:0.00}->{free1:0.00}->{free2:0.00}");
            }
            finally
            {
                if (borrowedKnight && squad != null)
                    squad._knight = null;
                if (had)
                    SetPick("knight_volley", old);
                else
                    ClearPick("knight_volley");
                RunManager.RebuildStats();
                StatApplier.RefreshNow();
            }
        }

        private static void SetPick(string id, int n)
        {
            var run = RunManager.Run;
            run.Picks[id] = n;
            if (!run.PickOrder.Contains(id))
                run.PickOrder.Add(id);
        }

        private static void ClearPick(string id)
        {
            var run = RunManager.Run;
            run.Picks.Remove(id);
            run.PickOrder.RemoveAll(x => x == id);
        }

        /// <summary>献祭之火开着时，箭的双倍概率应多 25%。测完把开关放回去。</summary>
        private static void DebugSacrifice()
        {
            var run = RunManager.Run;
            Critter prey = null;
            foreach (var c in GameAccess.FindAll<Critter>())
            {
                if (c != null)
                {
                    prey = c;
                    break;
                }
            }
            if (prey == null)
            {
                foreach (var c in Resources.FindObjectsOfTypeAll<Critter>())
                {
                    if (c == null || c.gameObject.scene.IsValid())
                        continue;
                    var go = UnityEngine.Object.Instantiate(c.gameObject, new Vector3(0f, 0f, 0f), Quaternion.identity);
                    prey = go.GetComponent<Critter>();
                    RogueLog.Info("[sac] spawned " + go.name);
                    break;
                }
            }
            if (prey == null)
            {
                RogueLog.Info("[sac] no prey");
                return;
            }
            var hp = prey.GetComponent<Damageable>();
            var attacker = new GameObject("sac-arrow");
            attacker.transform.position = prey.transform.position;
            var was = run.SacrificeActive;
            try
            {
                if (hp != null && hp.useHitPoints)
                    hp.hitPoints = 30;
                run.SacrificeActive = false;
                hp?.ReceiveDamage(2, attacker, DamageSource.Arrow);
                var off = LastBonus;
                if (hp != null && hp.useHitPoints)
                    hp.hitPoints = 30;
                run.SacrificeActive = true;
                hp?.ReceiveDamage(2, attacker, DamageSource.Arrow);
                var on = LastBonus;
                RogueLog.Info($"[sac] off={off:0.00} on={on:0.00} delta={on - off:0.00}");
            }
            finally
            {
                run.SacrificeActive = was;
                UnityEngine.Object.Destroy(attacker);
            }
        }

        /// <summary>工兵营把工时乘 2/3，和老兵工人一起算时，实际工时不低于原版的 70%。测完放回去。</summary>
        private static void DebugWorkCap()
        {
            var run = RunManager.Run;
            run.Veterans ??= new Dictionary<string, int>();
            var oldN = run.Veterans.TryGetValue("Worker", out var n) ? n : 0;
            var had = run.Picks.TryGetValue("fus_sappers", out var oldStacks);
            Worker worker = null;
            foreach (var w in GameAccess.FindAll<Worker>())
            {
                if (w != null)
                {
                    worker = w;
                    break;
                }
            }
            if (worker == null)
            {
                foreach (var w in Resources.FindObjectsOfTypeAll<Worker>())
                {
                    if (w == null || w.gameObject.scene.IsValid())
                        continue;
                    var go = UnityEngine.Object.Instantiate(w.gameObject, new Vector3(0f, 0f, 0f), Quaternion.identity);
                    worker = go.GetComponent<Worker>();
                    RogueLog.Info("[work] spawned " + go.name);
                    break;
                }
            }
            if (worker == null)
            {
                RogueLog.Info("[work] no worker");
                return;
            }
            void Apply(int workers, int sappers)
            {
                run.Veterans["Worker"] = workers;
                if (sappers > 0)
                {
                    run.Picks["fus_sappers"] = sappers;
                    if (!run.PickOrder.Contains("fus_sappers"))
                        run.PickOrder.Add("fus_sappers");
                }
                else
                {
                    run.Picks.Remove("fus_sappers");
                }
                RunManager.RebuildStats();
                StatApplier.RefreshNow();
            }
            Apply(0, 0);
            var plain = worker.workTime;
            var plainMult = RunManager.Stats.WorkerWorkTimeMult;
            Apply(0, 1);
            var sap = worker.workTime;
            var sapMult = RunManager.Stats.WorkerWorkTimeMult;
            Apply(15, 0);
            var vet = worker.workTime;
            var vetMult = RunManager.Stats.WorkerWorkTimeMult;
            RogueLog.Info($"[work] plain={plain:0.00} mult={plainMult:0.00} sappers={sap:0.00} mult={sapMult:0.00} ratio={sap / plain:0.00} veterans15={vet:0.00} mult={vetMult:0.00} ratio={vet / plain:0.00}");
            if (oldN == 0)
                run.Veterans.Remove("Worker");
            else
                run.Veterans["Worker"] = oldN;
            if (had)
                run.Picks["fus_sappers"] = oldStacks;
            else
            {
                run.Picks.Remove("fus_sappers");
                run.PickOrder.RemoveAll(x => x == "fus_sappers");
            }
            RunManager.RebuildStats();
            StatApplier.RefreshNow();
        }

        /// <summary>老兵弓 + 海军弓：2 名老兵弓手加 18%，10 名应被 30% 卡住。测完把人数和卡放回去。</summary>
        private static void DebugVeteranCap()
        {
            var run = RunManager.Run;
            run.Veterans ??= new Dictionary<string, int>();
            var oldN = run.Veterans.TryGetValue("Archer", out var n) ? n : 0;
            var hadV = run.Picks.TryGetValue("voy_veterans", out var oldV);
            var hadN = run.Picks.TryGetValue("fus_navyarcher", out var oldNavy);
            run.Picks["voy_veterans"] = 1;
            run.Picks["fus_navyarcher"] = 1;
            if (!run.PickOrder.Contains("voy_veterans"))
                run.PickOrder.Add("voy_veterans");
            if (!run.PickOrder.Contains("fus_navyarcher"))
                run.PickOrder.Add("fus_navyarcher");
            float Measure(int archers)
            {
                run.Veterans["Archer"] = archers;
                RunManager.RebuildStats();
                return RunManager.Stats.ArrowDamageMult;
            }
            var zero = Measure(0);
            var two = Measure(2);
            var ten = Measure(10);
            RogueLog.Info($"[vet] arrowMult zero={zero:0.00} two={two:0.00} (+{two - zero:0.00}) ten={ten:0.00} (+{ten - zero:0.00}) pct={RunManager.Stats.VeteranArcherPct:0.00}");
            if (oldN == 0)
                run.Veterans.Remove("Archer");
            else
                run.Veterans["Archer"] = oldN;
            if (hadV)
                run.Picks["voy_veterans"] = oldV;
            else
            {
                run.Picks.Remove("voy_veterans");
                run.PickOrder.RemoveAll(x => x == "voy_veterans");
            }
            if (hadN)
                run.Picks["fus_navyarcher"] = oldNavy;
            else
            {
                run.Picks.Remove("fus_navyarcher");
                run.PickOrder.RemoveAll(x => x == "fus_navyarcher");
            }
            RunManager.RebuildStats();
        }

        /// <summary>围猎：同一只猎物，墙内打一箭、墙外打一箭，墙外的双倍概率应多 20%。</summary>
        private static void HitDebugDrive()
        {
            var walls = GameAccess.FindAll<Wall>();
            if (walls == null || walls.Length == 0)
            {
                Wall prefab = null;
                foreach (var w in Resources.FindObjectsOfTypeAll<Wall>())
                {
                    if (w != null && !w.gameObject.scene.IsValid())
                    {
                        prefab = w;
                        break;
                    }
                }
                if (prefab == null)
                {
                    RogueLog.Info("[drive] no wall prefab");
                    return;
                }
                var made = new Wall[2];
                for (var i = 0; i < 2; i++)
                {
                    var x = i == 0 ? -20f : 20f;
                    var go = UnityEngine.Object.Instantiate(prefab.gameObject, new Vector3(x, 0f, 0f), Quaternion.identity);
                    made[i] = go.GetComponent<Wall>();
                }
                walls = made;
                RogueLog.Info("[drive] spawned walls at -20 and 20");
            }
            KingdomEffects.Remember(walls);
            var min = float.MaxValue;
            var max = float.MinValue;
            foreach (var w in walls)
            {
                if (w == null)
                    continue;
                var x = w.transform.position.x;
                if (x < min) min = x;
                if (x > max) max = x;
            }
            Critter prey = null;
            foreach (var c in GameAccess.FindAll<Critter>())
            {
                if (c != null)
                {
                    prey = c;
                    break;
                }
            }
            if (prey == null)
            {
                foreach (var c in Resources.FindObjectsOfTypeAll<Critter>())
                {
                    if (c == null || c.gameObject.scene.IsValid())
                        continue;
                    var go = UnityEngine.Object.Instantiate(c.gameObject, new Vector3(0f, 0f, 0f), Quaternion.identity);
                    prey = go.GetComponent<Critter>();
                    RogueLog.Info("[drive] spawned " + go.name);
                    break;
                }
            }
            if (prey == null)
            {
                RogueLog.Info("[drive] no prey");
                return;
            }
            var hp = prey.GetComponent<Damageable>();
            if (hp != null && hp.useHitPoints)
                hp.hitPoints = 30;
            var inside = new GameObject("drive-in");
            var outside = new GameObject("drive-out");
            inside.transform.position = new Vector3((min + max) * 0.5f, 0f, 0f);
            outside.transform.position = new Vector3(max + 8f, 0f, 0f);
            try
            {
                prey.GetComponent<Damageable>()?.ReceiveDamage(2, inside, DamageSource.Arrow);
                var inBonus = LastBonus;
                if (hp != null && hp.useHitPoints)
                    hp.hitPoints = 30;
                prey.GetComponent<Damageable>()?.ReceiveDamage(2, outside, DamageSource.Arrow);
                var outBonus = LastBonus;
                RogueLog.Info($"[drive] inside={inBonus:0.00} outside={outBonus:0.00} delta={outBonus - inBonus:0.00} walls={KingdomEffects.WallCount} hunt={RunManager.Stats.HuntDrive}");
            }
            finally
            {
                UnityEngine.Object.Destroy(inside);
                UnityEngine.Object.Destroy(outside);
            }
        }

        /// <summary>血月城垣：对最高血的城墙打 16 点，期望收成 12（-25%），打完把血量放回去。</summary>
        private static void HitDebugWall()
        {
            Wall wall = null;
            Damageable d = null;
            var best = -1;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                if (w == null)
                    continue;
                var hp = w._damageable != null ? w._damageable : w.GetComponent<Damageable>();
                if (hp == null || !hp.useHitPoints || hp.isDead || hp.hitPoints <= best)
                    continue;
                best = hp.hitPoints;
                wall = w;
                d = hp;
            }
            if (d == null)
            {
                foreach (var w in Resources.FindObjectsOfTypeAll<Wall>())
                {
                    if (w == null || w.gameObject.scene.IsValid())
                        continue;
                    var go = UnityEngine.Object.Instantiate(w.gameObject, new Vector3(0f, 0f, 0f), Quaternion.identity);
                    wall = go.GetComponent<Wall>();
                    d = wall != null ? (wall._damageable != null ? wall._damageable : wall.GetComponent<Damageable>()) : go.GetComponent<Damageable>();
                    RogueLog.Info("[mail] spawned wall " + go.name);
                    break;
                }
            }
            if (d == null || !d.useHitPoints)
            {
                RogueLog.Info("[mail] no wall");
                return;
            }
            const int amount = 16;
            var original = d.hitPoints;
            d.hitPoints = 40;
            var src = new GameObject("mail-test");
            try
            {
                for (var i = 0; i < 8; i++)
                {
                    d.hitPoints = 40;
                    d.ReceiveDamage(amount, src, DamageSource.Troll);
                    var delta = 40 - d.hitPoints;
                    if (delta > 0)
                    {
                        RogueLog.Info($"[mail] wall {wall.name} L{wall.level} dealt {amount} delta={delta} redMoon={RunManager.IsRedMoon} rampart={RunManager.Stats.BloodRampart}");
                        return;
                    }
                }
                RogueLog.Info($"[mail] wall all 8 hits blocked rampart={RunManager.Stats.BloodRampart}");
            }
            finally
            {
                d.hitPoints = original;
                UnityEngine.Object.Destroy(src);
            }
        }

        internal static int KillCoinCap(RogueStats s)
        {
            if (s == null)
                return 0;
            var coinCap = 0;
            if (s.NightKillCoinChance > 0f)
                coinCap += Mathf.Max(1, Mathf.RoundToInt(s.NightKillCoinChance / 0.1f)) * 4;
            if (s.ArrowKillCoinChance > 0f)
                coinCap += 4;
            if (s.KnightKillCoinChance > 0f)
                coinCap += Mathf.Max(4, Mathf.RoundToInt(s.KnightKillCoinChance * 8f));
            return coinCap;
        }

        /// <summary>把夜袭赏金填到当日上限，确认下一笔会被同一条上限挡住。</summary>
        public static void DebugKillCap()
        {
            var s = RunManager.Stats;
            var run = RunManager.Run;
            if (s == null || run == null)
            {
                RogueLog.Info("[review] kill-coin: no run");
                return;
            }
            s.NightKillCoinChance = Mathf.Max(s.NightKillCoinChance, 0.1f);
            var cap = KillCoinCap(s);
            run.KillCoinDay = run.DawnCount;
            run.KillCoinsToday = cap;
            var blocked = cap > 0 && run.KillCoinsToday >= cap;
            RogueLog.Info($"[review] kill-coin cap={cap} filled={run.KillCoinsToday} nextBlocked={blocked}");
        }

        public static void Patch(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(DamageHooks), nameof(Prefix));
            var postfix = new HarmonyMethod(typeof(DamageHooks), nameof(Postfix));
            var patched = 0;
            foreach (var sig in new[]
                     {
                         new[] { typeof(int), typeof(GameObject), typeof(DamageSource) },
                         new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) },
                     })
            {
                var m = AccessTools.Method(typeof(Damageable), nameof(Damageable.ReceiveDamage), sig);
                if (m == null)
                    continue;
                harmony.Patch(m, prefix: prefix, postfix: postfix);
                patched++;
            }
            if (patched == 0)
                RogueLog.Warn("Damageable.ReceiveDamage not found — combat upgrades disabled");
        }

        private static bool Prefix(Damageable __instance, ref int __0, GameObject __1, DamageSource __2, out bool __state)
        {
            __state = false;
            _depth++;
            var testMult = Plugin.TestArcherDamageMult.Value;
            var active = RunManager.HasRun || !Mathf.Approximately(testMult, 1f);
            if (_depth > 1 || !active || __instance == null || __0 <= 0)
            {
                if (_depth > 1 && RunManager.HasRun && __instance != null && __0 > 0 && IsKingdomTarget(__instance.gameObject))
                    __state = !__instance.isDead;
                return true;
            }

            try
            {
                var victim = __instance.gameObject;
                if (IsKingdomTarget(victim))
                {
                    __state = !__instance.isDead;
                    var before = __0;
                    var arrow = (__2 & DamageSource.Arrow) != 0;
                    var roll = "";
                    if (RunManager.HasRun)
                    {
                        var s = RunManager.Stats;
                        var mods = OutgoingMods(__1, __2, victim);
                        mods.Add(DifficultyManager.TerrainBonus);
                        if (arrow && HuntEffects.IsWildlife(victim))
                        {
                            mods.Add(s.WildlifeDamageMult);
                            mods.Mult *= s.WildlifeDamageX;
                            if (s.WildlifeDamageBonus > 0)
                                __0 += s.WildlifeDamageBonus;
                            // 围猎：人在城墙外打野生动物时，再 +20% 双倍概率。没有城墙不算。
                            if (s.HuntDrive)
                            {
                                var atk = ResolveAttacker(__1);
                                if (atk != null && KingdomEffects.OutsideWalls(atk.transform.position.x))
                                    mods.Bonus += 0.2f;
                            }
                        }
                        __0 = ResolveOutgoing(__0, mods, out roll, out var multiple);
                        BondEffects.OnOutgoingHit(ResolveAttacker(__1), multiple);
                        // 难度管理器: enemies have no editable health, so "more health" = the damage they take is divided (portals use DifficultyData instead).
                        if (victim.GetComponent<Enemy>() != null && !IsPortal(victim) && !HuntEffects.IsWildlife(victim))
                        {
                            var hp = DifficultyManager.EnemyHealthMult;
                            if (hp > 0.01f && !Mathf.Approximately(hp, 1f))
                            {
                                __0 = Scale(__0, 1f / hp);
                                roll += $" hpDiv={hp:0.##}";
                            }
                        }
                        // Fire arrows are rolled once per shot in SynergyEffects and turned into vanilla fire arrows at launch (burning via
                        // Arrow.TryDamage). Only when that is unavailable is the roll made here at hit time: +1 fire damage and ignite.
                        if (arrow && s.FireArrowChance > 0f && SynergyEffects.UseHitFallback(__1) && UnityEngine.Random.value < Mathf.Clamp01(s.FireArrowChance))
                        {
                            __0 += RoundMult(1, s.FireDamageMult);
                            SynergyEffects.IgniteTarget(victim, __1);
                        }
                        // 烈焰弹 (siege bond II): a catapult hit ignites the enemies around the impact.
                        if (s.FlameShot && (__2 & DamageSource.BoulderFriendly) != 0 && MapUnits.Has(UnitKind.Catapult))
                            SynergyEffects.CatapultFlame(victim, __1);
                    }
                    if (arrow)
                        __0 = Scale(__0, testMult);
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[dmg] {victim.name} hp={__instance.hitPoints}/{__instance.initialHitPoints} src={__2} {before}->{__0} {roll} kingDist={_lastKingDist:0.#}");
                    return __0 > 0;
                }

                if (!RunManager.HasRun || !IsHostile(__1, __2))
                    return true;

                if (victim.GetComponent<Player>() != null)
                    return !BlockPlayerHit(victim);

                var wall = victim.GetComponent<Wall>();
                if (wall == null)
                {
                    var x = victim.transform.position.x;
                    if (KingdomEffects.IsProtected(x))
                        return false;
                    if (RunManager.Stats.LoneKing && KingdomEffects.TryLoneKing(x))
                        return false;
                    __state = !__instance.isDead;
                }

                var raw = __0;
                if (ResolveIncoming(ref __0, IncomingMods(victim, wall), out var hitRoll))
                    __0 = 0;
                else if (__0 > 0 && BondEffects.BloodNight)
                {
                    var bs = RunManager.Stats;
                    if (wall != null && bs.BloodRampart)
                        __0 = Math.Max(1, Mathf.RoundToInt(__0 * 0.75f));
                    else if (wall == null && bs.BloodMail)
                        __0 = Math.Max(1, Mathf.RoundToInt(__0 / 1.4f));
                }
                if (Plugin.LogDamage.Value)
                    RogueLog.Info(wall != null
                        ? $"[dmg] wall {wall.name} L{wall.level} hp={__instance.hitPoints} hit {raw}->{__0} {hitRoll}"
                        : $"[dmg] unit {victim.name} hp={__instance.hitPoints} hit {raw}->{__0} src={__2} {hitRoll}");
                if (wall != null)
                {
                    var s = RunManager.Stats;
                    var thorns = (s.WallThorns ? 1 : 0) + s.WallThornBonus;
                    if (thorns > 0)
                        Thorns(__1, victim, thorns);
                    if (s.DailyRevive && KingdomEffects.TryUndying(wall, __instance, __0))
                        return false;
                }
                else
                {
                    var knight = victim.GetComponent<Knight>();
                    if (knight != null)
                    {
                        var s = RunManager.Stats;
                        // 反伤: any melee hit that was not cancelled by protection reflects, even a blocked one.
                        if (s.KnightThorns > 0 && IsMeleeHit(__2))
                            KnightThornsHit(__1, victim);
                        if (s.DailyRevive && KingdomEffects.TryUndyingKnight(__instance, __0))
                            return false;
                    }
                    else if (RunManager.Stats.SquadShare && RunManager.Stats.KnightThorns > 0 && IsMeleeHit(__2) && EliteUnits.IsSquadSpecial(victim))
                    {
                        // 百战之师: the squad specials share half of the knight's thorns.
                        KnightThornsHit(__1, victim, half: true);
                    }
                }
                return __0 > 0;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("DamageHooks.Prefix: " + ex.Message);
                return true;
            }
        }

        private static void Postfix(Damageable __instance, GameObject __1, DamageSource __2, bool __state)
        {
            _depth = Math.Max(0, _depth - 1);
            if (!__state || __instance == null)
                return;
            try
            {
                var go = __instance.gameObject;
                var kingdomTarget = IsKingdomTarget(go);
                if (Plugin.LogDamage.Value && kingdomTarget && _depth == 0)
                    RogueLog.Info($"[dmg] {go.name} after hit hp={__instance.hitPoints} dead={__instance.isDead}");
                if (!__instance.isDead || !RunManager.HasRun)
                    return;
                var ptr = __instance.Pointer;
                if (ptr == _lastKill && Time.frameCount == _lastKillFrame)
                    return;
                _lastKill = ptr;
                _lastKillFrame = Time.frameCount;
                var run = RunManager.Run;
                var s = RunManager.Stats;

                if (kingdomTarget)
                    Promotions.OnDied(go);
                if (!kingdomTarget)
                {
                    if (s.MartyrKnights && go.GetComponent<Knight>() != null)
                        KingdomEffects.AddZone(go.transform.position.x, 8f, 10f, "殉道者");
                    return;
                }

                if (run != null)
                    run.Kills++;
                if (IsPortal(go))
                {
                    // J7: only the end-of-map cliff portal / cave pays a draft; ordinary portals do not.
                    DraftTriggers.OnPortalKilled(go);
                    return;
                }

                var wildlife = HuntEffects.IsWildlife(go);
                var chance = 0f;
                if ((__2 & DamageSource.Arrow) != 0)
                    chance += s.ArrowKillCoinChance;
                if (_thornsKnight)
                    chance += s.KnightKillCoinChance;
                if (!wildlife && RunManager.IsNight)
                    chance += s.NightKillCoinChance;
                var coinCap = KillCoinCap(s);
                if (run.KillCoinDay != run.DawnCount)
                {
                    run.KillCoinDay = run.DawnCount;
                    run.KillCoinsToday = 0;
                }
                if (coinCap > 0 && run.KillCoinsToday >= coinCap)
                    chance = 0f;
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[dmg] kill {go.name} src={__2} night={RunManager.IsNight} coinChance={chance:P0} coinCap={run.KillCoinsToday}/{coinCap}");
                if (chance > 0f && UnityEngine.Random.value < chance)
                {
                    var pos = __instance.transform.position;
                    var inside = KingdomEffects.InsideWalls(pos.x);
                    if (inside)
                    {
                        GameAccess.DropCoin(pos);
                        RogueLog.Info($"[dmg] kill coin from {__instance.name} to=entity (chance {chance:P0})");
                    }
                    else
                    {
                        Player nearest = null;
                        try { nearest = GameAccess.Kingdom?.GetNearestPlayer(pos.x); } catch { }
                        nearest ??= GameAccess.MainPlayer();
                        GameAccess.GiveCoins(nearest, 1);
                        RogueLog.Info($"[dmg] kill coin from {__instance.name} to=purse player={GameAccess.PlayerIndex(nearest)} (chance {chance:P0})");
                    }
                    run.KillCoinsToday++;
                }
                if (!wildlife)
                    BondEffects.OnEnemyKilled(go);
                if (run != null && wildlife)
                {
                    HuntEffects.OnWildlifeKilled(__instance, run, s);
                    BondEffects.OnWildlifeKilled(go, run);
                    if ((__2 & DamageSource.Arrow) != 0)
                        HuntEffects.OnArcherHunt(ResolveAttacker(__1), s);
                    Promotions.OnHuntKill(ResolveAttacker(__1));
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("DamageHooks.Postfix: " + ex);
            }
        }

        /// <summary>Things the kingdom attacks: greed enemies, portals and huntable wildlife.</summary>
        private static bool IsKingdomTarget(GameObject victim) =>
            victim.GetComponent<Enemy>() != null || IsPortal(victim) || HuntEffects.IsWildlife(victim);

        private static bool IsPortal(GameObject go) => go.GetComponent<Portal>() != null || go.GetComponent<BombablePortal>() != null;

        private static bool IsHostile(GameObject damager, DamageSource source)
        {
            if ((source & EnemySources) != 0)
                return true;
            return damager != null && damager.GetComponent<Enemy>() != null;
        }

        private static GameObject ResolveAttacker(GameObject damager)
        {
            if (damager == null)
                return null;
            var arrow = damager.GetComponent<Arrow>();
            if (arrow != null && arrow.archer != null)
                return arrow.archer;
            return damager;
        }

        /// <summary>Crown ward, then 天命之子. Returns true when the hit on the monarch is cancelled.</summary>
        private static bool BlockPlayerHit(GameObject player)
        {
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var x = player.transform.position.x;
            if (RunManager.WardCharges > 0)
            {
                RunManager.WardCharges--;
                RunManager.Push($"王冠护符挡下了攻击！（剩余 {RunManager.WardCharges}）", new Color(0.8f, 0.7f, 1f));
                if (s.CrownSacrifice)
                    CrownBlast(x, player);
                return true;
            }
            var land = GameAccess.CurrentLand;
            if (s.DestinyChild && run != null && run.DestinyUsedLand != land)
            {
                run.DestinyUsedLand = land;
                RunManager.MarkDirty();
                KingdomEffects.AddZone(x, 8f, 5f, "天命之子");
                return true;
            }
            return KingdomEffects.IsProtected(x);
        }

        private static void CrownBlast(float x, GameObject source)
        {
            var hit = 0;
            foreach (var e in GameAccess.FindAll<Enemy>())
            {
                if (e == null || Mathf.Abs(e.transform.position.x - x) > 15f)
                    continue;
                var d = e.GetComponent<Damageable>();
                if (d == null || d.isDead)
                    continue;
                d.ReceiveDamage(3, source, DamageSource.Fire);
                hit++;
            }
            RunManager.Push($"王冠献祭：{hit} 个敌人受到冲击", RunManager.SchoolColor(Data.School.Blood));
            RogueLog.Info($"Crown sacrifice hit {hit} enemies");
        }

        private static bool IsMeleeHit(DamageSource source) =>
            (source & (DamageSource.GreedProjectile | DamageSource.BoulderEnemy)) == 0;

        // True only while a knight-thorns hit is being delivered, so its kill is credited to the thorns coin chance.
        private static bool _thornsKnight;

        /// <summary>Reflected damage = thorns points x thorns multiplier, rounded, at least 1.</summary>
        public static int KnightThornsDamage(Data.RogueStats s) =>
            s.KnightThorns <= 0 ? 0 : Math.Max(1, (int)Math.Round(s.KnightThorns * s.KnightThornsMult, MidpointRounding.AwayFromZero));

        private static void KnightThornsHit(GameObject damager, GameObject knight, bool half = false)
        {
            var d = damager != null ? damager.GetComponent<Damageable>() : null;
            if (d == null || d.isDead)
                return;
            var dmg = KnightThornsDamage(RunManager.Stats);
            if (Promotions.IsPromoted(knight))
                dmg += 1;
            if (half && dmg > 0)
                dmg = Math.Max(1, (int)Math.Round(dmg / 2.0, MidpointRounding.AwayFromZero));
            if (dmg <= 0)
                return;
            _thornsKnight = true;
            try { d.ReceiveDamage(dmg, knight, DamageSource.Trap); }
            finally { _thornsKnight = false; }
            if (Plugin.LogDamage.Value)
                RogueLog.Info($"[dmg] knight thorns {dmg} -> {damager.name} hp={d.hitPoints} dead={d.isDead}");
        }

        private static readonly System.Collections.Generic.List<float> KnightXs = new();
        private static float _knightScanAt = -1f;

        /// <summary>True when a living knight stands within <paramref name="range"/> of <paramref name="x"/> (positions cached for 0.5s).</summary>
        private static bool KnightNear(float x, float range)
        {
            var now = Time.realtimeSinceStartup;
            if (now >= _knightScanAt)
            {
                _knightScanAt = now + 0.5f;
                KnightXs.Clear();
                foreach (var k in GameAccess.FindAll<Knight>())
                {
                    var dmg = k != null ? k._damageable : null;
                    if (k != null && (dmg == null || !dmg.isDead))
                        KnightXs.Add(k.transform.position.x);
                }
            }
            foreach (var kx in KnightXs)
                if (Mathf.Abs(kx - x) <= range)
                    return true;
            return false;
        }

        private static void Thorns(GameObject damager, GameObject wall, int amount)
        {
            var d = damager != null ? damager.GetComponent<Damageable>() : null;
            if (d == null || d.isDead || amount <= 0)
                return;
            d.ReceiveDamage(amount, wall, DamageSource.Trap);
            if (Plugin.LogDamage.Value)
                RogueLog.Info($"[dmg] thorns {amount} -> {damager.name} hp={d.hitPoints}");
        }

        private static float _lastKingDist = -1f;
        private static bool _lastStandHit;
        public static float LastBonus { get; private set; }
        public static float LastMult { get; private set; }
        public static bool HasLastBonus { get; private set; }

        /// <summary>F6 line. Uses the last resolved outgoing bonus so it matches the combat log; before any hit, the standing global bonus.</summary>
        public static string ExpectationText()
        {
            var s = RunManager.Stats;
            var bonus = HasLastBonus ? LastBonus : Math.Max(0f, (s?.GlobalOutgoingMult ?? 1f) - 1f);
            var note = HasLastBonus ? "" : "　<color=#9E9E9E>尚未打出伤害，这是常驻加成；打出后改为最近一次</color>";
            return $"<b>加成合计</b> +{bonus * 100f:0}%　<b>总伤害倍率期望</b> ×{1f + bonus:0.##}（暴击另计）{note}";
        }

        /// <summary>登陆战: the first 3 days after returning to an island already visited.</summary>
        private static bool LandingBattleNow
        {
            get
            {
                var run = RunManager.Run;
                var stats = RunManager.Stats;
                return stats != null && stats.LandingBattle && run != null
                    && run.LandingBattleLeft > 0
                    && run.LandingBattleLand == GameAccess.CurrentLand;
            }
        }

        /// <summary>
        /// K6: percentages become chances. <see cref="Bonus"/> = Σ +X% (X% chance of double damage; every full 100% is a sure extra multiple),
        /// <see cref="Mult"/> = product of the ×N cards (applied first, rounded half away from zero, at least 1),
        /// <see cref="Reduce"/> = Σ −X% (outgoing: chance to halve; incoming: chance to block the hit, capped at <see cref="MaxBlock"/>).
        /// </summary>
        private struct HitMods
        {
            public float Bonus;
            public float Mult;
            public float Reduce;
            public bool Crit;

            /// <summary>Adds a "1 ± X" stat: the part above 1 is a bonus, the part below 1 a reduction.</summary>
            public void Add(float signedMult)
            {
                var d = signedMult - 1f;
                if (d > 0f)
                    Bonus += d;
                else
                    Reduce -= d;
            }
        }

        public const float MaxBlock = 0.75f;

        private static HitMods OutgoingMods(GameObject damager, DamageSource source, GameObject victim)
        {
            _lastStandHit = false;
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var m = new HitMods { Mult = 1f };
            m.Add(s.GlobalOutgoingMult);
            if (s.BloodPact && run != null)
                m.Bonus += Mathf.Min(0.3f, 0.1f * run.RedMoonsSurvived);
            if (RunManager.IsNight)
            {
                m.Add(s.NightOutgoingMult);
                if (RunManager.IsRedMoon)
                    m.Add(s.RedMoonDamageMult);
                if (LandingBattleNow)
                    m.Bonus += 0.3f;
            }
            else
            {
                m.Add(s.DayOutgoingMult);
            }

            var attacker = ResolveAttacker(damager);
            var elite = EliteUnits.KindOf(attacker);
            var origin = attacker != null ? attacker : damager;
            _lastKingDist = -1f;
            var nearKing = false;
            var allBroke = true;
            var anyPlayer = false;
            if (origin != null)
            {
                foreach (var p in GameAccess.ActivePlayers())
                {
                    if (p == null)
                        continue;
                    anyPlayer = true;
                    if (GameAccess.Coins(p) > 0)
                        allBroke = false;
                    var dist = Mathf.Abs(origin.transform.position.x - p.transform.position.x);
                    if (_lastKingDist < 0f || dist < _lastKingDist)
                        _lastKingDist = dist;
                    if (dist <= 8f)
                        nearKing = true;
                }
            }
            if (!anyPlayer)
                allBroke = false;

            // Map-bound unit cards: no DamageSource exists for these units, so look at who is attacking (stars/arrows resolve to their shooter).
            if (origin != null)
            {
                if (s.NinjaDamageMult != 1f && origin.GetComponentInParent<Ninja>() != null)
                    m.Add(s.NinjaDamageMult);
                if (s.BerserkerDamageMult != 1f && origin.GetComponentInParent<Berserker>() != null)
                    m.Add(s.BerserkerDamageMult);
            }

            // 熟练工兵 / 烈焰弹 (siege bond): the engineering units that exist on this map hit harder.
            if (s.EngineerBonus > 0f)
            {
                var eng = ((source & DamageSource.BoulderFriendly) != 0 && MapUnits.Has(UnitKind.Catapult))
                          || ((source & DamageSource.Bolt) != 0 && MapUnits.Has(UnitKind.Ballista))
                          || ((source & DamageSource.Pike) != 0 && MapUnits.Has(UnitKind.Pikeman))
                          || (origin != null && (origin.GetComponentInParent<Ninja>() != null || origin.GetComponentInParent<Berserker>() != null
                                                 || origin.GetComponentInParent<HelsGhost>() != null));
                if (eng)
                    m.Bonus += s.EngineerBonus;
            }

            if ((source & DamageSource.Arrow) != 0)
            {
                m.Add(s.ArrowDamageMult);
                if (elite == EliteKind.Marksman)
                    m.Mult *= s.MarksmanDamageMult;
                if (run != null && run.SacrificeActive)
                    m.Bonus += 0.25f;
                var squadArcher = s.KnightArcherDamageMult > 1f || s.SquadArcherPortalMult > 1f;
                var archer = squadArcher && attacker != null ? attacker.GetComponent<Archer>() : null;
                if (archer != null && archer.HasKnight())
                {
                    m.Add(s.KnightArcherDamageMult);
                    // 攻城盾卫: archers following a knight hit portals harder.
                    if (s.SquadArcherPortalMult > 1f && victim != null && IsPortal(victim))
                        m.Add(s.SquadArcherPortalMult);
                }
                var crit = s.CritChance;
                if (crit > 0f && UnityEngine.Random.value < crit)
                {
                    m.Mult *= s.CritMult;
                    m.Crit = true;
                }
            }
            if ((source & DamageSource.Knight) != 0)
                m.Add(s.KnightDamageMult);
            if ((source & DamageSource.Bolt) != 0)
            {
                m.Add(s.SiegeDamageMult);
                m.Mult *= s.EngineerDamageX;
            }
            if ((source & DamageSource.Pike) != 0)
            {
                m.Add(s.PikeDamageMult);
                m.Bonus += Mathf.Min(0.5f, s.PikePerThreeFarmers * (StatApplier.FarmerCount / 3));
                m.Mult *= s.PikeArsenalX;
            }
            if ((source & DamageSource.BoulderFriendly) != 0)
            {
                m.Add(s.CatapultDamageMult);
                m.Mult *= s.EngineerDamageX;
            }
            if ((source & SiegeSources) != 0 && nearKing)
                m.Mult *= s.RoyalArtilleryMult;
            if ((source & DamageSource.Fire) != 0)
                m.Mult *= s.FireDamageMult;
            if (s.LastStand && nearKing && allBroke)
            {
                m.Bonus += 0.5f;
                _lastStandHit = true;
            }

            // 战旗：人在任意一面旗的范围内只加一次，多面旗不叠加。圣骑士把这一次加成翻倍。
            if (origin != null && StructureManager.InBannerAura(origin.transform.position.x))
                m.Bonus += elite == EliteKind.Paladin && s.BannerDoubleOnPaladin ? 0.8f : 0.4f;
            m.Bonus += BondEffects.CritBonus(origin);
            if (s.IronKingdomMult > 1f)
                m.Mult *= s.IronKingdomMult;
            return m;
        }

        private static HitMods IncomingMods(GameObject victim, Wall wall)
        {
            var s = RunManager.Stats;
            var m = new HitMods { Mult = 1f };
            m.Add(DifficultyManager.EnemyDamageMult);
            if (RunManager.IsNight)
                m.Add(s.NightIncomingMult);

            if (wall != null)
            {
                m.Add(s.WallDamageTakenMult);
                m.Bonus += s.WallCorrosion;
                m.Reduce += Mathf.Min(0.3f, s.WallDamagePerFarmland * StatApplier.FarmlandCount);
                if (RunManager.IsNight)
                    m.Add(s.WallDamageTakenNightMult);
                if (s.KnightShieldWallPct > 0f && KnightNear(wall.transform.position.x, 5f))
                    m.Reduce += s.KnightShieldWallPct;
                return m;
            }

            m.Add(s.UnitDamageTakenMult);
            if (LandingBattleNow)
                m.Reduce += 0.3f;
            if (victim.GetComponent<Farmer>() != null || victim.GetComponent<Worker>() != null || victim.GetComponent<Peasant>() != null)
                m.Add(s.CivilianDamageTakenMult);
            var knight = victim.GetComponent<Knight>();
            if (knight != null)
                m.Add(s.KnightTakenMult);
            else if (s.SquadShare && EliteUnits.IsSquadSpecial(victim))
                m.Reduce += Mathf.Max(0f, 1f - s.KnightTakenMult) * 0.5f; // 百战之师: half of the knight's block chance
            if (s.NinjaTakenMult != 1f && victim.GetComponentInParent<Ninja>() != null)
                m.Add(s.NinjaTakenMult);

            var elite = EliteUnits.KindOf(victim);
            if (elite == EliteKind.Paladin)
                m.Add(s.PaladinDamageTakenMult);
            if (StructureManager.InBannerAura(victim.transform.position.x))
                m.Reduce += elite == EliteKind.Paladin && s.BannerDoubleOnPaladin ? 0.5f : 0.25f;
            // 攻城盾卫: knights charging a portal (the expedition squad) take less damage.
            if (knight != null && s.SquadKnightTakenMult < 1f && IsCharging(knight))
                m.Add(s.SquadKnightTakenMult);
            return m;
        }

        /// <summary>K6 outgoing roll: ×N cards (rounded), then the bonus multiple, then the halving chance. Never below 1.</summary>
        private static int ResolveOutgoing(int damage, HitMods m, out string roll, out int multiple)
        {
            var log = Plugin.LogDamage.Value;
            var d = RoundMult(damage, m.Mult);
            var k = RollMultiple(m.Bonus, out var r1);
            multiple = k;
            d *= k;
            LastBonus = m.Bonus;
            HasLastBonus = true;
            LastMult = m.Mult;
            roll = log ? $"x{m.Mult:0.##}{(m.Crit ? "(crit)" : "")} bonus={m.Bonus * 100f:0}% roll={(r1 < 0f ? "-" : r1.ToString("0.00"))}->x{k}{(_lastStandHit ? " laststand" : "")}" : "";
            if (m.Reduce > 0f)
            {
                var r2 = UnityEngine.Random.value;
                var halved = r2 < Mathf.Min(1f, m.Reduce);
                if (halved)
                    d = Math.Max(1, (d + 1) / 2);
                if (log)
                    roll += $" halve={m.Reduce * 100f:0}% roll={r2:0.00}{(halved ? "->halved" : "")}";
            }
            return d;
        }

        /// <summary>K6 incoming roll: the block chance (capped at <see cref="MaxBlock"/>) first, then the enemy's bonus multiple. True = blocked.</summary>
        private static bool ResolveIncoming(ref int damage, HitMods m, out string roll)
        {
            roll = "";
            var log = Plugin.LogDamage.Value;
            var block = Mathf.Clamp(m.Reduce, 0f, MaxBlock);
            if (block > 0f)
            {
                var r0 = UnityEngine.Random.value;
                var blocked = r0 < block;
                if (log)
                    roll = $"block={block * 100f:0}%{(m.Reduce > MaxBlock ? $"(raw {m.Reduce * 100f:0}%)" : "")} roll={r0:0.00}{(blocked ? "->BLOCKED" : "")}";
                if (blocked)
                    return true;
            }
            var k = RollMultiple(m.Bonus, out var r1);
            damage *= k;
            if (log && m.Bonus > 0f)
                roll += $" enemyBonus={m.Bonus * 100f:0}% roll={(r1 < 0f ? "-" : r1.ToString("0.00"))}->x{k}";
            return false;
        }

        /// <summary>1 + ⌊bonus⌋ sure multiples, plus one more with the chance of the remainder. <paramref name="r"/> = the roll, -1 when none was needed.</summary>
        private static int RollMultiple(float bonus, out float r)
        {
            r = -1f;
            if (bonus <= 0f)
                return 1;
            var whole = Mathf.FloorToInt(bonus + 1e-4f);
            var frac = bonus - whole;
            var k = 1 + whole;
            if (frac > 1e-4f)
            {
                r = UnityEngine.Random.value;
                if (r < frac)
                    k++;
            }
            return k;
        }

        /// <summary>Multiplicative cards (×1.5, ×2, ×3): rounded half away from zero, at least 1.</summary>
        private static int RoundMult(int damage, float mult) =>
            Mathf.Approximately(mult, 1f) ? damage : Math.Max(1, (int)Math.Round(damage * mult, MidpointRounding.AwayFromZero));

        private static bool IsCharging(Knight k)
        {
            try { return k.isCharging; }
            catch { return false; }
        }

        /// <summary>Multiplies integer damage, rounding the fractional part stochastically.</summary>
        private static int Scale(int damage, float mult)
        {
            if (Mathf.Approximately(mult, 1f))
                return damage;
            var scaled = damage * mult;
            var whole = Mathf.FloorToInt(scaled);
            if (UnityEngine.Random.value < scaled - whole)
                whole++;
            return Mathf.Max(0, whole);
        }
    }
}
