using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
        /// <summary>
        /// Periodically rewrites unit/building fields from cached vanilla values, so effects stack correctly,
        /// follow newly spawned units and revert when a run ends.
        /// Work is split across frames so a late-game full FindAll sweep does not hitch every ~1.5s.
        /// </summary>
        internal static class StatApplier
        {
        /// <summary>
        /// Scene scans run when a unit spawns, a card is chosen, dawn or night falls, the boat lands, or a cliff portal drops.
        /// They do not run on a timer. A spawned unit only re-scans its own type, and only once per frame.
        /// </summary>
        private const int PhaseCount = 15;
        private static readonly string[] PhaseNames =
        {
            "archers", "knights", "walls",
            "catapults", "ballistas", "ninjas", "pikemen",
            "farmers", "workers",
            "farmlands", "camps", "houses",
            "deer", "shops", "berserkers",
        };
        private static bool _pending;
        private static bool _spawnAny;
        private static readonly bool[] _spawnPhase = new bool[PhaseCount];
        private static int _priceCursor = -1;
        private const float PriceBudgetMs = 1.5f;

        private static readonly Dictionary<long, float[]> Base = new();
        private static readonly Dictionary<long, PriceEntry> Prices = new();
        private static readonly HashSet<long> Seen = new();

        public static int FarmlandCount { get; private set; }
        public static int FarmerCount { get; private set; }
        private static int _vanillaDeerCoins = -1;

        private sealed class PriceEntry
        {
            public bool Eligible;
            public bool Shop;
            public bool Shield;
            /// <summary>NPC shield shop (shields picked up by archers and workers): kept at its original price on Norse Lands (K29). Not the castle knight shield shop.</summary>
            public bool NpcShield;
            /// <summary>Buys a siege unit (catapult workshop, oil barrel, pike shop, ballista tower upgrade): 守城工事 applies.</summary>
            public bool Siege;
            public int Original;
            public int LastSet = int.MinValue;
        }

        public static void Patch(Harmony harmony)
        {
            var select = AccessTools.Method(typeof(Payable), nameof(Payable.Select));
            if (select != null)
                harmony.Patch(select, prefix: new HarmonyMethod(typeof(StatApplier), nameof(PayableSelect_Prefix)));
            var hooked = 0;
            hooked += PatchSpawn(harmony, typeof(Archer), nameof(SpawnArcher));
            hooked += PatchSpawn(harmony, typeof(Knight), nameof(SpawnKnight));
            hooked += PatchSpawn(harmony, typeof(Wall), nameof(SpawnWall));
            hooked += PatchSpawn(harmony, typeof(Catapult), nameof(SpawnCatapult));
            hooked += PatchSpawn(harmony, typeof(Ballista), nameof(SpawnBallista));
            hooked += PatchSpawn(harmony, typeof(Ninja), nameof(SpawnNinja));
            hooked += PatchSpawn(harmony, typeof(Pikeman), nameof(SpawnPikeman));
            hooked += PatchSpawn(harmony, typeof(Farmer), nameof(SpawnFarmer));
            hooked += PatchSpawn(harmony, typeof(Worker), nameof(SpawnWorker));
            hooked += PatchSpawn(harmony, typeof(Farmland), nameof(SpawnFarmland));
            hooked += PatchSpawn(harmony, typeof(BeggarCamp), nameof(SpawnCamp));
            hooked += PatchSpawn(harmony, typeof(Farmhouse), nameof(SpawnHouse));
            hooked += PatchSpawn(harmony, typeof(Steed), nameof(SpawnSteed));
            hooked += PatchSpawn(harmony, typeof(Deer), nameof(SpawnDeer));
            hooked += PatchSpawn(harmony, typeof(PayableShop), nameof(SpawnShop));
            hooked += PatchSpawn(harmony, typeof(Berserker), nameof(SpawnBerserker));
            var enter = AccessTools.Method(typeof(Archer), "EnterGuardSlot");
            var leave = AccessTools.Method(typeof(Archer), "ExitGuardSlot");
            if (enter != null)
                harmony.Patch(enter, postfix: new HarmonyMethod(typeof(StatApplier), nameof(EnterTower_Postfix)));
            if (leave != null)
                harmony.Patch(leave, postfix: new HarmonyMethod(typeof(StatApplier), nameof(LeaveTower_Postfix)));
            RogueLog.Info($"[stat] spawn hooks {hooked}");
        }

        private static int _offTowerId;
        private static GuardSlot _enterSlot;

        private static void EnterTower_Postfix(Archer __instance, GuardSlot slot)
        {
            _offTowerId = 0;
            _enterSlot = slot;
            ReapplyArcher(__instance);
            _enterSlot = null;
        }

        private static void LeaveTower_Postfix(Archer __instance)
        {
            if (__instance == null)
                return;
            _offTowerId = __instance.GetInstanceID();
            ReapplyArcher(__instance);
            _offTowerId = 0;
        }

        /// <summary>Shift+F11。临时打开铁壁 5 点，只读反伤和塔上系数，马上改回。</summary>
        public static void DumpTowerHaste()
        {
            var s = RunManager.Stats;
            if (s == null)
                return;
            var bonus = s.WallThornBonus;
            var haste = s.TowerArcherHaste;
            s.WallThornBonus = 2;
            s.TowerArcherHaste = true;
            var dmg = (s.WallThorns ? 1 : 0) + s.WallThornBonus;
            var onTower = 0;
            var offTower = 0;
            var onFactor = 0f;
            var offFactor = 0f;
            foreach (var archer in GameAccess.FindAll<Archer>())
            {
                if (archer == null)
                    continue;
                var factor = TowerCooldown(archer);
                if (factor < 0.99f)
                {
                    onTower++;
                    onFactor = factor;
                }
                else
                {
                    offTower++;
                    offFactor = factor;
                }
            }
            s.WallThornBonus = bonus;
            s.TowerArcherHaste = haste;
            RogueLog.Info($"[followup] thornDamage={dmg} onTower={onTower} factor={onFactor:0.00} offTower={offTower} factor={offFactor:0.00} restoredBonus={s.WallThornBonus} restoredHaste={s.TowerArcherHaste}");
        }

        /// <summary>弓手上下塔时只重算这一个人，不搜全图。攻速按基础冷却重写，所以反复上下不会叠。</summary>
        public static void ReapplyArcher(Archer archer)
        {
            if (archer == null || !RunManager.HasRun)
                return;
            ApplyArcher(archer, RunManager.Stats);
        }

        private static float TowerCooldown(Archer archer)
        {
            if (archer == null || RunManager.Stats == null || !RunManager.Stats.TowerArcherHaste)
                return 1f;
            if (_offTowerId != 0 && archer.GetInstanceID() == _offTowerId)
                return 1f;
            var slot = _enterSlot != null ? _enterSlot : archer._guardSlot;
            if (slot == null || (_enterSlot == null && !archer.inGuardSlot))
                return 1f;
            return slot.GetComponentInParent<Tower>() != null ? 1f / 1.3f : 1f;
        }

        private static void ApplyArcher(Archer a, RogueStats s)
        {
            if (a == null || s == null)
                return;
            var withKnight = a.HasKnight();
            var scanner = a._wildlifeScanner;
            var b = GetBase(a, () => new[]
            {
                a.shootCooldownTime, a.shootCooldownWithKnightTime, a.shootRange, a.towerShootRange, a.perfectArrowProbability,
                a.borderHuntRange.max, scanner != null ? scanner.range : 0f,
            });
            var hunt = a.borderHuntRange;
            hunt.max = Mathf.Max(hunt.min, b[5] * s.HuntRangeMult);
            a.borderHuntRange = hunt;
            if (scanner != null && b[6] > 0f)
                scanner.range = b[6] * s.HuntRangeMult;
            var elite = EliteUnits.Is(a.gameObject, EliteKind.Marksman);
            var cd = s.ArcherCooldownMult * (elite ? 0.7f : 1f);
            if (RunManager.IsNight)
            {
                cd *= s.NightArcherCooldownMult;
                if (s.HunterTrainingPct > 0f)
                    cd *= Mathf.Max(0.5f, 1f - s.HunterTrainingPct * HuntEffects.TrainedKills(a));
            }
            if (s.WallsideCooldownMult < 1f && KingdomEffects.NearWall(a.transform.position.x, 3f))
                cd *= s.WallsideCooldownMult;
            cd *= AttackSpeedFactor;
            cd *= BlessingStack.TimeFactor(Statue.Deity.Archer, s);
            cd *= TowerCooldown(a);
            if (withKnight)
                cd *= 1f / (1f + s.SquadAtkPct + s.SquadShootPct);
            var move = (withKnight && s.SquadMovePct > 0f ? 1f + s.SquadMovePct : 1f) * PageFactor(s, a.transform.position.x);
            if (Mathf.Abs(move - 1f) > 0.001f || MoveBase.ContainsKey(a.GetInstanceID()))
                ScaleArcherMove(a, move);
            cd = Mathf.Max(0.25f, cd);
            var range = s.ArcherRangeMult * (elite ? 1.2f * s.MarksmanRangeMult : 1f);
            a.shootCooldownTime = b[0] * cd;
            a.shootCooldownWithKnightTime = b[1] * cd;
            a.shootRange = b[2] * range;
            a.towerShootRange = b[3] * range;
            a.perfectArrowProbability = elite || s.PerfectAim ? 1f : b[4];
        }

        private static int PatchSpawn(Harmony harmony, Type type, string postfix)
        {
            var m = AccessTools.Method(type, "OnEnable");
            if (m == null)
                return 0;
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(StatApplier), postfix));
            return 1;
        }

        private static void NoteSpawn(UnityEngine.Object obj, int phase)
        {
            if (obj == null || !RunManager.HasRun || _inRefresh)
                return;
            _spawnPhase[phase] = true;
            _spawnAny = true;
        }

        private static void SpawnArcher(Archer __instance) => NoteSpawn(__instance, 0);
        private static void SpawnKnight(Knight __instance) => NoteSpawn(__instance, 1);
        private static void SpawnWall(Wall __instance) => NoteSpawn(__instance, 2);
        private static void SpawnCatapult(Catapult __instance) => NoteSpawn(__instance, 3);
        private static void SpawnBallista(Ballista __instance) => NoteSpawn(__instance, 4);
        private static void SpawnNinja(Ninja __instance) => NoteSpawn(__instance, 5);
        private static void SpawnPikeman(Pikeman __instance) => NoteSpawn(__instance, 6);
        private static void SpawnFarmer(Farmer __instance) => NoteSpawn(__instance, 7);
        private static void SpawnWorker(Worker __instance) => NoteSpawn(__instance, 8);
        private static void SpawnFarmland(Farmland __instance) => NoteSpawn(__instance, 9);
        private static void SpawnCamp(BeggarCamp __instance) => NoteSpawn(__instance, 10);
        private static void SpawnHouse(Farmhouse __instance) => NoteSpawn(__instance, 11);
        private static void SpawnSteed(Steed __instance) => NoteSpawn(__instance, 11);
        private static void SpawnDeer(Deer __instance) => NoteSpawn(__instance, 12);
        private static void SpawnShop(PayableShop __instance) => NoteSpawn(__instance, 13);
        private static void SpawnBerserker(Berserker __instance) => NoteSpawn(__instance, 14);

        private static void PayableSelect_Prefix(Payable __instance)
        {
            try { ApplyDiscount(__instance, RunManager.Stats); }
            catch (Exception ex) { RogueLog.Debug("PayableSelect_Prefix: " + ex.Message); }
        }

        public static void ForceNextTick() => _pending = true;

        internal static bool LogFarmCap;

        /// <summary>Ctrl+F4。造出几块田再跑一遍丰收加成，日志写出每块多出来的金币和合计。</summary>
        public static void DebugHarvestCap()
        {
            if (!RunManager.HasRun)
                return;
            var player = GameAccess.MainPlayer();
            var x0 = player != null ? player.transform.position.x : 0f;
            var y = GameAccess.GroundY();
            Farmland seed = null;
            try { seed = Farmland.CreateOrFindExisting(new Vector2(x0, y)); }
            catch (Exception ex) { RogueLog.Warn("[farm] CreateOrFindExisting: " + ex.Message); }
            var copies = 0;
            if (seed != null)
            {
                for (var i = 1; i < 6; i++)
                {
                    try
                    {
                        var copy = UnityEngine.Object.Instantiate(seed, new Vector3(x0 + i * 12f, y, 0f), Quaternion.identity);
                        if (copy != null)
                            copies++;
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[farm] clone farmland: " + ex.Message);
                        break;
                    }
                }
            }
            var seen = GameAccess.FindAll<Farmland>(includeInactive: true);
            var n = 0;
            if (seen != null)
                foreach (var f in seen)
                    if (f != null)
                        n++;
            RogueLog.Info($"[farm] debug seed={(seed != null)} copies={copies} farmlandObjects={n}");
            var houses = GameAccess.FindAll<Farmhouse>(includeInactive: true).Where(h => h != null).OrderBy(h => h.transform.position.x).ToList();
            foreach (var h in houses)
            {
                try { if (!h.gameObject.activeInHierarchy) h.gameObject.SetActive(true); }
                catch { }
            }
            if (houses.Count == 1)
            {
                try
                {
                    var src = houses[0];
                    var pos = src.transform.position;
                    var copy = UnityEngine.Object.Instantiate(src, new Vector3(pos.x + 40f, pos.y, pos.z), Quaternion.identity);
                    if (copy != null)
                        houses.Add(copy);
                }
                catch (Exception ex) { RogueLog.Warn("[farm] clone farmhouse: " + ex.Message); }
            }
            LogFarmCap = true;
            RefreshNow();
            houses = GameAccess.FindAll<Farmhouse>(includeInactive: true).Where(h => h != null).OrderBy(h => h.transform.position.x).ToList();
            var bits = new List<string>();
            for (var i = 0; i < houses.Count; i++)
                bits.Add($"#{i + 1}@{houses[i].transform.position.x:0} max={houses[i].maxFarmlands}");
            RogueLog.Info($"[farm] soil={RunManager.Stats.ExtraFarmlandsPerFarmhouse} " + string.Join(" ", bits));
        }

        /// <summary>One full pass, at dawn, nightfall, or the next frame after a card, landing, portal drop or load.</summary>
        public static void RefreshNow()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
            {
                _pending = true;
                return;
            }
            _pending = false;
            _spawnAny = false;
            _cooldownPhase = -1;
            Array.Clear(_spawnPhase, 0, _spawnPhase.Length);
            BlessingStack.Invalidate();
            _inRefresh = true;
            var s = RunManager.Stats;
            try { Whim.BeginRefresh(); }
            catch (Exception ex) { RogueLog.Debug("Whim begin: " + ex.Message); }
            for (var i = 0; i < PhaseCount; i++)
            {
                HitchProbe.SetStep(PhaseNames[i]);
                try { RunPhase(s, i); }
                catch (Exception ex) { RogueLog.Debug($"StatApplier {PhaseNames[i]}: " + ex.Message); }
            }
            _inRefresh = false;
            try { Whim.EndRefresh(); }
            catch (Exception ex) { RogueLog.Debug("Whim end: " + ex.Message); }
            try { VeteranLook.Restore(); }
            catch (Exception ex) { RogueLog.Debug("Veteran restore: " + ex.Message); }
            try { VoyageEffects.ApplyScene(s); }
            catch (Exception ex) { RogueLog.Debug("VoyageEffects.ApplyScene: " + ex.Message); }
            Prune();
            _priceCursor = 0;
            TreasuryBank.Forget();
        }

        private static bool _inRefresh;

        /// <summary>金币数一变只重写攻击间隔。整图 RefreshNow 会把 15 类单位扫进同一帧，钱袋每掉一枚就卡一下。</summary>
        private static int _cooldownPhase = -1;

        private static void StepCooldownRefresh(RogueStats s)
        {
            if (s == null)
            {
                _cooldownPhase = -1;
                return;
            }
            HitchProbe.SetStep("cooldown");
            try
            {
                switch (_cooldownPhase)
                {
                    case 0:
                        foreach (var a in GameAccess.FindAll<Archer>())
                            ApplyArcherCooldown(a, s);
                        break;
                    case 1:
                        foreach (var k in GameAccess.FindAll<Knight>())
                            ApplyKnightCooldown(k, s);
                        break;
                    case 2:
                        ApplyFighters(s, 0);
                        break;
                    case 3:
                        ApplyFighters(s, 1);
                        break;
                    case 4:
                        ApplyFighters(s, 2);
                        break;
                    case 5:
                        ApplyFighters(s, 3);
                        break;
                    default:
                        if (MapUnits.Biome == MapUnits.Norselands)
                        {
                            foreach (var b in GameAccess.FindAll<Berserker>())
                            {
                                if (b == null)
                                    continue;
                                if (!Base.TryGetValue(KeyOf(b), out var v) || v.Length < 3)
                                    continue;
                                b.attackCooldown = v[2] * AttackSpeedFactor;
                            }
                        }
                        _cooldownPhase = -1;
                        return;
                }
            }
            catch (Exception ex) { RogueLog.Debug("cooldown refresh: " + ex.Message); }
            _cooldownPhase++;
        }

        private static void ApplyArcherCooldown(Archer a, RogueStats s)
        {
            if (a == null || s == null)
                return;
            var key = KeyOf(a);
            if (!Base.TryGetValue(key, out var b) || b.Length < 2)
            {
                ApplyArcher(a, s);
                return;
            }
            var withKnight = a.HasKnight();
            var elite = EliteUnits.Is(a.gameObject, EliteKind.Marksman);
            var cd = s.ArcherCooldownMult * (elite ? 0.7f : 1f);
            if (RunManager.IsNight)
            {
                cd *= s.NightArcherCooldownMult;
                if (s.HunterTrainingPct > 0f)
                    cd *= Mathf.Max(0.5f, 1f - s.HunterTrainingPct * HuntEffects.TrainedKills(a));
            }
            if (s.WallsideCooldownMult < 1f && KingdomEffects.NearWall(a.transform.position.x, 3f))
                cd *= s.WallsideCooldownMult;
            cd *= AttackSpeedFactor;
            cd *= BlessingStack.TimeFactor(Statue.Deity.Archer, s);
            cd *= TowerCooldown(a);
            if (withKnight)
                cd *= 1f / (1f + s.SquadAtkPct + s.SquadShootPct);
            cd = Mathf.Max(0.25f, cd);
            a.shootCooldownTime = b[0] * cd;
            a.shootCooldownWithKnightTime = b[1] * cd;
        }

        private static void ApplyKnightCooldown(Knight k, RogueStats s)
        {
            if (k == null || s == null)
                return;
            var key = KeyOf(k);
            if (!Base.TryGetValue(key, out var b) || b.Length < 1)
            {
                ApplyKnight(k, s, !HarvestBond.RestorePending);
                return;
            }
            k._slashCooldown = b[0] * s.KnightCooldownMult * AttackSpeedFactor * BlessingStack.TimeFactor(Statue.Deity.Knight, s) / Mathf.Max(0.1f, 1f + s.SquadAtkPct);
        }

        public const float MoraleCap = 0.3f;

        /// <summary>金币士气: attack-speed bonus (0..<see cref="MoraleCap"/>) from the coins in the main purse, refreshed every tick.</summary>
        public static float MoraleBonus { get; private set; }

        private static float _loggedMorale;

        /// <summary>Cooldown factor for every friendly attacker: +X% attack speed = cooldown / (1 + X).</summary>
        private static float AttackSpeedFactor => 1f / Mathf.Max(0.1f, (1f + MoraleBonus + BondEffects.AttackSpeedBonus + TrophyAttack + CardGems.AttackSpeedBonus + PortalTally.AttackSpeedBonus + ArchitectAttack - DifficultyManager.AttackSpeedCut) * Seasons.AttackSpeed);

        private static float ArchitectAttack =>
            RunManager.HasRun && RunManager.Stats != null ? RunManager.Stats.ArchitectAttackPct : 0f;

        /// <summary>战利品架：有卡时每天 +1%，最多 +10%。没卡则为 0。</summary>
        private static float TrophyAttack =>
            RunManager.HasRun && RunManager.Stats != null && RunManager.Stats.TrophyRack && RunManager.Run != null
                ? Mathf.Min(0.10f, 0.01f * RunManager.Run.TrophySpeed)
                : 0f;

        private static string _moraleSig = "";

        private static void UpdateMorale(RogueStats s)
        {
            var players = GameAccess.ActivePlayers().Where(p => p != null).ToList();
            var coop = players.Count >= 2;
            var c0 = players.Count > 0 ? GameAccess.Coins(players[0]) : 0;
            var c1 = players.Count > 1 ? GameAccess.Coins(players[1]) : 0;
            var bonus = 0f;
            if (s.CoinMorale)
            {
                var raw = coop ? (c0 + c1) * 0.005f : c0 * 0.01f;
                bonus = Mathf.Min(MoraleCap, raw);
            }
            MoraleBonus = bonus;
            if (coop && s.CoinMorale)
            {
                var sig = $"{c0}+{c1}/{bonus:0.###}";
                if (sig != _moraleSig)
                {
                    _moraleSig = sig;
                    RogueLog.Info($"[morale] coop coins={c0}+{c1} gems=ignored spare=ignored -> +{bonus * 100f:0}% cap={MoraleCap * 100f:0}%");
                }
            }
            else if (Mathf.Abs(bonus - _loggedMorale) >= 0.01f || (bonus <= 0f && _loggedMorale > 0f))
            {
                _loggedMorale = bonus;
                var islandLogs = RunManager.HasRun && RunManager.Run.IslandLogLands != null ? RunManager.Run.IslandLogLands.Count : 0;
                RogueLog.Info($"[morale] coins={c0} gems=ignored spare=ignored -> attack speed +{bonus * 100f:0}% cap={MoraleCap * 100f:0}% (cooldown x{AttackSpeedFactor:0.###}) cardGems={CardGems.Gained} cardGemAtk=+{CardGems.AttackSpeedBonus * 100f:0}% portals={PortalTally.Count} portalAtk=+{PortalTally.AttackSpeedBonus * 100f:0}% islandLog={islandLogs} architect={ArchitectAttack:0.##}");
            }
        }

        public static void Tick()
        {
            if (!GameAccess.IsPlaying || !RunManager.HasRun)
                return;
            if (_pending)
            {
                RefreshNow();
                return;
            }
            try
            {
                var before = MoraleBonus;
                UpdateMorale(RunManager.Stats);
                if (Mathf.Abs(MoraleBonus - before) >= 0.001f)
                    _cooldownPhase = 0;
            }
            catch (Exception ex) { RogueLog.Debug("UpdateMorale tick: " + ex.Message); }
            if (_spawnAny)
            {
                _spawnAny = false;
                var s = RunManager.Stats;
                for (var i = 0; i < PhaseCount; i++)
                {
                    if (!_spawnPhase[i])
                        continue;
                    _spawnPhase[i] = false;
                    HitchProbe.SetStep(PhaseNames[i]);
                    try { RunPhase(s, i); }
                    catch (Exception ex) { RogueLog.Debug($"StatApplier spawn {PhaseNames[i]}: " + ex.Message); }
                }
            }
            if (_cooldownPhase >= 0)
                StepCooldownRefresh(RunManager.Stats);
            PriceSlice(RunManager.Stats);
        }

        private static void RunPhase(RogueStats s, int phase)
        {
            switch (phase)
            {
                case 0:
                    Seen.Clear();
                    try { UpdateMorale(s); } catch (Exception ex) { RogueLog.Debug("UpdateMorale: " + ex.Message); }
                    try { BlessingStack.LogState(s); } catch (Exception ex) { RogueLog.Debug("BlessingStack: " + ex.Message); }
                    if (DifficultyManager.AttackSpeedCut > 0f)
                        DifficultyManager.NoteFirst(CrownKind.AttackSpeed, $"attack speed -{DifficultyManager.AttackSpeedCut:0.##} (morale +{MoraleBonus:0.##}) -> cooldown x{AttackSpeedFactor:0.###}");
                    ApplyArchers(s);
                    break;
                case 1: ApplyKnights(s); break;
                case 2: ApplyWalls(); break;
                case 3: ApplyFighters(s, 0); break;
                case 4: ApplyFighters(s, 1); break;
                case 5: ApplyFighters(s, 2); break;
                case 6: ApplyFighters(s, 3); break;
                case 7: ApplyCivilians(s, 0); break;
                case 8: ApplyCivilians(s, 1); break;
                case 9: ApplyFarmlands(s, 0); break;
                case 10: ApplyFarmlands(s, 1); break;
                case 11:
                    ApplyFarmlands(s, 2);
                    ApplySteeds(s);
                    break;
                case 12: ApplyWildlife(s); break;
                case 13: ShopStock.Tick(s.ShopStockStacks); break;
                default: ApplyMapUnits(s); break;
            }
        }

        /// <summary>Walks a few payables per frame. The full list used to land in one beat and stall that frame for most of a tenth of a second.</summary>
        private static void PriceSlice(RogueStats s)
        {
            if (_priceCursor < 0)
                return;
            var all = GameAccess.Mgr?.payables?.AllPayables;
            if (all == null || all.Length == 0)
            {
                _priceCursor = -1;
                return;
            }
            HitchProbe.SetStep("prices");
            var start = Stopwatch.GetTimestamp();
            var budget = PriceBudgetMs * Stopwatch.Frequency / 1000.0;
            while (_priceCursor < all.Length && Stopwatch.GetTimestamp() - start < budget)
            {
                var p = all[_priceCursor++];
                if (p != null && p.interactingPlayer == null)
                    ApplyDiscount(p, s);
            }
            if (_priceCursor >= all.Length)
                _priceCursor = -1;
        }

        /// <summary>Cache key that a destroyed object's successor never inherits: native pointers get reused after a land change or upgrade, instance ids do not.</summary>
        private static long KeyOf(Il2CppSystem.Object obj)
        {
            var u = obj.TryCast<UnityEngine.Object>();
            return u != null ? u.GetInstanceID() : (long)obj.Pointer | (1L << 62);
        }

        private static float[] GetBase(Il2CppSystem.Object obj, Func<float[]> capture)
        {
            var ptr = KeyOf(obj);
            Seen.Add(ptr);
            if (!Base.TryGetValue(ptr, out var values))
            {
                values = capture();
                Base[ptr] = values;
            }
            return values;
        }

        private static void Prune()
        {
            if (Base.Count > Seen.Count * 2 + 64)
            {
                var stale = new List<long>();
                foreach (var key in Base.Keys)
                    if (!Seen.Contains(key))
                        stale.Add(key);
                foreach (var key in stale)
                    Base.Remove(key);
            }
            if (LoggedPurse.Count > 512)
                LoggedPurse.Clear();
        }

        private static void ApplyArchers(RogueStats s)
        {
            var archers = GameAccess.FindAll<Archer>();
            var desiredMarksmen = s.MarksmanEvery > 0 ? archers.Length / s.MarksmanEvery : 0;
            EliteUnits.Balance(archers, EliteKind.Marksman, desiredMarksmen);

            Archer squadSample = null;
            Archer otherSample = null;
            foreach (var a in archers)
            {
                if (a == null)
                    continue;
                var withKnight = a.HasKnight();
                if (withKnight)
                {
                    if (squadSample == null)
                        squadSample = a;
                }
                else if (otherSample == null)
                    otherSample = a;
                ApplyArcher(a, s);
            }
            if (s.SquadAtkPct <= 0f && s.SquadMovePct <= 0f && s.SquadShootPct <= 0f)
                return;
            var squadCd = squadSample != null ? squadSample.shootCooldownTime : -1f;
            var otherCd = otherSample != null ? otherSample.shootCooldownTime : -1f;
            var squadWalk = squadSample != null ? squadSample.walkSpeed : -1f;
            var otherWalk = otherSample != null ? otherSample.walkSpeed : -1f;
            var key = $"{squadCd:0.###}|{otherCd:0.###}|{squadWalk:0.###}|{otherWalk:0.###}";
            if (key == _squadCompare)
                return;
            _squadCompare = key;
            var knightName = squadSample != null && squadSample._knight != null ? squadSample._knight.name : "none";
            RogueLog.Info($"[knight] squad {(squadSample != null ? squadSample.name : "none")} cd={squadCd:0.###} walk={squadWalk:0.###} knight={knightName}"
                + $" | other {(otherSample != null ? otherSample.name : "none")} cd={otherCd:0.###} walk={otherWalk:0.###}");
        }

        private static void ApplyKnights(RogueStats s)
        {
            var knights = GameAccess.FindAll<Knight>();
            EliteUnits.Balance(knights, EliteKind.Paladin, s.Paladins ? knights.Length : 0);
            var clamp = !HarvestBond.RestorePending;
            Knight sample = null;
            foreach (var k in knights)
            {
                if (k == null)
                    continue;
                if (sample == null)
                    sample = k;
                ApplyKnight(k, s, clamp);
            }
            if (sample != null && s.SquadMovePct > 0f)
            {
                var key = $"kw|{sample._walkSpeed:0.###}|{s.SquadMovePct:0.###}";
                if (key != _knightWalk)
                {
                    _knightWalk = key;
                    RogueLog.Info($"[knight] walk={sample._walkSpeed:0.###} run={sample._runSpeed:0.###} squadMove=+{s.SquadMovePct * 100f:0}%");
                }
            }
        }

        /// <summary>
        /// Cooldown, attack / portal damage (+ the 特殊金币 bonus) and the purse capacity of one knight or squire.
        /// Also called right after the game rewrites those fields (OnEnable, statue buff, promotion, demotion).
        /// </summary>
        public static void ApplyKnight(Knight k, RogueStats s, bool clampCoins)
        {
            var b = GetBase(k, () => new float[] { k._slashCooldown, k._portalDamage, k._attackDamage });
            var extra = HarvestBond.AttackBonus(k);
            k._slashCooldown = b[0] * s.KnightCooldownMult * AttackSpeedFactor * BlessingStack.TimeFactor(Statue.Deity.Knight, s) / Mathf.Max(0.1f, 1f + s.SquadAtkPct);
            k._portalDamage = Mathf.Max(1, Mathf.RoundToInt(b[1] * s.KnightPortalDamageMult)) + extra;
            k._attackDamage = (int)b[2] + extra + (Promotions.IsPromoted(k.gameObject) ? 1 : 0);
            var squadMove = s.SquadMovePct > 0f ? 1f + s.SquadMovePct : 1f;
            ScaleStoredMove(k.GetInstanceID(), k._walkSpeed, k._runSpeed, PageFactor(s, k.transform.position.x) * squadMove,
                v => k._walkSpeed = v, v => k._runSpeed = v);
            ApplyPurse(k, clampCoins);
        }

        public const int MinKnightPurse = 2;
        /// <summary>Every vanilla knight / squire prefab has <c>_statueBuffMaxCoins</c> = purse capacity + 3 (调研 1.1).</summary>
        private const int StatueBuffCoins = 3;
        private static readonly Dictionary<IntPtr, int> LoggedPurse = new();
        private static readonly Dictionary<int, (float walk, float run)> MoveBase = new();
        private static string _squadCompare;
        private static string _knightWalk;

        private static void ScaleArcherMove(Archer a, float mult)
        {
            if (!MoveBase.TryGetValue(a.GetInstanceID(), out var b))
            {
                b = (a.walkSpeed, a.runSpeed);
                MoveBase[a.GetInstanceID()] = b;
            }
            a.walkSpeed = b.walk * mult;
            a.runSpeed = b.run * mult;
        }

        /// <summary>传令官：离任一君主 10 格以内 ×1.15，白天黑夜相同。没开卡时是 1。</summary>
        internal static float PageFactor(RogueStats s, float x)
        {
            if (s == null || !s.PageAura)
                return 1f;
            var best = float.MaxValue;
            var player = GameAccess.MainPlayer();
            if (player != null)
                best = Mathf.Abs(player.transform.position.x - x);
            try
            {
                var other = GameAccess.Kingdom != null ? GameAccess.Kingdom.playerTwo : null;
                if (other != null)
                    best = Mathf.Min(best, Mathf.Abs(other.transform.position.x - x));
            }
            catch { }
            return best <= 10f ? 1.15f : 1f;
        }

        private static void ScaleStoredMove(int id, float walk, float run, float mult, Action<float> setWalk, Action<float> setRun)
        {
            if (!MoveBase.TryGetValue(id, out var b))
            {
                b = (walk, run);
                MoveBase[id] = b;
            }
            if (Mathf.Abs(mult - 1f) < 0.001f && b.walk == walk && b.run == run)
                return;
            setWalk(b.walk * mult);
            setRun(b.run * mult);
        }

        public static void DebugPage()
        {
            if (!RunManager.HasRun || GameAccess.MainPlayer() == null)
                return;
            var s = RunManager.Stats;
            var was = s.PageAura;
            var px = GameAccess.MainPlayer().transform.position.x;
            Archer near = null;
            Archer far = null;
            foreach (var a in GameAccess.FindAll<Archer>())
            {
                if (a == null)
                    continue;
                var d = Mathf.Abs(a.transform.position.x - px);
                if (d <= 10f && near == null)
                    near = a;
                else if (d > 10f && far == null)
                    far = a;
            }
            s.PageAura = true;
            var nearF = PageFactor(s, px);
            var farF = PageFactor(s, px + 30f);
            float before = 0, after = 0;
            if (near != null)
            {
                before = near.walkSpeed;
                ScaleArcherMove(near, (s.SquadMovePct > 0f && near._knight != null ? 1f + s.SquadMovePct : 1f) * PageFactor(s, near.transform.position.x));
                after = near.walkSpeed;
            }
            s.PageAura = was;
            if (near != null)
                ScaleArcherMove(near, (s.SquadMovePct > 0f && near._knight != null ? 1f + s.SquadMovePct : 1f) * PageFactor(s, near.transform.position.x));
            var card = UpgradeCatalog.Get("crown_page") != null;
            RogueLog.Info($"[page] near={nearF:0.00} far={farF:0.00} walk {before:0.00}->{after:0.00} restored={(near != null ? near.walkSpeed : -1f):0.00} card={card} farArcher={(far != null)}");
        }

        /// <summary>
        /// A knight's health is its purse (调研 1.2): capacity = vanilla (statue buff included) × 脆墙 (rounded, at least 2) + 特殊金币 bonus;
        /// <c>payTaxesAbove</c> follows, otherwise the extra coins would be paid to the monarch as taxes.
        /// </summary>
        private static void ApplyPurse(Knight k, bool clampCoins)
        {
            var w = k.Wallet;
            if (w == null)
                return;
            var vanilla = (k.statueBuffActive ? k._statueBuffMaxCoins : k._statueBuffMaxCoins - StatueBuffCoins) + BlessingStack.KnightCoinExtra(RunManager.Stats);
            if (vanilla <= 0)
                return;
            var mult = DifficultyManager.WallHpMult;
            var scaled = mult < 0.999f ? Mathf.Max(MinKnightPurse, Mathf.RoundToInt(vanilla * mult)) : vanilla;
            var life = RunManager.Stats.KnightLifeMult + (Promotions.IsPromoted(k.gameObject) ? 0.3f : 0f);
            if (life > 1.001f)
                scaled = Mathf.Max(MinKnightPurse, Mathf.RoundToInt(scaled * life));
            var cap = scaled + HarvestBond.CapBonus(k);
            if (w.TotalCapacity != cap || w.payTaxesAbove != cap)
            {
                var before = w.TotalCapacity;
                w.TotalCapacity = cap;
                w.payTaxesAbove = cap;
                if (w.Coins < cap)
                    w.CanGrabCoins = true;
                if (scaled < vanilla)
                    DifficultyManager.NoteFirst(CrownKind.WallHp, $"{k.name} purse {vanilla} -> {scaled} (x{mult:0.##})");
                if (!LoggedPurse.TryGetValue(k.Pointer, out var logged) || logged != cap)
                {
                    LoggedPurse[k.Pointer] = cap;
                    if (Plugin.LogDifficulty.Value || cap != vanilla)
                        RogueLog.Info($"[knight] {k.name} purse cap {before} -> {cap} (vanilla {vanilla}{(k.statueBuffActive ? " statue" : "")}, x{mult:0.##}, special +{cap - scaled})");
                }
            }
            if (clampCoins && w.Coins > cap)
            {
                RogueLog.Info($"[knight] {k.name} coins {w.Coins} -> {cap} (over the purse cap)");
                w.SetCurrency(CurrencyType.Coins, cap);
            }
        }

        /// <summary>脆墙 (crown 11/15): wall max HP × <see cref="DifficultyManager.WallHpMult"/> (knights: <see cref="ApplyPurse"/>).</summary>
        private static void ApplyWalls()
        {
            var hp = DifficultyManager.WallHpMult * RunManager.Stats.WallLifeMult;
            var walls = GameAccess.FindWalls();
            if (Math.Abs(RunManager.Stats.WallLifeMult - 1f) > 0.01f)
                RogueLog.Info($"[wall] life x{RunManager.Stats.WallLifeMult:0.##} applied x{hp:0.##} walls={(walls == null ? 0 : walls.Length)}");
            KingdomEffects.Remember(walls);
            foreach (var w in walls)
                if (w != null)
                    ScaleMaxHp(w._damageable != null ? w._damageable : w.GetComponent<Damageable>(), hp, "Wall");
        }

        /// <summary>
        /// Max HP of <paramref name="d"/> = vanilla × mult (rounded, at least 1). Keyed by the Damageable so it never clashes with the owner's own base values;
        /// base[0] = vanilla max HP, base[1] = max HP currently applied, so a change heals the difference in or clamps the current HP down.
        /// </summary>
        private static void ScaleMaxHp(Damageable d, float mult, string what)
        {
            if (d == null || d.isDead || !d.useHitPoints)
                return;
            var v = GetBase(d, () => new float[] { d.initialHitPoints, d.initialHitPoints });
            var target = Mathf.Max(1, Mathf.RoundToInt(v[0] * mult));
            var applied = (int)v[1];
            if (target == applied)
                return;
            d.initialHitPoints = target;
            d.hitPoints = target > applied ? d.hitPoints + (target - applied) : Mathf.Min(d.hitPoints, target);
            v[1] = target;
            if (target < (int)v[0])
                DifficultyManager.NoteFirst(CrownKind.WallHp, $"{what} {d.name} max HP {(int)v[0]} -> {target} (x{mult:0.##})");
            if (Plugin.LogDifficulty.Value)
                RogueLog.Info($"[difficulty] {what} {d.name} max HP {applied} -> {target} (base {(int)v[0]})");
        }

        /// <summary>
        /// Attack cooldowns of the other fighters (berserkers are handled with their health in <see cref="ApplyMapUnits"/>);
        /// catapult crank and ballista reload also take 守城工事.
        /// </summary>
        private static void ApplyFighters(RogueStats s, int part)
        {
            var reload = (1f + s.SiegeReloadPct) / AttackSpeedFactor;
            if (part == 0)
            {
            foreach (var c in GameAccess.FindAll<Catapult>())
            {
                if (c == null)
                    continue;
                var b = GetBase(c, () => new[] { c.crankRate });
                c.crankRate = b[0] * reload;
            }
            return;
            }
            if (part == 1)
            {
            foreach (var bal in GameAccess.FindAll<Ballista>())
            {
                if (bal == null)
                    continue;
                var b = GetBase(bal, () => new float[] { bal.reloadWork });
                bal.reloadWork = Mathf.Max(1, Mathf.RoundToInt(b[0] / reload));
            }
            return;
            }
            if (part == 2)
            {
            foreach (var n in GameAccess.FindAll<Ninja>())
            {
                if (n == null)
                    continue;
                var b = GetBase(n, () => new[] { n._strikeCooldown });
                n._strikeCooldown = b[0] * AttackSpeedFactor;
            }
            return;
            }
            foreach (var p in GameAccess.FindAll<Pikeman>())
            {
                if (p == null)
                    continue;
                var r = p._attackCooldown;
                var b = GetBase(p, () => new[] { r.min, r.max });
                r.min = b[0] * AttackSpeedFactor;
                r.max = b[1] * AttackSpeedFactor;
                p._attackCooldown = r;
                ScaleStoredMove(p.GetInstanceID(), p._runSpeed, p._runSpeed, PageFactor(s, p.transform.position.x),
                    _ => { }, v => p._runSpeed = v);
            }
        }

        private static void ApplyCivilians(RogueStats s, int part)
        {
            if (part == 0)
            {
            var farmers = 0;
            foreach (var f in GameAccess.FindAll<Farmer>())
            {
                if (f == null)
                    continue;
                farmers++;
                var b = GetBase(f, () => new float[] { f._attackDamage, f._farmTime, f._forageTime });
                f._attackDamage = (int)b[0];
                var farm = BlessingStack.TimeFactor(Statue.Deity.Farmer, s);
                f._farmTime = b[1] * farm;
                f._forageTime = b[2] * farm;
                ScaleStoredMove(f.GetInstanceID(), f._walkSpeed, f._runSpeed, PageFactor(s, f.transform.position.x) * Seasons.Move,
                    v => f._walkSpeed = v, v => f._runSpeed = v);
            }
            FarmerCount = farmers;
            return;
            }
            foreach (var w in GameAccess.FindAll<Worker>())
            {
                if (w == null)
                    continue;
                var b = GetBase(w, () => new[] { w.attackDamage, w.workTime, w.walkSpeed, w.runSpeed });
                w.attackDamage = (int)b[0];
                var move = (1f + Mathf.Max(0f, s.CivilianMovePct)) * PageFactor(s, w.transform.position.x) * Seasons.Move;
                var shore = VoyageEffects.RushOn ? 2f : 1f;
                // 其他工时减免合计最多 -30%（工时不低于原版的 70%）。协同施工不改个人工时，只放宽工地上限。夏天工作再快 20%，秋天再慢 10%，四季乘在减免封顶之外。
                var work = Mathf.Max(0.7f, s.WorkerWorkTimeMult) * Seasons.WorkTime;
                var elite = Promotions.IsPromoted(w.gameObject) ? 1.3f : 1f;
                w.workTime = b[1] * work * BlessingStack.TimeFactor(Statue.Deity.Worker, s) / elite;
                w.walkSpeed = b[2] * BlessingStack.SpeedFactor("Worker.walkSpeed", Statue.Deity.Worker, s) * elite * move * shore;
                w.runSpeed = b[3] * BlessingStack.SpeedFactor("Worker.runSpeed", Statue.Deity.Worker, s) * elite * move * shore;
            }
        }

        private static void ApplyFarmlands(RogueStats s, int part)
        {
            if (part == 0)
            {
            var lands = GameAccess.FindAll<Farmland>().Where(f => f != null).ToList();
            FarmlandCount = lands.Count;
            // 丰收祭典等正向加产：每块田按加成轮流 +1，全图额外金币合计不超过 9。减产（饥荒）不走这个上限。
            var bonus = s.FarmYieldBonus;
            var extra = bonus > 0 ? new int[lands.Count] : null;
            var logCap = LogFarmCap;
            LogFarmCap = false;
            if (extra != null)
            {
                var budget = 9;
                for (var guard = 0; budget > 0 && guard < 12; guard++)
                {
                    var progressed = false;
                    for (var i = 0; i < lands.Count && budget > 0; i++)
                    {
                        if (extra[i] >= bonus)
                            continue;
                        extra[i]++;
                        budget--;
                        progressed = true;
                    }
                    if (!progressed)
                        break;
                }
                if (logCap)
                    RogueLog.Info($"[farm] cap bonus={bonus} fields={lands.Count} extras=[{string.Join(",", extra)}] sum={extra.Sum()}");
            }
            else if (logCap)
                RogueLog.Info($"[farm] cap bonus={bonus} fields={lands.Count} extras=[] sum=0");
            for (var i = 0; i < lands.Count; i++)
            {
                var f = lands[i];
                var b = GetBase(f, () => new float[] { f.coinYield });
                var add = extra != null ? extra[i] : bonus;
                var yield = Seasons.ScaleCoins(Mathf.Max(0, Mathf.RoundToInt(((int)b[0] + add) * s.FarmYieldMult)), Seasons.FarmIncome);
                if (bonus < 0)
                    yield = Mathf.Max(1, yield); // 饥荒 curse never zeroes a farm
                f.coinYield = yield; // 薄田 is rolled per harvest in DifficultyHooks.Farm_Prefix
            }
            BlessingStack.ApplyFarmlands(s, lands);
            return;
            }
            if (part == 1)
            {
            foreach (var c in GameAccess.FindAll<BeggarCamp>())
            {
                if (c == null)
                    continue;
                var b = GetBase(c, () => new float[] { c.maxBeggars });
                var target = (int)b[0] + s.BeggarsPerDawn;
                if (c.maxBeggars != target)
                {
                    RogueLog.Info($"BeggarCamp {c.name} maxBeggars {c.maxBeggars} -> {target}");
                    c.maxBeggars = target;
                }
            }
            return;
            }
            // 沃土：第 1 层只给从左往右第一座农舍 +1 块田，第 2 层再给第二座。不会叠在同一座上。
            var houses = GameAccess.FindAll<Farmhouse>().Where(h => h != null).OrderBy(h => h.transform.position.x).ToList();
            for (var i = 0; i < houses.Count; i++)
            {
                var h = houses[i];
                var b = GetBase(h, () => new float[] { h.maxFarmlands });
                var add = i < s.ExtraFarmlandsPerFarmhouse ? 1 : 0;
                var target = (int)b[0] + add;
                if (h.maxFarmlands != target)
                {
                    RogueLog.Info($"Farmhouse {h.name} maxFarmlands {h.maxFarmlands} -> {target} (house {i + 1}, soil {s.ExtraFarmlandsPerFarmhouse})");
                    h.maxFarmlands = target;
                }
            }
            BlessingStack.ApplyFarmhouses(s, houses);
        }

        private static void ApplyWildlife(RogueStats s)
        {
            foreach (var d in GameAccess.FindAll<Deer>())
            {
                if (d == null)
                    continue;
                var baseCoins = DeerVanilla();
                var coins = Seasons.ScaleCoins(Mathf.Max(0, Mathf.RoundToInt((baseCoins + s.DeerCoinBonus) * s.DeerCoinMult * VoyageEffects.HuntGoldMult)), Seasons.HuntIncome);
                if (d.numCoinsDropped != coins)
                {
                    RogueLog.Info($"Deer {d.gameObject.name} coins {d.numCoinsDropped} -> {coins} (base {baseCoins})");
                    d.numCoinsDropped = coins;
                }
            }
        }

        private static int DeerVanilla()
        {
            if (_vanillaDeerCoins >= 0)
                return _vanillaDeerCoins;
            foreach (var prefab in Resources.FindObjectsOfTypeAll<Deer>())
            {
                if (prefab == null || prefab.gameObject.scene.IsValid())
                    continue;
                _vanillaDeerCoins = Mathf.Max(1, prefab.numCoinsDropped);
                return _vanillaDeerCoins;
            }
            _vanillaDeerCoins = 1;
            return 1;
        }

        /// <summary>Field-based effects of the map-bound siege cards: berserker health and attack cooldown.</summary>
        private static void ApplyMapUnits(RogueStats s)
        {
            foreach (var b in GameAccess.FindAll<Berserker>())
            {
                if (b == null)
                    continue;
                var d = b.damageable != null ? b.damageable : b.GetComponent<Damageable>();
                if (d == null || d.isDead)
                    continue;
                // base[0] = vanilla max HP, base[1] = max HP currently applied (so the delta can be healed in / clamped out), base[2] = attack cooldown.
                var v = GetBase(b, () => new float[] { d.initialHitPoints, d.initialHitPoints, b.attackCooldown });
                b.attackCooldown = v[2] * AttackSpeedFactor;
                var target = Mathf.Max(1, Mathf.RoundToInt(v[0] * s.BerserkerHpMult));
                var applied = (int)v[1];
                if (target == applied)
                    continue;
                d.initialHitPoints = target;
                d.hitPoints = target > applied ? d.hitPoints + (target - applied) : Mathf.Min(d.hitPoints, target);
                v[1] = target;
                RogueLog.Info($"Berserker {b.name} max HP {applied} -> {target} (base {(int)v[0]})");
            }
        }

        private static void SetIfDiff(float current, float want, Action<float> set)
        {
            if (Mathf.Abs(current - want) > 0.001f)
                set(want);
        }

        /// <summary>Prefab walk/run from the unit table, so a save that kept a trial speed (2.1 / 4.2) is put back.</summary>
        private static bool PrefabSpeed(Steed steed, out float walk, out float run)
        {
            walk = run = 0f;
            var n = steed != null ? steed.name : null;
            if (string.IsNullOrEmpty(n))
                return false;
            if (n.IndexOf("Stamina", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2f; run = 3.2f; return true; }
            if (n.IndexOf("Burst", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2f; run = 4.3f; return true; }
            if (n.IndexOf("Fast", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2f; run = 4f; return true; }
            if (n.IndexOf("Warhorse", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2f; run = 3f; return true; }
            if (n.IndexOf("Reindeer", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 1.5f; run = 3.6f; return true; }
            if (n.IndexOf("Sleipnir", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2.2f; run = 4.4f; return true; }
            if (n.IndexOf("Griffin", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2f; run = 4.3f; return true; }
            if (n.IndexOf("Horse", StringComparison.OrdinalIgnoreCase) >= 0) { walk = 2f; run = 3.6f; return true; }
            return false;
        }

        internal static bool DebugNoSteedStamina;

        private static void ApplySteeds(RogueStats s)
        {
            foreach (var p in GameAccess.ActivePlayers())
            {
                var steed = p.steed;
                if (steed == null)
                    continue;
                var speed = Mathf.Max(1f, s.SteedSpeedMult) * (VoyageEffects.RushOn ? 1.3f : 1f);
                var b = GetBase(steed, () => new[]
                {
                    steed.walkSpeed, steed.runSpeed, steed.walkStaminaRate, steed.runStaminaRate,
                    steed.forestSpeedMultiplier, steed.eatFullStaminaDelay,
                });
                var walkBase = b[0];
                var runBase = b[1];
                if (PrefabSpeed(steed, out var pw, out var pr))
                {
                    walkBase = pw;
                    runBase = pr;
                }
                var walk = walkBase * speed;
                var run = runBase * speed;
                if (Mathf.Abs(steed.walkSpeed - walk) > 0.001f || Mathf.Abs(steed.runSpeed - run) > 0.001f)
                    RogueLog.Info($"[steed] {steed.name} walk {steed.walkSpeed:0.00}->{walk:0.00} run {steed.runSpeed:0.00}->{run:0.00} (x{speed:0.00})");
                SetIfDiff(steed.walkSpeed, walk, v => steed.walkSpeed = v);
                SetIfDiff(steed.runSpeed, run, v => steed.runSpeed = v);
                var walkDrain = DebugNoSteedStamina ? 0f : b[2] * s.SteedStaminaMult;
                var runDrain = DebugNoSteedStamina ? 0f : b[3] * s.SteedStaminaMult;
                SetIfDiff(steed.walkStaminaRate, walkDrain, v => steed.walkStaminaRate = v);
                SetIfDiff(steed.runStaminaRate, runDrain, v => steed.runStaminaRate = v);
                var forest = s.SteedForestBoost > 0f ? Mathf.Max(1f, b[4]) : b[4];
                SetIfDiff(steed.forestSpeedMultiplier, forest, v => steed.forestSpeedMultiplier = v);
                SetIfDiff(steed.eatFullStaminaDelay, b[5] * s.SteedRestMult, v => steed.eatFullStaminaDelay = v);
            }
        }

        public static void ApplyDiscount(Payable p, RogueStats s)
        {
            if (p == null)
                return;
            var ptr = KeyOf(p);
            if (!Prices.TryGetValue(ptr, out var entry))
            {
                var shield = p.TryCast<PayableShield>() != null;
                var shop = shield || p.TryCast<PayableShop>() != null || p.TryCast<PayableWorkshop>() != null;
                entry = new PriceEntry
                {
                    Shop = shop,
                    Shield = shield,
                    NpcShield = IsNpcShieldShop(p),
                    Siege = IsSiegePayable(p),
                    Eligible = shop
                               || p.TryCast<PayableUpgrade>() != null
                               || p.TryCast<CitizenHousePayable>() != null
                               || p.TryCast<PayableWorkshopBarrel>() != null,
                };
                Prices[ptr] = entry;
            }
            if (!entry.Eligible)
                return;

            var current = p.Price;
            if (current != entry.LastSet)
                entry.Original = current;
            if (entry.Original <= 0)
                return;
            if (entry.NpcShield && MapUnits.Biome == MapUnits.Norselands)
            {
                if (current != entry.Original)
                {
                    p.Price = entry.Original;
                    RogueLog.Info($"[prices] norse shield {p.name} kept at {entry.Original} (was {current})");
                }
                entry.LastSet = entry.Original;
                return;
            }
            var add = DifficultyManager.PriceAdd;
            if (entry.Original <= 1 && add <= 0)
            {
                if (current != entry.Original)
                    p.Price = entry.Original;
                entry.LastSet = entry.Original;
                return;
            }

            var discount = s.PriceDiscount;
            if (entry.Shop)
                discount += s.ShopDiscount;
            if (IsCastlePayable(p))
                discount += s.CastleDiscount;
            if (entry.Siege && !s.NoDiscounts)
                discount += s.SiegePriceCut;
            discount = Mathf.Clamp(discount - s.PriceSurcharge, -0.5f, 0.75f);
            var cut = (entry.Shield ? s.ShieldPriceCut : 0) + BondEffects.SupplyCut(s);
            var target = Mathf.Abs(discount) > 0.001f || cut > 0 || add > 0
                ? Mathf.Max(1, Mathf.FloorToInt((entry.Original + add) * (1f - discount) + 0.5001f) - cut)
                : entry.Original;
            if (add > 0)
                DifficultyManager.NoteFirst(CrownKind.Price, $"{p.name} {entry.Original} -> {target} (+{add}, discount {discount:0.##})");
            if (target != current)
                p.Price = target;
            entry.LastSet = target;
        }

        public static void DumpPrices()
        {
            var all = GameAccess.Mgr?.payables?.AllPayables;
            if (all == null)
                return;
            var parts = new List<string>();
            for (var i = 0; i < all.Length; i++)
            {
                var p = all[i];
                if (p == null || !Prices.TryGetValue(KeyOf(p), out var e) || !e.Eligible)
                    continue;
                var tag = (e.Siege ? "攻" : "") + (e.NpcShield ? "盾" : e.Shield ? "骑" : e.Shop ? "店" : IsCastlePayable(p) ? "堡" : "");
                parts.Add($"{p.name}{tag}@{p.transform.position.x:0} {e.Original}->{p.Price}");
            }
            RogueLog.Info("[prices] " + string.Join("; ", parts));
        }

        private static bool IsNpcShieldShop(Payable p)
        {
            var sided = p.TryCast<PayableSidedShop>();
            if (sided == null)
                return false;
            if (sided.shopType == PayableShop.UnsidedShopType.ShieldShop)
                return true;
            var type = sided.SidedShopType;
            return type == PayableShop.ShopType.ShieldShopLeft || type == PayableShop.ShopType.ShieldShopRight;
        }

        private static bool IsSiegePayable(Payable p)
        {
            try
            {
                if (p.TryCast<PayableWorkshop>() != null || p.TryCast<PayableWorkshopBarrel>() != null)
                    return true;
                var item = p.TryCast<PayableShop>()?.itemPrefab;
                if (item != null && item.name.IndexOf("pike", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                var next = p.TryCast<PayableUpgrade>()?.nextPrefab;
                return next != null && next.GetComponentInChildren<Ballista>(true) != null;
            }
            catch { return false; }
        }

        private static bool IsCastlePayable(Payable p)
        {
            try
            {
                var castle = GameAccess.Kingdom?.castle?._payableUpgrade;
                return castle != null && castle.Pointer == p.Pointer;
            }
            catch { return false; }
        }
    }
}
