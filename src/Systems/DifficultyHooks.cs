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
    /// (LandData.GetDayTypeForDay, which Director.HandleOnDayStart reads: DayType.bossDay starts the red moon), the extra small wave of
    /// crown 19 (EnemyManager.SpawnWave) and the campaign win (Game.DefeatGreed). Values come from <see cref="DifficultyManager"/>.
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
                    __2 = Math.Max(__2, Math.Min(250, Mathf.RoundToInt(__2 * ramp)));

                var fx = DifficultyManager.Fx;
                var extraSteps = 0;
                var tags = "";
                if (DifficultyManager.EliteTonight)
                {
                    extraSteps += 1;
                    tags += " elite";
                }
                var red = RunManager.IsRedMoon || RedMoonToday();
                if (red && fx.BloodMoonCountSteps > 0)
                {
                    extraSteps += fx.BloodMoonCountSteps;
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
        private const int MinInterval = 3;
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
            var key = $"{land.Pointer}/{delta}/{allRed}";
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

        // ───────────── campaign win ─────────────

        private static void DefeatGreed_Postfix(bool __0, float __1)
        {
            try { RunManager.OnGreedDefeated(__0); }
            catch (Exception ex) { RogueLog.Error("DefeatGreed_Postfix: " + ex); }
        }
    }
}
