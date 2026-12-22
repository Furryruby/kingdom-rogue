using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Harmony side of the difficulty manager and the K8/K9 negative effects: enemy count/growth (EnemyManager.AddEnemies), blood-moon interval
    /// (LandData.GetDayTypeForDay, which Director.HandleOnDayStart reads: DayType.bossDay starts the red moon), enemy health and cave upgrades
    /// (EnemyBlueprint.Instantiate, every enemy spawn goes through it), enemy and friendly fighter speed (Mover speed setters), farm gold and
    /// farm speed (Farmland.ReceiveFarming) and the campaign win (Game.DefeatGreed). Values come from <see cref="DifficultyManager"/> / <see cref="NegativeEffects"/>.
    /// Research: docs/调研/v3调研_难度.md.
    /// </summary>
    internal static class DifficultyHooks
    {
        public static void Patch(Harmony harmony)
        {
            Try("EnemyManager.Awake", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.Awake));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Awake_Postfix)));
            });
            Try("EnemyManager.AddEnemies", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.AddEnemies));
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(AddEnemies_Prefix)),
                    postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(AddEnemies_Postfix)));
            });
            Try("EnemyManager.GetEnemies", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.GetEnemies), new[] { typeof(Wave), typeof(int), typeof(int), typeof(int), typeof(bool) });
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(GetEnemies_Postfix)));
            });
            Try("Troll.PickupLoot", () =>
                harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.PickupLoot)), prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(PickupLoot_Prefix))));
            Try("Troll.ApplyData", () =>
                harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.ApplyData)),
                    prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(TrollApplyData_Prefix)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(TrollApplyData_Postfix))));
            Try("Troll.HandleOnDeath", () =>
                harmony.Patch(AccessTools.Method(typeof(Troll), nameof(Troll.HandleOnDeath)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(TrollDeath_Postfix))));
            Try("Director.GetSeasonFromDay", () => Seasons.Patch(harmony));
            // Portal guard waves (N9–N11) are patched from Plugin via PortalGuard.Patch.
            Try("EnemyManager.SpawnWave", () =>
            {
                var m = AccessTools.Method(typeof(EnemyManager), nameof(EnemyManager.SpawnWave));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(SpawnWave_Postfix)));
            });
            Try("LandData.GetDayTypeForDay", () =>
            {
                var m = AccessTools.Method(typeof(CycleData.LandData), nameof(CycleData.LandData.GetDayTypeForDay));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(DayType_Postfix)));
            });
            Try("Game.DefeatGreed", () =>
            {
                var m = AccessTools.Method(typeof(Game), nameof(Game.DefeatGreed));
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(DefeatGreed_Postfix)));
            });
            Try("EnemyBlueprint.Instantiate", () =>
            {
                var m = AccessTools.Method(typeof(EnemyBlueprint), nameof(EnemyBlueprint.Instantiate));
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Instantiate_Prefix)),
                    postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Instantiate_Postfix)));
            });
            var enter = new HarmonyMethod(typeof(DifficultyHooks), nameof(CaveScope_Prefix));
            var leave = new HarmonyMethod(typeof(DifficultyHooks), nameof(CaveScope_Postfix));
            Try("CaveEnemySpawner.SpawnEnemy(bp)", () =>
                harmony.Patch(AccessTools.Method(typeof(CaveEnemySpawner), nameof(CaveEnemySpawner.SpawnEnemy), new[] { typeof(EnemyBlueprint) }),
                    prefix: enter, postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(CaveEnemy_Postfix))));
            Try("CaveEnemySpawner.SpawnEnemycluster", () =>
                harmony.Patch(AccessTools.Method(typeof(CaveEnemySpawner), nameof(CaveEnemySpawner.SpawnEnemycluster)), prefix: enter, postfix: leave));
            Try("CaveCollapseSequence.SpawnEnemy", () =>
                harmony.Patch(AccessTools.Method(typeof(CaveCollapseSequence), nameof(CaveCollapseSequence.SpawnEnemy)), prefix: enter, postfix: leave));

            var speed0 = new HarmonyMethod(typeof(DifficultyHooks), nameof(Speed0_Prefix));
            var speed1 = new HarmonyMethod(typeof(DifficultyHooks), nameof(Speed1_Prefix));
            Try("Mover.SetGoal(x)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) }), prefix: speed1));
            Try("Mover.SetGoal(go)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(GameObject), typeof(float), typeof(float), typeof(Mover.OffsetMode) }), prefix: speed1));
            Try("Mover.SetGoalNoHaglet", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalNoHaglet)), prefix: speed1));
            Try("Mover.SetGoalSpeed", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalSpeed)), prefix: speed0));
            Try("Mover.SetSpeed(s)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float) }), prefix: speed0));
            Try("Mover.SetSpeed(s,d)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float), typeof(int) }), prefix: speed0));

            Try("Farmland.ReceiveFarming", () => harmony.Patch(AccessTools.Method(typeof(Farmland), nameof(Farmland.ReceiveFarming)),
                prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Farm_Prefix)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Farm_Postfix))));
        }

        /// <summary>Once per frame from <see cref="DifficultyManager.Tick"/>: closes a cave scope a missed postfix left open and caches the speed multipliers.</summary>
        public static void ResetCaveScope()
        {
            _caveDepth = 0;
            try
            {
                _speedMult = NegativeEffects.EnemySpeedMult;
                _unitSpeedMult = DifficultyManager.UnitSpeedMult * Seasons.Move;
                Seasons.Sync();
            }
            catch
            {
                _speedMult = 1f;
                _unitSpeedMult = 1f;
            }
        }

        /// <summary>New land/scene: the mover kind cache refers to destroyed objects.</summary>
        public static void OnEnemyManagerAwake() => MoverKinds.Clear();

        private static void Try(string name, Action patch)
        {
            try { patch(); }
            catch (Exception ex) { RogueLog.Warn($"[difficulty] patch {name} failed: {ex.Message}"); }
        }

        // ───────────── EnemyManager ─────────────

        private static void Awake_Postfix(EnemyManager __instance) => DifficultyManager.OnEnemyManagerAwake(__instance);

        private static int _origDay, _newDay;
        private static float _origMult, _newMult;
        private static string _tag = "";

        /// <summary>AddEnemies(type, curve, targetDay, multiplier, list, ref log): count = curve(targetDay) × multiplier.</summary>
        private static void AddEnemies_Prefix(EnemyType __0, ref int __2, ref float __3, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __4, out int __state)
        {
            __state = -1;
            try
            {
                var crown = DifficultyManager.Active;
                var swarm = IsSmallMinion(__0) ? NegativeEffects.CountMult : 1f;
                var ratio = DifficultyManager.EquivRatio;
                if (!crown && swarm <= 1.0001f && ratio <= 1.0001f)
                {
                    ScalePortal(ref __3, __0);
                    return;
                }
                __state = __4 != null ? __4.Count : 0;
                _origDay = __2;
                _origMult = __3;

                // K28: the curve is read at the accumulated equivalent days (crown growth, R2 凶年 and coop were
                // folded in dawn by dawn), as a ratio because some waves ask for days other than today.
                if (ratio > 1.0001f && __2 > 0)
                    __2 = Math.Max(__2, Math.Min(DifficultyManager.GrowthMaxDay, Mathf.RoundToInt(__2 * ratio)));

                var tags = ratio > 1.0001f ? $" equiv{DifficultyManager.EquivDays:0.#}" : "";
                if (swarm > 1.0001f)
                    tags += $" N1x{swarm:0.0#}";
                __3 *= crown ? Plugin.EnemyCountMult.Value * swarm : swarm;
                if (_caveDepth > 0)
                {
                    var cave = DifficultyManager.CaveCountBonus;
                    if (cave > 0f)
                    {
                        __3 *= 1f + cave;
                        _caveUsedAddEnemies = true;
                        tags += $" cave+{cave:0.##}";
                    }
                }
                ScalePortal(ref __3, __0);
                _newDay = __2;
                _newMult = __3;
                _tag = tags + (RunManager.IsNight ? " night" : " day");
            }
            catch (Exception ex)
            {
                RogueLog.Debug("AddEnemies_Prefix: " + ex.Message);
            }
        }

        private static void AddEnemies_Postfix(EnemyType __0, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __4, int __state)
        {
            if (__state < 0 || (!Plugin.LogDifficulty.Value && !_tag.Contains(" N1") && !_tag.Contains(" equiv")))
                return;
            try
            {
                var added = (__4 != null ? __4.Count : 0) - __state;
                RogueLog.Info($"[difficulty] AddEnemies {__0} day {_origDay}->{_newDay} mult {_origMult:0.###}->{_newMult:0.###} -> count {added} (crown={DifficultyManager.Level}{_tag})");
            }
            catch (Exception ex) { RogueLog.Debug("AddEnemies_Postfix: " + ex.Message); }
        }

        public static bool IsCalendarBloodMoon()
        {
            try
            {
                var d = GameAccess.Director;
                return d != null && d.GetDayTypeForDay(d.CurrentDayForSpawning) == Day.DayType.bossDay;
            }
            catch { return false; }
        }

        /// <summary>调试用。为真时，下一轮蓝月结算按「昨天是恢复日、前天是血月」处理。</summary>
        internal static bool DebugForceBlue;

        /// <summary>黎明时：昨天是紧挨着定期血月的恢复日（蓝月的那天夜里已经过完）。</summary>
        public static bool IsBlueMoonMorning()
        {
            if (DebugForceBlue)
                return true;
            try
            {
                var d = GameAccess.Director;
                if (d == null)
                    return false;
                var today = d.CurrentDayForSpawning;
                if (today < 2)
                    return false;
                var yesterday = d.GetDayTypeForDay(today - 1);
                var before = d.GetDayTypeForDay(today - 2);
                return yesterday == Day.DayType.recoveryDay && before == Day.DayType.bossDay;
            }
            catch { return false; }
        }

        // ───────────── K8 N3 / K9 R7 / K9 R9: extra masked trolls, crushers and night bruisers appended to a wave ─────────────

        private static bool IsAttackWave(WaveType t) => t is WaveType.Regular or WaveType.BossWave or WaveType.Retaliation;

        private static void GetEnemies_Postfix(Wave __0, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __result)
        {
            if (HitchProbe.On)
                HitchProbe.EnemyCalls++;
            try
            {
                if (PortalGuard.InWave && __0 != null && PortalGuard.IsGuardWave(__0.type))
                {
                    PortalGuard.Scale(__result, __0);
                    return;
                }
                if (__result == null || __result.Count == 0 || __0 == null || !IsAttackWave(__0.type))
                    return;
                var masked = NegativeEffects.ExtraMasked;
                var night = GameAccess.Director != null && !GameAccess.Director.IsDaytime;
                var bruisers = night ? NegativeEffects.BruisersLeftTonight() : 0;
                var crushers = 0;
                if (NegativeEffects.ExtraCrushers > 0)
                {
                    var hasCrusher = false;
                    for (var i = 0; i < __result.Count; i++)
                        if (__result[i] != null && __result[i].type == EnemyType.Crusher)
                            hasCrusher = true;
                    if (hasCrusher || RunManager.IsRedMoon || IsCalendarBloodMoon())
                        crushers = NegativeEffects.ExtraCrushers;
                }
                if (masked <= 0 && crushers <= 0 && bruisers <= 0)
                    return;
                var sample = __result[0];
                var added = new List<string>();
                bool Append(EnemyType type, int n)
                {
                    if (n <= 0 || !HasPrefab(type))
                        return false;
                    for (var i = 0; i < n; i++)
                        __result.Add(new EnemyBlueprint(type, sample.waveID) { waveType = sample.waveType, trollRetreatAtDawn = sample.trollRetreatAtDawn });
                    added.Add($"{type}+{n}");
                    return true;
                }
                Append(EnemyType.TrollMedium, masked);
                Append(EnemyType.Crusher, crushers);
                if (Append(EnemyType.ToughTroll, bruisers))
                    NegativeEffects.BruisersSent(bruisers);
                if (added.Count > 0)
                    RogueLog.Info($"[negative] wave {__0.name} ({__0.type}): {string.Join(" ", added)} -> {__result.Count} enemies");
            }
            catch (Exception ex) { RogueLog.Debug("GetEnemies_Postfix: " + ex.Message); }
        }

        // ───────────── K35 R3 掠夺: a small troll has to grab n more coins before it turns back ─────────────

        /// <summary>Troll instance id -> coins it swallowed (dropped again on death). Not saved: a reload forgets them.</summary>
        private static readonly Dictionary<int, int> Swallowed = new();
        private static bool _trollRestoring;

        private static void TrollApplyData_Prefix() => _trollRestoring = true;
        private static void TrollApplyData_Postfix() => _trollRestoring = false;

        /// <summary>
        /// Troll.PickupLoot (vanilla): with no loot yet and a droppable an enemy may take, it parents the coin to the troll as its loot, and
        /// ShouldRetreat (loot != null) sends it home. R3 makes the first n coin grabs of a TrollWeak / TrollMedium vanish instead, so the troll
        /// keeps attacking; a save restore (ApplyData) gives the troll back what it carried and is left alone.
        /// </summary>
        private static bool PickupLoot_Prefix(Troll __instance, Droppable __0)
        {
            try
            {
                var n = NegativeEffects.ExtraPlunder;
                if (n <= 0 || _trollRestoring || __instance == null || __0 == null || __instance.loot != null || !GameAccess.HasAuthority)
                    return true;
                if (__instance.Type != EnemyType.TrollWeak && __instance.Type != EnemyType.TrollMedium)
                    return true;
                var coin = __0.TryCast<DroppableCurrency>();
                if (coin == null || coin.CurrencyType != CurrencyType.Coins || !__0.CanBePickedUpByEnemy())
                    return true;
                var id = __instance.gameObject.GetInstanceID();
                Swallowed.TryGetValue(id, out var k);
                if (k >= n)
                    return true;
                Swallowed[id] = ++k;
                __instance.StopTrackingLoot();
                Pool.DespawnOrDestroy(coin.gameObject, 0f);
                RogueLog.Info($"[negative] R3 掠夺: troll swallowed coin {k}/{n} ({__instance.Type} @{__instance.transform.position.x:F0}, drops {k} on death)");
                return false;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("PickupLoot_Prefix: " + ex.Message);
                return true;
            }
        }

        /// <summary>The swallowed coins come back out where the troll dies (vanilla DropLoot drops what it carries).</summary>
        private static void TrollDeath_Postfix(Troll __instance)
        {
            try
            {
                if (__instance == null || Swallowed.Count == 0)
                    return;
                var id = __instance.gameObject.GetInstanceID();
                if (!Swallowed.TryGetValue(id, out var k))
                    return;
                Swallowed.Remove(id);
                if (k <= 0 || !GameAccess.HasAuthority)
                    return;
                GameAccess.DropCoin(__instance.transform.position, k, selfDropped: true);
                RogueLog.Info($"[negative] R3 掠夺: troll died, dropped {k} swallowed coin(s) @{__instance.transform.position.x:F0}");
            }
            catch (Exception ex) { RogueLog.Debug("TrollDeath_Postfix: " + ex.Message); }
        }

        /// <summary>Pooled trolls are reused: a fresh spawn starts with an empty belly.</summary>
        private static void ForgetSwallowed(Enemy e)
        {
            if (Swallowed.Count == 0)
                return;
            Swallowed.Remove(e.gameObject.GetInstanceID());
            if (Swallowed.Count > 256)
                Swallowed.Clear();
        }

        // ───────────── K9 R10 传送门增生: extra waves from the far side ─────────────

        private sealed class PendingWave
        {
            public Wave Wave;
            public int TargetDay, MultiplierDay, DaysOnIsland;
            public Side Side;
            public float Due;
        }

        private static readonly List<PendingWave> Pending = new();

        private static void SpawnWave_Postfix(Wave __0, int __1, int __2, int __3, Side __4, bool __result)
        {
            try
            {
                if (!__result || _portalSpawning || __0 == null || __0.type != WaveType.Regular)
                    return;
                if (NegativeEffects.PortalWavesTonight != 0 || NegativeEffects.ExtraPortalWaves <= 0)
                    return;
                var n = NegativeEffects.ExtraPortalWaves;
                NegativeEffects.PortalWavesTonight = n;
                for (var i = 0; i < n; i++)
                    Pending.Add(new PendingWave
                    {
                        Wave = __0, TargetDay = __1, MultiplierDay = __2, DaysOnIsland = __3, Side = FarSide(),
                        Due = Time.time + 15f + 10f * i,
                    });
                RogueLog.Info($"[negative] R10 portal waves queued: {n} x {__0.name} day {__1} side {FarSide()}");
            }
            catch (Exception ex) { RogueLog.Debug("SpawnWave_Postfix: " + ex.Message); }
        }

        /// <summary>Spawns due extra waves (game time, so a paused game waits).</summary>
        public static void Tick()
        {
            FinishCaveWatch();
            WorkWatch.Tick();
            PortalGuard.TickCleanup();
            PortalGuard.TickCooldowns();
            if (Pending.Count == 0 || !GameAccess.IsPlaying)
                return;
            var em = GameAccess.Mgr?.enemies;
            if (em == null)
                return;
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var p = Pending[i];
                if (Time.time < p.Due)
                    continue;
                Pending.RemoveAt(i);
                _portalSpawning = true;
                _portalScale = PortalWaveScale;
                try
                {
                    var ok = em.SpawnWave(p.Wave, p.TargetDay, p.MultiplierDay, p.DaysOnIsland, p.Side, true);
                    RogueLog.Info($"[negative] R10 portal wave spawned: {p.Wave?.name} side {p.Side} ok={ok} count x{_portalScale:0.00}");
                    if (ok)
                        RunManager.Push("传送门增生：远处又涌来大约两成的一波敌人", new Color(0.95f, 0.3f, 0.35f), 5f);
                }
                catch (Exception ex) { RogueLog.Warn("R10 portal wave failed: " + ex.Message); }
                finally { _portalSpawning = false; _portalScale = 0f; }
            }
        }

        /// <summary>R10 used to replay the whole regular wave. Each extra wave is now this fraction of that wave.</summary>
        private const float PortalWaveScale = 0.2f;
        private static float _portalScale;
        private static bool _portalSpawning;

        private static void ScalePortal(ref float multiplier, EnemyType type)
        {
            if (_portalScale <= 0.0001f || _portalScale >= 0.999f)
                return;
            var before = multiplier;
            multiplier *= _portalScale;
            RogueLog.Info($"[negative] R10 count x{_portalScale:0.00} {type} multiplier {before:0.###} -> {multiplier:0.###}");
        }

        /// <summary>The side whose farthest live portal is farther from the castle (R10's "最远处").</summary>
        private static Side FarSide()
        {
            try
            {
                var castleX = GameAccess.Kingdom?.castle != null ? GameAccess.Kingdom.castle.transform.position.x : 0f;
                float left = 0f, right = 0f;
                foreach (var p in GameAccess.FindAll<Portal>())
                {
                    if (p == null || p.state == Portal.State.Destroyed)
                        continue;
                    var dx = p.transform.position.x - castleX;
                    if (dx < 0f)
                        left = Math.Max(left, -dx);
                    else
                        right = Math.Max(right, dx);
                }
                return left > right ? Side.Left : Side.Right;
            }
            catch { return Side.Right; }
        }

        // ───────────── blood moon interval (K9 R6) ─────────────

        private const int TableDays = 520;
        private static int MinInterval => DifficultyManager.BloodMoonMinInterval;
        private static bool _building;
        private static readonly Dictionary<string, Day.DayType[]> Tables = new();

        /// <summary>Called when the crown level/config/land changes: the cached blood-moon tables are rebuilt on demand.</summary>
        public static void OnLevelChanged()
        {
            Tables.Clear();
            Pending.Clear();
        }

        private static void DayType_Postfix(CycleData.LandData __instance, int __0, ref Day.DayType __result)
        {
            if (_building)
                return;
            try
            {
                var rush = NegativeEffects.BloodMoonExtraDelta;
                if (rush <= 0 || __0 < 0 || __0 >= TableDays || __instance == null)
                    return;
                var before = __result;
                __result = Rushed(__instance, rush, NegativeEffects.BloodRushAnchor)[__0];
                if (before != __result && __0 == (GameAccess.Director?.CurrentDayForSpawning ?? -2))
                {
                    var visual = false;
                    try { visual = GameAccess.Mgr?.enemies?.isRedMoon ?? false; } catch { }
                    RogueLog.Info($"[moon] day={__0} dayType {before}->{__result} isRedMoon={visual} phase={(RunManager.IsNight ? "night" : "day")}");
                    if (__result == Day.DayType.bossDay && RunManager.IsNight && !visual)
                    {
                        try
                        {
                            if (GameAccess.Mgr?.enemies != null)
                                GameAccess.Mgr.enemies.isRedMoon = true;
                            RogueLog.Info("[moon] synced isRedMoon=true to the shifted blood-moon day");
                        }
                        catch (Exception syncEx) { RogueLog.Debug("[moon] sync isRedMoon: " + syncEx.Message); }
                    }
                }
            }
            catch (Exception ex)
            {
                RogueLog.Debug("DayType_Postfix: " + ex.Message);
            }
        }

        private static Day.DayType[] Vanilla(CycleData.LandData land)
        {
            var v = new Day.DayType[TableDays];
            _building = true;
            try
            {
                for (var d = 0; d < TableDays; d++)
                    v[d] = land.GetDayTypeForDay(d);
            }
            finally { _building = false; }
            return v;
        }

        private static bool Fixed(Day.DayType t) => t == Day.DayType.firstDay || t == Day.DayType.firstDayOfSeason;

        /// <summary>
        /// K9 R6 血月频繁: blood moons from <paramref name="anchor"/> on (the spawn day the curse was drawn) come <paramref name="rush"/> days earlier
        /// each, still at least <see cref="MinInterval"/> apart; everything before the anchor keeps the vanilla table. Season/first days are never touched.
        /// </summary>
        private static Day.DayType[] Rushed(CycleData.LandData land, int rush, int anchor)
        {
            var key = $"{land.Pointer}/rush{rush}@{anchor}/{MinInterval}";
            if (Tables.TryGetValue(key, out var cached))
                return cached;

            var old = Vanilla(land);
            var n = (Day.DayType[])old.Clone();
            var prevOldEnd = 0;
            var runs = new List<(int start, int len)>();
            for (var d = 0; d < TableDays; d++)
            {
                if (old[d] != Day.DayType.bossDay)
                    continue;
                var s = d;
                while (d + 1 < TableDays && old[d + 1] == Day.DayType.bossDay)
                    d++;
                if (s >= anchor)
                    runs.Add((s, d - s + 1));
                else
                    prevOldEnd = d;
            }
            foreach (var r in runs)
                for (var i = 0; i < r.len; i++)
                    n[r.start + i] = Day.DayType.normalDay;
            var cur = prevOldEnd;
            foreach (var r in runs)
            {
                var gap = r.start - prevOldEnd;
                var earliest = Math.Max(anchor, cur + MinInterval);
                var pos = Math.Max(anchor, cur + Math.Max(MinInterval, gap - rush));
                // A season's first day keeps its type: step back a day when the interval allows it (the curse should never lengthen a gap), else forward.
                if (pos < TableDays && Fixed(old[pos]) && pos - 1 >= earliest && !Fixed(old[pos - 1]))
                    pos--;
                while (pos < TableDays && Fixed(old[pos]))
                    pos++;
                if (pos >= TableDays)
                    break;
                for (var i = 0; i < r.len && pos + i < TableDays; i++)
                    if (!Fixed(old[pos + i]))
                        n[pos + i] = Day.DayType.bossDay;
                cur = pos + r.len - 1;
                prevOldEnd = r.start + r.len - 1;
            }
            Tables[key] = n;
            return n;
        }

        /// <summary>[difficulty] blood-moon days 1-120: vanilla vs what the game will use now (verifies the interval change).</summary>
        public static void DumpBloodMoons()
        {
            try
            {
                var land = GameAccess.Director?.LandCycleData;
                if (land == null)
                {
                    RogueLog.Info("[difficulty] bloodMoon: no LandCycleData yet");
                    return;
                }
                var van = new List<int>();
                var mod = new List<int>();
                _building = true;
                try
                {
                    for (var d = 1; d <= 120; d++)
                        if (land.GetDayTypeForDay(d) == Day.DayType.bossDay)
                            van.Add(d);
                }
                finally { _building = false; }
                for (var d = 1; d <= 120; d++)
                    if (land.GetDayTypeForDay(d) == Day.DayType.bossDay)
                        mod.Add(d);
                string Gaps(List<int> l) => l.Count < 2 ? "-" : string.Join(",", l.Zip(l.Skip(1), (a, b) => b - a).Take(10));
                var dir = GameAccess.Director;
                RogueLog.Info($"[difficulty] bloodMoon days(1-120) vanilla=[{string.Join(",", van)}] gaps({Gaps(van)}); now=[{string.Join(",", mod)}] gaps({Gaps(mod)}) " +
                              $"R6=-{NegativeEffects.BloodMoonExtraDelta}@{NegativeEffects.BloodRushAnchor} " +
                              $"currentSpawnDay={dir?.CurrentDayForSpawning} totalDaysInReign={dir?.TotalDaysInReign} islandDay={dir?.CurrentIslandDays}");
            }
            catch (Exception ex) { RogueLog.Warn("DumpBloodMoons: " + ex.Message); }
        }

        // ───────────── enemy spawn: flat health bonus + 巢穴 cave upgrades ─────────────

        private static readonly HashSet<EnemyType> _hpSeen = new();
        private static int _caveDepth;
        private static int _caveExtra;
        private static bool _caveUsedAddEnemies;
        private static EnemyType _swapTo = (EnemyType)(-1);
        private static List<Enemy> _caveWatch;
        private static float _caveWatchUntil;
        private static Troll _maskDonor;
        private static readonly HashSet<EnemyType> LoggedCaveTypes = new();

        private static void CaveScope_Prefix() => _caveDepth++;

        private static void CaveScope_Postfix()
        {
            if (_caveDepth > 0)
                _caveDepth--;
            if (_caveDepth == 0)
                _caveUsedAddEnemies = false;
        }

        /// <summary>One extra body with probability CaveCountBonus, unless this wave already scaled its count through AddEnemies.</summary>
        private static void CaveEnemy_Postfix(CaveEnemySpawner __instance, EnemyBlueprint __0)
        {
            try
            {
                if (_caveExtra > 0 || _caveUsedAddEnemies || __instance == null || __0 == null)
                    return;
                var bonus = DifficultyManager.CaveCountBonus;
                if (bonus <= 0f || UnityEngine.Random.value >= bonus)
                    return;
                _caveExtra++;
                try { __instance.SpawnEnemy(__0); }
                catch (Exception ex) { RogueLog.Debug("cave extra spawn: " + ex.Message); }
                finally { _caveExtra--; }
                RogueLog.Info($"[difficulty] cave extra body {__0.type} (+{bonus:0.##})");
            }
            finally
            {
                CaveScope_Postfix();
            }
        }

        private static bool IsBossOrCrusher(EnemyType t) =>
            t is EnemyType.Boss or EnemyType.KillerBoss or EnemyType.BossWithStealer or EnemyType.GauntletBoss or EnemyType.Crusher or EnemyType.Object;

        /// <summary>难度表「所有怪物血量」不加的种类：Boss。传送门不是 Enemy。</summary>
        private static bool IsBoss(EnemyType t) =>
            t is EnemyType.Boss or EnemyType.KillerBoss or EnemyType.BossWithStealer or EnemyType.GauntletBoss;

        /// <summary>N1 / N2 的小怪：普通巨魔、面具小怪、贪婪弓手。王冠血量已经改成除 Boss 外的全部怪物。</summary>
        public static bool IsSmallMinion(EnemyType t) => t is EnemyType.TrollWeak or EnemyType.TrollMedium or EnemyType.Archer;

        private static bool HasPrefab(EnemyType t)
        {
            try { return GameAccess.Mgr?.enemies?.GetPrefab(t) != null; }
            catch { return false; }
        }

        private static List<EnemyType> StrongTypes()
        {
            var list = new List<EnemyType>();
            foreach (var name in (DifficultyConfig.CaveStrongType.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (Enum.TryParse<EnemyType>(name, true, out var t) && !list.Contains(t))
                    list.Add(t);
            if (list.Count == 0)
                list.Add(EnemyType.ToughTroll);
            return list;
        }

        /// <summary>The first strong candidate: R5 精英化 and the fallback of the top tier.</summary>
        private static EnemyType StrongType() => StrongTypes()[0];

        /// <summary>K34: the cave strong tier picks at random among the candidates this map has (a masked troll can't "upgrade" into itself).</summary>
        private static EnemyType RandomStrongType(EnemyType from)
        {
            var pool = StrongTypes().Where(t => t != from && HasPrefab(t)).ToList();
            return pool.Count > 0 ? pool[UnityEngine.Random.Range(0, pool.Count)] : from;
        }

        private static EnemyType TopType()
        {
            foreach (var name in (DifficultyConfig.CaveTopTypes.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (Enum.TryParse<EnemyType>(name, true, out var t) && HasPrefab(t))
                    return t;
            return StrongType();
        }

        /// <summary>Inside a cave spawn the shared blueprint's type is swapped for this one call and restored in the postfix (normalEnemyBlueprint is reused).</summary>
        private static void Instantiate_Prefix(EnemyBlueprint __instance, out int __state)
        {
            __state = -1;
            _swapTo = (EnemyType)(-1);
            if (__instance == null)
                return;
            if (_caveDepth <= 0)
                EliteSwap(__instance, ref __state);
        }

        /// <summary>面具小怪和普通小怪是同一个 Troll 预制体。生成后把类型改成 TrollMedium，并套用带面具的那份预制体。</summary>
        private static void WearMask(Enemy enemy)
        {
            if (enemy == null)
                return;
            try { enemy._type = EnemyType.TrollMedium; }
            catch (Exception ex) { RogueLog.Debug("cave type: " + ex.Message); }
            var troll = enemy.GetComponent<Troll>();
            if (troll == null)
                return;
            var donor = MaskDonor();
            try
            {
                troll.canHaveMask = true;
                if (donor != null)
                {
                    if (troll.maskPrefab == null)
                        troll.maskPrefab = donor.maskPrefab;
                    if (troll.maskSprites == null || troll.maskSprites.Length == 0)
                        troll.maskSprites = donor.maskSprites;
                }
                var index = 0;
                if (troll.maskSprites != null && troll.maskSprites.Length > 1)
                    index = 1;
                troll.SetMaskSprite(index);
            }
            catch (Exception ex) { RogueLog.Debug("cave mask: " + ex.Message); }
        }

        private static Troll MaskDonor()
        {
            if (_maskDonor != null)
                return _maskDonor;
            foreach (var troll in Resources.FindObjectsOfTypeAll<Troll>())
            {
                if (troll == null)
                    continue;
                if (troll.maskPrefab == null && (troll.maskSprites == null || troll.maskSprites.Length == 0))
                    continue;
                _maskDonor = troll;
                RogueLog.Info($"[cave] mask donor {troll.name} prefab={(troll.maskPrefab != null ? troll.maskPrefab.name : "null")} sprites={(troll.maskSprites != null ? troll.maskSprites.Length : 0)}");
                break;
            }
            if (_maskDonor == null)
                RogueLog.Info("[cave] mask donor none");
            return _maskDonor;
        }

        private static void FinishCaveWatch()
        {
            if (_caveWatch == null || Time.realtimeSinceStartup < _caveWatchUntil)
                return;
            var masked = 0;
            var squid = 0;
            var medium = 0;
            foreach (var enemy in _caveWatch)
            {
                if (enemy == null)
                    continue;
                if (enemy.Type == EnemyType.Squid)
                    squid++;
                if (enemy.Type == EnemyType.TrollMedium)
                    medium++;
                var troll = enemy.GetComponent<Troll>();
                if (troll != null && troll.MaskIndex >= 0)
                    masked++;
                UnityEngine.Object.Destroy(enemy.gameObject);
            }
            RogueLog.Info($"[cave] settled squid={squid} medium={medium} masked={masked} of {_caveWatch.Count}");
            _caveWatch = null;
        }

        /// <summary>K9 R5 精英化: outside caves, a night small-troll spawn becomes the cave "strong" type with 10% per stack.</summary>
        private static void EliteSwap(EnemyBlueprint bp, ref int state)
        {
            try
            {
                var chance = NegativeEffects.EliteChance;
                if (chance <= 0f || !RunManager.IsNight)
                    return;
                var from = bp.type;
                if (from != EnemyType.TrollWeak && from != EnemyType.TrollMedium)
                    return;
                if (UnityEngine.Random.value >= chance)
                    return;
                var to = StrongType();
                if (to == from || !HasPrefab(to))
                    return;
                state = (int)from;
                bp.type = to;
                RogueLog.Info($"[negative] R5 elite spawn: {from} -> {to} ({chance:P0})");
            }
            catch (Exception ex) { RogueLog.Debug("EliteSwap: " + ex.Message); }
        }

        /// <summary>北欧岛上走炸山洞那条替换：临时把王冠调到会出强力怪的等级，刷一批小怪再删掉，王冠和黎明放回去。</summary>
        public static void DebugCrownGates()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            var dawns = run.DawnCount;
            var level = run.CrownLevel;
            var locked = run.CrownLocked;
            run.DawnCount = Math.Max(dawns, DifficultyManager.ActivateAfterDay);
            run.CrownLevel = 12;
            run.CrownLocked = true;
            RunManager.RebuildStats();
            RogueLog.Info($"[crown-gate] crown={DifficultyManager.Level} inForce={DifficultyManager.CrownInForce} N9={DifficultyManager.TierNow(CrownKind.GuardCount)} N10={DifficultyManager.TierNow(CrownKind.GuardCd)} N11={DifficultyManager.TierNow(CrownKind.GuardHp)}");
            PortalGuard.DebugScan();
            run.DawnCount = dawns;
            run.CrownLevel = level;
            run.CrownLocked = locked;
            RunManager.RebuildStats();
            RunManager.SaveNow();
            RogueLog.Info($"[crown-gate] restored dawn={dawns} crown={level}");
        }

        public static void DebugHpAll()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            var dawns = run.DawnCount;
            var level = run.CrownLevel;
            var locked = run.CrownLocked;
            run.DawnCount = Math.Max(dawns, DifficultyManager.ActivateAfterDay + 1);
            run.CrownLevel = 5;
            run.CrownLocked = true;
            RunManager.RebuildStats();
            _hpSeen.Clear();
            var spawned = new List<Enemy>();
            var player = GameAccess.MainPlayer();
            var x = (player != null ? player.transform.position.x : 0f) + 24f;
            foreach (var type in new[] { EnemyType.TrollWeak, EnemyType.ToughTroll, EnemyType.Squid, EnemyType.Crusher, EnemyType.Boss })
            {
                try
                {
                    var bp = new EnemyBlueprint(type, 0);
                    var enemy = bp.Instantiate(new Vector3(x, 0f, 0f), null);
                    if (enemy != null)
                        spawned.Add(enemy);
                }
                catch (Exception ex) { RogueLog.Warn("[hp] " + type + " " + ex.Message); }
            }
            foreach (var enemy in spawned)
                if (enemy != null)
                    UnityEngine.Object.Destroy(enemy.gameObject);
            run.DawnCount = dawns;
            run.CrownLevel = level;
            run.CrownLocked = locked;
            RunManager.RebuildStats();
            RunManager.SaveNow();
            RogueLog.Info($"[hp] restored dawn={dawns} crown={level}");
        }

        public static void DebugCaveSpawns()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            var dawns = run.DawnCount;
            var level = run.CrownLevel;
            var locked = run.CrownLocked;
            run.DawnCount = Math.Max(dawns, DifficultyManager.ActivateAfterDay + 1);
            run.CrownLevel = 15;
            run.CrownLocked = true;
            RunManager.RebuildStats();
            string PrefabName(EnemyType t)
            {
                try
                {
                    var prefab = GameAccess.Mgr?.enemies?.GetPrefab(t);
                    return prefab != null ? prefab.name : "null";
                }
                catch (Exception ex) { return ex.Message; }
            }
            RogueLog.Info($"[cave] chance strong={DifficultyManager.CaveStrongChance:0.00} top={DifficultyManager.CaveTopChance:0.00} squid={PrefabName(EnemyType.Squid)} tough={PrefabName(EnemyType.ToughTroll)} medium={PrefabName(EnemyType.TrollMedium)}");
            var counts = new Dictionary<string, int>();
            var spawned = new List<Enemy>();
            _caveDepth++;
            try
            {
                var player = GameAccess.MainPlayer();
                var x = (player != null ? player.transform.position.x : 0f) + 30f;
                for (var i = 0; i < 40; i++)
                {
                    Enemy enemy = null;
                    try
                    {
                        var bp = new EnemyBlueprint(EnemyType.TrollWeak, 0);
                        enemy = bp.Instantiate(new Vector3(x, 0f, 0f), null);
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[cave] spawn: " + ex.Message);
                        break;
                    }
                    if (enemy == null)
                        continue;
                    spawned.Add(enemy);
                    var key = enemy.Type + ":" + enemy.name;
                    counts.TryGetValue(key, out var n);
                    counts[key] = n + 1;
                }
            }
            finally
            {
                _caveDepth = 0;
            }
            _caveWatch = spawned;
            _caveWatchUntil = Time.realtimeSinceStartup + 1f;
            run.DawnCount = dawns;
            run.CrownLevel = level;
            run.CrownLocked = locked;
            RunManager.RebuildStats();
            RunManager.SaveNow();
            var parts = new List<string>();
            foreach (var kv in counts)
                parts.Add(kv.Key + "=" + kv.Value);
            RogueLog.Info("[cave] rolls " + string.Join(" ", parts) + $" restored dawn={dawns} crown={level}");
        }

        private static void Instantiate_Postfix(EnemyBlueprint __instance, Enemy __result, int __state)
        {
            try
            {
                var chosen = _swapTo;
                _swapTo = (EnemyType)(-1);
                if (__state >= 0 && __instance != null)
                    __instance.type = (EnemyType)__state;
                if (chosen == EnemyType.TrollMedium)
                    WearMask(__result);
                if (__result == null)
                    return;
                ForgetSwallowed(__result);
                if (PortalGuard.ShouldThicken(__instance))
                    PortalGuard.TryBonusHp(__result);
                if (IsBoss(__result.Type))
                    return;
                var crownBonus = DifficultyManager.RollHealthBonus();
                var bonus = crownBonus;
                if (_caveDepth > 0)
                {
                    var chance = DifficultyManager.CaveHpChance;
                    if (chance > 0f && UnityEngine.Random.value < chance)
                    {
                        bonus++;
                        DifficultyManager.NoteFirst(CrownKind.Cave, $"{__result.Type} cave hp +1 ({chance:0.##})");
                    }
                }
                var skin = NegativeEffects.HardSkinChance;
                if (skin > 0f && (skin >= 1f || UnityEngine.Random.value < skin))
                {
                    bonus++;
                    if (Plugin.LogDamage.Value)
                        RogueLog.Info($"[negative] N2 hard skin: {__result.Type} +1 hp");
                }
                if (bonus <= 0)
                    return;
                var d = __result.Damageable ?? __result.GetComponent<Damageable>();
                if (d == null || !d.useHitPoints || d.isDead)
                    return;
                var before = d.hitPoints;
                // Only the live hit points: initialHitPoints sits on the pooled object and OnDisable restores hp from it.
                d.hitPoints = before + bonus;
                if (crownBonus > 0)
                {
                    DifficultyManager.NoteFirst(CrownKind.EnemyHp, $"{__result.Type} hp {before} -> {d.hitPoints} (crown +{crownBonus})");
                    if (_hpSeen.Add(__result.Type))
                        RogueLog.Info($"[hp] {__result.Type} {before} -> {d.hitPoints} (+{bonus})");
                }
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[difficulty] enemy {__result.Type} hp {before} -> {d.hitPoints}");
            }
            catch (Exception ex) { RogueLog.Debug("Instantiate_Postfix: " + ex.Message); }
        }

        // ───────────── walking speed: R1 血潮加速 (enemies) and 疲兵 (friendly fighters) ─────────────

        private enum MoverKind : byte { Other, Enemy, Fighter, Mount }

        private static float _speedMult = 1f, _unitSpeedMult = 1f;
        private static readonly Dictionary<int, MoverKind> MoverKinds = new();
        private static readonly Dictionary<int, float> CivilianOut = new();

        /// <summary>Fighters = archers (incl. squad archers), knights, pikemen, ninjas, berserkers; the monarch, steeds, workers, farmers, vagrants and peasants are Other.</summary>
        private static MoverKind KindOf(Mover m)
        {
            var id = m.GetInstanceID();
            if (MoverKinds.TryGetValue(id, out var kind))
                return kind;
            if (MoverKinds.Count > 8192)
                MoverKinds.Clear();
            // The monarch and the steed call SetSpeed on each hoof fall. Touching that argument snaps the camera back one step.
            kind = m.GetComponentInParent<Steed>() != null || m.GetComponentInParent<Player>() != null ? MoverKind.Mount
                : m.GetComponentInParent<Enemy>() != null || m.GetComponentInParent<Deer>() != null || m.GetComponentInParent<Critter>() != null || WildlifeName(m.name) ? MoverKind.Enemy
                : m.GetComponent<Archer>() != null || m.GetComponent<Knight>() != null || m.GetComponent<Pikeman>() != null
                  || m.GetComponent<Ninja>() != null || m.GetComponent<Berserker>() != null ? MoverKind.Fighter
                : MoverKind.Other;
            MoverKinds[id] = kind;
            return kind;
        }

        public static bool IsFighter(Mover m) => KindOf(m) == MoverKind.Fighter;

        /// <summary>北欧猫、鹿、兔没有都挂在 Critter 上。Catapult 不以 Cat_ 开头，不会被算进去。</summary>
        private static bool WildlifeName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return name.StartsWith("Cat_", StringComparison.Ordinal)
                || name.IndexOf("Elk", StringComparison.Ordinal) >= 0
                || name.IndexOf("Deer", StringComparison.Ordinal) >= 0
                || name.IndexOf("Rabbit", StringComparison.Ordinal) >= 0
                || name.IndexOf("Grouse", StringComparison.Ordinal) >= 0
                || name.IndexOf("Squirrel", StringComparison.Ordinal) >= 0
                || name.IndexOf("Troll", StringComparison.Ordinal) >= 0;
        }

        private static int _speedLogs;

        /// <summary>Diagnostics (LogDamage): the first 40 speed rewrites, so the multipliers can be verified in the log.</summary>
        private static void LogSpeed(Mover m, float from, float to)
        {
            if (_speedLogs >= 40 || Plugin.LogDamage == null || !Plugin.LogDamage.Value)
                return;
            _speedLogs++;
            RogueLog.Info($"[difficulty] speed {m.name} {from:0.###} -> {to:0.###}");
        }

        private static void ScaleSpeed(Mover m, ref float speed)
        {
            if (m == null || speed == 0f)
                return;
            try
            {
                var kind = KindOf(m);
                if (kind == MoverKind.Mount)
                    return;
                var mult = kind == MoverKind.Enemy ? _speedMult : kind == MoverKind.Fighter ? _unitSpeedMult : 1f;
                if (Mathf.Abs(mult - 1f) < 0.0001f)
                    return;
                LogSpeed(m, speed, speed * mult);
                if (kind == MoverKind.Fighter)
                    DifficultyManager.NoteFirst(CrownKind.UnitSpeed, $"{m.name} speed {speed:0.###} -> {speed * mult:0.###} (x{mult:0.##})");
                speed *= mult;
            }
            catch { }
        }

        private static bool AnySpeedChange => Mathf.Abs(_speedMult - 1f) >= 0.0001f || Mathf.Abs(_unitSpeedMult - 1f) >= 0.0001f;

        /// <summary>Speed is the first argument (SetSpeed / SetGoalSpeed).</summary>
        private static void Speed0_Prefix(Mover __instance, ref float __0)
        {
            if (HitchProbe.On)
                HitchProbe.MoverCalls++;
            if (AnySpeedChange)
                ScaleSpeed(__instance, ref __0);
            ScaleShore(__instance, ref __0);
            ScaleCivilian(__instance, ref __0);
        }

        /// <summary>Speed is the second argument (SetGoal / SetGoalNoHaglet).</summary>
        private static void Speed1_Prefix(Mover __instance, ref float __1)
        {
            if (HitchProbe.On)
                HitchProbe.MoverCalls++;
            if (AnySpeedChange)
                ScaleSpeed(__instance, ref __1);
            ScaleShore(__instance, ref __1);
            ScaleCivilian(__instance, ref __1);
        }

        /// <summary>Shift+F11。不改速度，只数有多少移动组件在顺风开启时会被加倍。</summary>
        public static void DumpShoreClassify()
        {
            var enemy = 0;
            var mount = 0;
            var worker = 0;
            var doubled = 0;
            var doubledNames = "";
            foreach (var m in GameAccess.FindAll<Mover>())
            {
                if (m == null)
                    continue;
                var kind = KindOf(m);
                if (kind == MoverKind.Enemy)
                    enemy++;
                else if (kind == MoverKind.Mount)
                    mount++;
                else if (m.GetComponent<Worker>() != null || m.GetComponentInParent<Worker>() != null)
                    worker++;
                else
                {
                    doubled++;
                    if (doubled <= 8)
                        doubledNames += m.name + " ";
                }
            }
            RogueLog.Info($"[landing] shore classify enemy={enemy} mount={mount} worker={worker} wouldDouble={doubled} sample={doubledNames.Trim()}");
        }

        private static int _shoreEnemyLogs;

        /// <summary>顺风: friendly units except the monarch move at double speed. Workers are scaled on their own fields. Monsters, deer and critters are not.</summary>
        private static void ScaleShore(Mover m, ref float speed)
        {
            if (m == null || speed == 0f || !VoyageEffects.RushOn)
                return;
            try
            {
                var kind = KindOf(m);
                if (kind == MoverKind.Mount || kind == MoverKind.Enemy)
                {
                    if (kind == MoverKind.Enemy && _shoreEnemyLogs < 5)
                    {
                        _shoreEnemyLogs++;
                        RogueLog.Info($"[landing] shore does not speed {m.name}");
                    }
                    return;
                }
                if (m.GetComponent<Worker>() != null)
                    return;
                speed *= 2f;
            }
            catch { }
        }

        /// <summary>农民和平民的赶路。没拿对应卡时立刻返回。工人的速度写在自身字段上，这里不再乘。</summary>
        private static void ScaleCivilian(Mover m, ref float speed)
        {
            if (m == null || speed == 0f || !RunManager.HasRun || RunManager.Stats == null)
                return;
            var pct = RunManager.Stats.CivilianMovePct;
            if (pct <= 0f)
                return;
            try
            {
                if (KindOf(m) != MoverKind.Other)
                    return;
                if (m.GetComponent<Worker>() != null)
                    return;
                if (m.GetComponent<Farmer>() == null && m.GetComponent<Peasant>() == null)
                    return;
                var id = m.GetInstanceID();
                if (CivilianOut.TryGetValue(id, out var prev) && Mathf.Abs(speed - prev) < 0.03f)
                    return;
                speed *= 1f + pct;
                if (CivilianOut.Count > 2048)
                    CivilianOut.Clear();
                CivilianOut[id] = speed;
            }
            catch { }
        }

        // ───────────── farms: 缓耕 (farm speed), 薄田 (farm gold), N8 歉收 ─────────────

        /// <summary>Each call is one farming action: 缓耕 drops it with its chance (the farm makes no progress); the yield is rolled per call and restored in the postfix.</summary>
        private static bool Farm_Prefix(Farmland __instance, out int __state)
        {
            if (HitchProbe.On)
                HitchProbe.FarmCalls++;
            __state = -1;
            try
            {
                if (__instance == null)
                    return true;
                var slow = DifficultyManager.FarmSpeedCut;
                if (slow > 0f && UnityEngine.Random.value < slow)
                {
                    DifficultyManager.NoteFirst(CrownKind.FarmSpeed, $"farm@{__instance.transform.position.x:0} farming action skipped ({slow:0.##})");
                    return false;
                }
                var cut = DifficultyManager.FarmGoldCut;
                var shortChance = NegativeEffects.FarmShortChance;
                if ((cut <= 0f && shortChance <= 0f) || __instance.yieldCurrencyType != CurrencyType.Coins)
                    return true;
                __state = __instance.coinYield;
                var y = cut > 0f ? DifficultyManager.CutFarmCoins(__state) : __state;
                if (y < __state)
                    DifficultyManager.NoteFirst(CrownKind.FarmGold, $"farm@{__instance.transform.position.x:0} yield {__state} -> {y} ({cut:0.##})");
                if (shortChance > 0f && y > 1 && UnityEngine.Random.value < shortChance)
                {
                    y--;
                    RogueLog.Info($"[negative] N8 poor harvest: farm {__state} -> {y} ({shortChance:P0})");
                }
                __instance.coinYield = y;
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] economy farm {__state} -> {__instance.coinYield}");
            }
            catch (Exception ex) { RogueLog.Debug("Farm_Prefix: " + ex.Message); }
            return true;
        }

        private static void Farm_Postfix(Farmland __instance, int __state)
        {
            if (__state >= 0 && __instance != null)
                __instance.coinYield = __state;
        }

        // ───────────── campaign win ─────────────

        private static void DefeatGreed_Postfix(bool __0, float __1)
        {
            try { RunManager.OnGreedDefeated(__0); }
            catch (Exception ex) { RogueLog.Error("DefeatGreed_Postfix: " + ex); }
        }
    }
}
