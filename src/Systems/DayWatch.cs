using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>One labor line at dawn, noon and dusk so a day without noon raids can be checked from the log.</summary>
    internal static class DayWatch
    {
        private static int _dawn = int.MinValue;
        private static bool _noon, _dusk;

        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            float now, start, end;
            try
            {
                now = dir.currentTime;
                start = dir.dayStart;
                end = dir.dayEnd;
            }
            catch { return; }
            var dawn = RunManager.Run.DawnCount;
            if (dawn != _dawn)
            {
                _dawn = dawn;
                _noon = _dusk = false;
                Log("dawn");
            }
            var noon = (start + end) * 0.5f;
            if (!_noon && now >= noon)
            {
                _noon = true;
                Log("noon");
            }
            if (!_dusk && end > start && now >= end - 0.02f)
            {
                _dusk = true;
                Log("dusk");
            }
        }

        private static void Log(string phase)
        {
            var farmers = 0;
            var working = 0;
            foreach (var f in GameAccess.FindAll<Farmer>())
            {
                if (f == null)
                    continue;
                farmers++;
                if (f._farmland != null)
                    working++;
            }
            var free = 0;
            var hunting = 0;
            foreach (var a in GameAccess.FindAll<Archer>())
            {
                if (a == null)
                    continue;
                try
                {
                    if (a.HasKnight())
                        continue;
                }
                catch { continue; }
                free++;
                if (a._huntingTarget != null)
                    hunting++;
            }
            RogueLog.Info($"[labor] dawn={RunManager.Run.DawnCount} phase={phase} farmers={working}/{farmers} hunters={hunting}/{free}");
        }
    }
}
