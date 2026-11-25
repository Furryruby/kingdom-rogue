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
    /// Harmony side of the difficulty manager: enemy count/growth (EnemyManager.AddEnemies), blood-moon interval
    /// (LandData.GetDayTypeForDay, which Director.HandleOnDayStart reads: DayType.bossDay starts the red moon), enemy health and cave upgrades
    /// (EnemyBlueprint.Instantiate, every enemy spawn goes through it), enemy speed (Mover speed setters), economy cuts (farm / deer / merchant payouts),
    /// the legacy extra small wave (EnemyManager.SpawnWave) and the campaign win (Game.DefeatGreed). Values come from <see cref="DifficultyManager"/>.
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
                harmony.Patch(AccessTools.Method(typeof(CaveEnemySpawner), nameof(CaveEnemySpawner.SpawnEnemy), new[] { typeof(EnemyBlueprint) }), prefix: enter, postfix: leave));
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
            Try("Deer.HandleOnDeath", () => harmony.Patch(AccessTools.Method(typeof(Deer), nameof(Deer.HandleOnDeath)),
                prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Deer_Prefix)), postfix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Deer_Postfix))));
            Try("Merchant.DropCurrency", () => harmony.Patch(AccessTools.Method(typeof(Merchant), nameof(Merchant.DropCurrency)),
                prefix: new HarmonyMethod(typeof(DifficultyHooks), nameof(Merchant_Prefix))));
        }

        /// <summary>Once per frame from <see cref="DifficultyManager.Tick"/>: closes a cave scope a missed postfix left open and caches the speed multiplier.</summary>
        public static void ResetCaveScope()
        {
            _caveDepth = 0;
            try { _speedMult = DifficultyManager.SpeedMult; }
            catch { _speedMult = 1f; }
        }

        /// <summary>New land/scene: the mover → enemy cache refers to destroyed objects.</summary>
        public static void OnEnemyManagerAwake()
        {
            EnemyMovers.Clear();
            MerchantLast.Clear();
        }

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
        private static bool _extraSpawning;

        /// <summary>AddEnemies(type, curve, targetDay, multiplier, list, ref log): count = curve(targetDay) × multiplier.</summary>
        private static void AddEnemies_Prefix(EnemyType __0, ref int __2, ref float __3, Il2CppSystem.Collections.Generic.List<EnemyBlueprint> __4, out int __state)
        {
            __state = -1;
            try
            {
                if (!DifficultyManager.Active)
                    return;
                __state = __4 != null ? __4.Count : 0;
                _origDay = __2;
                _origMult = __3;

                // 成长速度: stretch the curve's x axis (vanilla difficulties never change it).
                var ramp = DifficultyManager.RampMult;
                if (ramp > 1.0001f && __2 > 0)
                    __2 = Math.Max(__2, Math.Min(DifficultyManager.GrowthMaxDay, Mathf.RoundToInt(__2 * ramp)));

                var extraSteps = 0;
                var tags = "";
                if (DifficultyManager.EliteTonight)
                {
                    extraSteps += 1;
                    tags += " elite";
                }
                var red = RunManager.IsRedMoon || RedMoonToday();
                if (red && DifficultyManager.BloodMoonCountSteps > 0)
                {
                    extraSteps += DifficultyManager.BloodMoonCountSteps;
                    tags += " redmoon";
                }
                var m = Plugin.EnemyCountMult.Value * DifficultyManager.CountRatio(__0, extraSteps);
                if (DifficultyManager.SleeplessTonight)
                {
                    m *= 1.5f;
                    tags += " sleepless";
                }
                if (_extraSpawning)
                {
                    m *= Plugin.ExtraWaveMult.Value;
                    tags += " extrawave";
                }
                __3 *= m;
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
            if (__state < 0 || !Plugin.LogDifficulty.Value)
                return;
            try
            {
                var added = (__4 != null ? __4.Count : 0) - __state;
                RogueLog.Info($"[difficulty] AddEnemies {__0} day {_origDay}->{_newDay} mult {_origMult:0.###}->{_newMult:0.###} -> count {added} (crown={DifficultyManager.Level}{_tag})");
            }
            catch (Exception ex) { RogueLog.Debug("AddEnemies_Postfix: " + ex.Message); }
        }

        private static bool RedMoonToday()
        {
            try
            {
                var d = GameAccess.Director;
                return d != null && d.GetDayTypeForDay(d.CurrentDayForSpawning) == Day.DayType.bossDay;
            }
            catch { return false; }
        }

        // ───────────── crown 19: extra small wave after every regular wave ─────────────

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
                if (!__result || _extraSpawning || __0 == null || !DifficultyManager.ExtraWaveActive || __0.type != WaveType.Regular)
                    return;
                Pending.Add(new PendingWave
                {
                    Wave = __0, TargetDay = __1, MultiplierDay = __2, DaysOnIsland = __3, Side = __4,
                    Due = Time.time + Math.Max(1f, Plugin.ExtraWaveDelay.Value),
                });
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] extra wave queued: {__0.name} day {__1} side {__4} in {Plugin.ExtraWaveDelay.Value:0}s (x{Plugin.ExtraWaveMult.Value:0.##})");
            }
            catch (Exception ex) { RogueLog.Debug("SpawnWave_Postfix: " + ex.Message); }
        }

        /// <summary>Spawns due extra waves (game time, so a paused game waits).</summary>
        public static void Tick()
        {
            if (Pending.Count == 0)
                return;
            if (!DifficultyManager.ExtraWaveActive || !GameAccess.IsPlaying)
            {
                if (!DifficultyManager.ExtraWaveActive)
                    Pending.Clear();
                return;
            }
            var em = GameAccess.Mgr?.enemies;
            if (em == null)
                return;
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var p = Pending[i];
                if (Time.time < p.Due)
                    continue;
                Pending.RemoveAt(i);
                _extraSpawning = true;
                try
                {
                    var ok = em.SpawnWave(p.Wave, p.TargetDay, p.MultiplierDay, p.DaysOnIsland, p.Side, false);
                    RogueLog.Info($"[difficulty] extra wave spawned: {p.Wave?.name} side {p.Side} ok={ok}");
                    if (ok)
                        RunManager.Push("余波：又一小股敌人来袭", new Color(0.9f, 0.4f, 0.4f), 5f);
                }
                catch (Exception ex) { RogueLog.Warn("extra wave failed: " + ex.Message); }
                finally { _extraSpawning = false; }
            }
        }

        // ───────────── blood moon interval ─────────────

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
                var delta = DifficultyManager.BloodMoonDelta;
                var allRed = DifficultyManager.DoubleKingNightHere;
                if ((delta <= 0 && !allRed) || __0 < 0 || __0 >= TableDays || __instance == null)
                    return;
                __result = Table(__instance, delta, allRed)[__0];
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
        /// Blood-moon days of this land with intervals shortened by <paramref name="delta"/>: every vanilla blood-moon run is cancelled and a new chain is
        /// laid out — the next run comes (vanilla gap around that point − delta, at least 3) days after the previous one. Season/first days are never touched.
        /// </summary>
        private static Day.DayType[] Table(CycleData.LandData land, int delta, bool allRed)
        {
            var key = $"{land.Pointer}/{delta}/{allRed}/{MinInterval}";
            if (Tables.TryGetValue(key, out var cached))
                return cached;

            var v = Vanilla(land);
            var n = (Day.DayType[])v.Clone();
            var runs = new List<(int start, int len)>();
            for (var d = 0; d < TableDays; d++)
            {
                if (v[d] != Day.DayType.bossDay)
                    continue;
                var s = d;
                while (d + 1 < TableDays && v[d + 1] == Day.DayType.bossDay)
                    d++;
                runs.Add((s, d - s + 1));
            }

            if (allRed)
            {
                for (var d = 1; d < TableDays; d++)
                    if (v[d] == Day.DayType.normalDay)
                        n[d] = Day.DayType.bossDay;
            }
            else
            {
                foreach (var r in runs)
                    for (var i = 0; i < r.len; i++)
                        n[r.start + i] = Day.DayType.normalDay;
                var cur = 0;
                var guard = 0;
                while (guard++ < 2000)
                {
                    var ni = runs.FindIndex(r => r.start > cur);
                    if (ni < 0)
                        break;
                    var next = runs[ni];
                    var prevEnd = 0;
                    foreach (var r in runs)
                        if (r.start <= cur)
                            prevEnd = r.start + r.len - 1;
                    var gap = next.start - prevEnd;
                    var pos = cur + Math.Max(MinInterval, gap - delta);
                    while (pos < TableDays && Fixed(v[pos]))
                        pos++;
                    if (pos >= TableDays)
                        break;
                    for (var i = 0; i < next.len && pos + i < TableDays; i++)
                        if (!Fixed(v[pos + i]))
                            n[pos + i] = Day.DayType.bossDay;
                    cur = pos + next.len - 1;
                }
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
                              $"delta=-{DifficultyManager.BloodMoonDelta} doubleKingNight={DifficultyManager.DoubleKingNightHere} " +
                              $"currentSpawnDay={dir?.CurrentDayForSpawning} totalDaysInReign={dir?.TotalDaysInReign} islandDay={dir?.CurrentIslandDays}");
            }
            catch (Exception ex) { RogueLog.Warn("DumpBloodMoons: " + ex.Message); }
        }

        // ───────────── enemy spawn: flat health bonus + 巢穴 cave upgrades ─────────────

        private static int _caveDepth;
        private static readonly HashSet<EnemyType> LoggedCaveTypes = new();

        private static void CaveScope_Prefix() => _caveDepth++;

        private static void CaveScope_Postfix()
        {
            if (_caveDepth > 0)
                _caveDepth--;
        }

        private static bool IsBossOrCrusher(EnemyType t) =>
            t is EnemyType.Boss or EnemyType.KillerBoss or EnemyType.BossWithStealer or EnemyType.GauntletBoss or EnemyType.Crusher or EnemyType.Object;

        private static bool HasPrefab(EnemyType t)
        {
            try { return GameAccess.Mgr?.enemies?.GetPrefab(t) != null; }
            catch { return false; }
        }

        private static EnemyType StrongType() =>
            Enum.TryParse<EnemyType>(DifficultyConfig.CaveStrongType.Value?.Trim(), true, out var t) ? t : EnemyType.ToughTroll;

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
            if (_caveDepth <= 0 || __instance == null)
                return;
            try
            {
                if (!DifficultyManager.Active)
                    return;
                var from = __instance.type;
                if (from != EnemyType.TrollWeak && from != EnemyType.TrollMedium)
                {
                    if (LoggedCaveTypes.Add(from))
                        RogueLog.Info($"[difficulty] cave spawn of {from} left as is (only small trolls are upgraded)");
                    return;
                }
                var roll = DifficultyManager.RollCaveUpgrade();
                if (roll == 0)
                    return;
                var to = roll == 2 ? TopType() : StrongType();
                if (to == from || !HasPrefab(to))
                    return;
                __state = (int)from;
                __instance.type = to;
                RogueLog.Info($"[difficulty] cave spawn upgraded: {from} -> {to}{(roll == 2 ? " (top)" : "")} (crown={DifficultyManager.EffectiveLevel})");
            }
            catch (Exception ex) { RogueLog.Debug("Instantiate_Prefix: " + ex.Message); }
        }

        private static void Instantiate_Postfix(EnemyBlueprint __instance, Enemy __result, int __state)
        {
            try
            {
                if (__state >= 0 && __instance != null)
                    __instance.type = (EnemyType)__state;
                if (__result == null)
                    return;
                var bonus = DifficultyManager.HealthBonus;
                if (bonus <= 0 || IsBossOrCrusher(__result.Type))
                    return;
                var d = __result.Damageable ?? __result.GetComponent<Damageable>();
                if (d == null || !d.useHitPoints || d.isDead)
                    return;
                var before = d.hitPoints;
                // Only the live hit points: initialHitPoints sits on the pooled object and OnDisable restores hp from it.
                d.hitPoints = before + bonus;
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[difficulty] enemy {__result.Type} hp {before} -> {d.hitPoints}");
            }
            catch (Exception ex) { RogueLog.Debug("Instantiate_Postfix: " + ex.Message); }
        }

        // ───────────── 疾行: enemy walking speed ─────────────

        private static float _speedMult = 1f;
        private static readonly Dictionary<int, bool> EnemyMovers = new();

        private static bool IsEnemyMover(Mover m)
        {
            var id = m.GetInstanceID();
            if (EnemyMovers.TryGetValue(id, out var yes))
                return yes;
            if (EnemyMovers.Count > 8192)
                EnemyMovers.Clear();
            yes = m.GetComponent<Enemy>() != null;
            EnemyMovers[id] = yes;
            return yes;
        }

        private static int _speedLogs;

        /// <summary>Diagnostics (LogDamage): the first 40 enemy speed rewrites, so the multiplier can be verified in the log.</summary>
        private static void LogSpeed(Mover m, float from, float to)
        {
            if (_speedLogs >= 40 || Plugin.LogDamage == null || !Plugin.LogDamage.Value)
                return;
            _speedLogs++;
            RogueLog.Info($"[difficulty] speed {m.name} {from:0.###} -> {to:0.###} (x{_speedMult:0.00})");
        }

        /// <summary>Speed is the first argument (SetSpeed / SetGoalSpeed).</summary>
        private static void Speed0_Prefix(Mover __instance, ref float __0)
        {
            if (_speedMult <= 1.0001f || __instance == null)
                return;
            try
            {
                if (IsEnemyMover(__instance))
                {
                    LogSpeed(__instance, __0, __0 * _speedMult);
                    __0 *= _speedMult;
                }
            }
            catch { }
        }

        /// <summary>Speed is the second argument (SetGoal / SetGoalNoHaglet).</summary>
        private static void Speed1_Prefix(Mover __instance, ref float __1)
        {
            if (_speedMult <= 1.0001f || __instance == null)
                return;
            try
            {
                if (IsEnemyMover(__instance))
                {
                    LogSpeed(__instance, __1, __1 * _speedMult);
                    __1 *= _speedMult;
                }
            }
            catch { }
        }

        // ───────────── 拮据: economy cuts at the vanilla payout points ─────────────

        private static void Farm_Prefix(Farmland __instance, out int __state)
        {
            __state = -1;
            try
            {
                if (__instance == null || DifficultyManager.EconomyCut <= 0f || __instance.yieldCurrencyType != CurrencyType.Coins)
                    return;
                __state = __instance.coinYield;
                __instance.coinYield = DifficultyManager.CutDrop(__state);
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] economy farm {__state} -> {__instance.coinYield}");
            }
            catch (Exception ex) { RogueLog.Debug("Farm_Prefix: " + ex.Message); }
        }

        private static void Farm_Postfix(Farmland __instance, int __state)
        {
            if (__state >= 0 && __instance != null)
                __instance.coinYield = __state;
        }

        private static void Deer_Prefix(Deer __instance, out int __state)
        {
            __state = -1;
            try
            {
                if (__instance == null || DifficultyManager.EconomyCut <= 0f)
                    return;
                __state = __instance.numCoinsDropped;
                __instance.numCoinsDropped = DifficultyManager.CutDrop(__state);
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info($"[difficulty] economy deer {__state} -> {__instance.numCoinsDropped}");
            }
            catch (Exception ex) { RogueLog.Debug("Deer_Prefix: " + ex.Message); }
        }

        private static void Deer_Postfix(Deer __instance, int __state)
        {
            if (__state >= 0 && __instance != null)
                __instance.numCoinsDropped = __state;
        }

        /// <summary>Merchant visits drop one coin per call; the first coin of a visit (no drop by this merchant for 20 s) is always paid.</summary>
        private static readonly Dictionary<int, float> MerchantLast = new();

        private static bool Merchant_Prefix(Merchant __instance)
        {
            try
            {
                if (__instance == null || DifficultyManager.EconomyCut <= 0f || __instance.currencyType != CurrencyType.Coins)
                    return true;
                var id = __instance.GetInstanceID();
                var first = !MerchantLast.TryGetValue(id, out var last) || Time.time - last > 20f;
                MerchantLast[id] = Time.time;
                if (first || !DifficultyManager.WithholdCoin())
                    return true;
                if (Plugin.LogDifficulty.Value)
                    RogueLog.Info("[difficulty] economy merchant coin withheld");
                return false;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("Merchant_Prefix: " + ex.Message);
                return true;
            }
        }

        // ───────────── campaign win ─────────────

        private static void DefeatGreed_Postfix(bool __0, float __1)
        {
            try { RunManager.OnGreedDefeated(__0); }
            catch (Exception ex) { RogueLog.Error("DefeatGreed_Postfix: " + ex); }
        }
    }
}
