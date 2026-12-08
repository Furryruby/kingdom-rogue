using System;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace KingdomRogue.Core
{
    /// <summary>
    /// [Diagnostics] HitchLog: times each mod subsystem per frame and logs the breakdown of any frame that ran long,
    /// plus a 10 s summary with hook call rates and GC counts. Off by default; when off every call is a single bool check.
    /// </summary>
    internal static class HitchProbe
    {
        public const int Driver = 0, Gui = 1, Late = 2;
        private static readonly string[] Names =
        {
            "Driver", "OnGUI", "LateUpdate",
            "RunManager", "StatApplier", "TechUnlocker", "StructureManager", "UnitSpawner", "KingdomEffects", "VoyageEffects",
            "HuntEffects", "HarvestEffects", "SynergyEffects", "TreasuryBank", "DifficultyManager", "DifficultyHooks", "HandleInput",
        };
        public const int RunMgr = 3, Stat = 4, Tech = 5, Struct = 6, Spawn = 7, Kingdom = 8, Voyage = 9, Hunt = 10, Harvest = 11,
            Synergy = 12, Treasury = 13, DiffMgr = 14, DiffHooks = 15, Input = 16;

        public static bool On;

        /// <summary>Name of the StatApplier step that ran on this frame. The next frame's spike line reports it.</summary>
        public static string Step;

        public static void SetStep(string name)
        {
            if (On)
                Step = name;
        }

        public static int MoverCalls, IsSafeCalls, FleeCalls, FarmCalls, EnemyCalls;

        private static readonly Stopwatch Watch = new();
        private static readonly double[] Cur = new double[Names.Length];
        private static readonly double[] Prev = new double[Names.Length];
        private static double _sectionStart;
        private static int _prevMover, _curMover;
        private static int _gc0, _gc1, _gc2, _il2cppGc;
        private static float _avg = 1f / 60f;
        private static float _summaryAt;
        private static int _frames, _spikes;
        private static float _worst, _worstAt;
        private static double _modTotal;
        private static double _slowScan;
        private static string _slowName;

        /// <summary>First thing in RogueDriver.Update. The delta reported now is the previous frame, so the previous frame's breakdown is logged.</summary>
        public static void BeginFrame()
        {
            On = Plugin.HitchLog != null && Plugin.HitchLog.Value;
            if (!On)
                return;
            if (!Watch.IsRunning)
                Watch.Start();

            var step = Step;
            Step = null;
            var dt = Time.unscaledDeltaTime;
            Array.Copy(Cur, Prev, Cur.Length);
            Array.Clear(Cur, 0, Cur.Length);
            _prevMover = _curMover;
            _curMover = MoverCalls;

            var gc0 = GC.CollectionCount(0);
            var gc1 = GC.CollectionCount(1);
            var gc2 = GC.CollectionCount(2);
            var il = 0;
            try { il = Il2CppSystem.GC.CollectionCount(0); } catch { }
            var dGc0 = gc0 - _gc0;
            var dGc1 = gc1 - _gc1;
            var dGc2 = gc2 - _gc2;
            var dIl = il - _il2cppGc;
            _gc0 = gc0;
            _gc1 = gc1;
            _gc2 = gc2;
            _il2cppGc = il;

            _frames++;
            var mod = 0.0;
            for (var i = 0; i < Prev.Length; i++)
                if (i != Driver)
                    mod += Prev[i];
            mod = Math.Max(mod, Prev[Driver]) + Prev[Gui] + Prev[Late];
            _modTotal += mod;
            if (dt > _worst)
            {
                _worst = dt;
                _worstAt = Time.time;
            }

            var spike = dt > 0.035f && dt > _avg * 2.2f;
            if (spike)
            {
                _spikes++;
                var sb = new StringBuilder();
                sb.Append($"[hitch] t={Time.time:0.00} frame={dt * 1000f:0}ms avg={_avg * 1000f:0.0}ms mod={mod:0.0}ms");
                sb.Append($" gc(net g0/g1/g2)=+{dGc0}/+{dGc1}/+{dGc2} gc(il2cpp)=+{dIl} moverCalls={_curMover - _prevMover}");
                if (!string.IsNullOrEmpty(step))
                    sb.Append(" step=").Append(step);
                sb.Append(" top:");
                AppendTop(sb, Prev, 4);
                RogueLog.Info(sb.ToString());
            }
            else
                _avg = Mathf.Lerp(_avg, Mathf.Min(dt, 0.1f), 0.05f);

            if (_summaryAt <= 0f)
                _summaryAt = Time.unscaledTime + 10f;
            if (Time.unscaledTime >= _summaryAt)
            {
                var secs = 10f + (Time.unscaledTime - _summaryAt);
                RogueLog.Info($"[hitch] summary {secs:0}s: frames={_frames} fps={_frames / secs:0} avg={_avg * 1000f:0.0}ms worst={_worst * 1000f:0}ms@t={_worstAt:0.0} spikes={_spikes}"
                    + $" modAvg={_modTotal / Math.Max(1, _frames):0.00}ms/frame"
                    + (_slowScan >= 8 ? $" slow={_slowName} {_slowScan:0.0}ms" : "")
                    + $" | per s: mover={MoverCalls / secs:0} isSafe={IsSafeCalls / secs:0} flee={FleeCalls / secs:0}"
                    + $" farm={FarmCalls / secs:0} getEnemies={EnemyCalls / secs:0} | gc net={gc0}/{gc1}/{gc2} il2cpp={il}");
                _slowScan = 0;
                _slowName = null;
                _summaryAt = Time.unscaledTime + 10f;
                _frames = _spikes = 0;
                _worst = 0f;
                _modTotal = 0;
                MoverCalls = IsSafeCalls = FleeCalls = FarmCalls = EnemyCalls = 0;
                _curMover = _prevMover = 0;
            }
            _sectionStart = Watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>Starts timing a section (sections are measured back to back from the last Mark or Start).</summary>
        public static void Start()
        {
            if (On)
                _sectionStart = Watch.Elapsed.TotalMilliseconds;
        }

        public static void Mark(int section)
        {
            if (!On)
                return;
            var now = Watch.Elapsed.TotalMilliseconds;
            var spent = now - _sectionStart;
            if (section == Stat && spent > _slowScan)
            {
                _slowScan = spent;
                _slowName = Step;
            }
            Cur[section] += spent;
            _sectionStart = now;
        }

        private static void AppendTop(StringBuilder sb, double[] t, int n)
        {
            var used = new bool[t.Length];
            for (var k = 0; k < n; k++)
            {
                var best = -1;
                for (var i = 0; i < t.Length; i++)
                    if (i != Driver && !used[i] && (best < 0 || t[i] > t[best]))
                        best = i;
                if (best < 0 || t[best] < 0.05)
                    break;
                used[best] = true;
                sb.Append($" {Names[best]}={t[best]:0.0}ms");
            }
        }
    }
}
