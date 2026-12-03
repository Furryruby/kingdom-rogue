using KingdomRogue.Core;
using KingdomRogue.Run;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// AC-G6-8: one line at dawn, noon and dusk.
    /// Farmers "in the fields" have a farmland, a job, or are foraging.
    /// Free archers have no knight; hunting ones have a hunting target (or ShouldHunt).
    /// </summary>
    internal static class WorkWatch
    {
        private static DayPhase _phase = (DayPhase)(-1);
        private static bool _noon;
        private static bool _dawnLogged;
        private static int _day = int.MinValue;

        public static void Reset()
        {
            _phase = (DayPhase)(-1);
            _noon = false;
            _dawnLogged = false;
            _day = int.MinValue;
        }

        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            DayPhase phase;
            float time;
            int day;
            try
            {
                time = dir.currentTime;
                day = dir.CurrentIslandDays;
                phase = dir.CurrentTimesOfDay != null ? dir.CurrentTimesOfDay.GetDayPhase(time) : (dir.IsDaytime ? DayPhase.Day : DayPhase.Night);
            }
            catch { return; }

            if (day != _day)
            {
                _day = day;
                _noon = false;
                _phase = (DayPhase)(-1);
            }
            if (phase != _phase)
            {
                _phase = phase;
                if (phase == DayPhase.Dawn)
                    NoteDawn();
                else
                {
                    _dawnLogged = false;
                    if (phase == DayPhase.Evening)
                        Log("dusk");
                }
            }
            if (!_noon && phase == DayPhase.Day)
            {
                float start = 0f, end = 1f;
                try { start = dir.dayStart; end = dir.dayEnd; } catch { }
                if (time >= (start + end) / 2f)
                {
                    _noon = true;
                    Log("noon");
                }
            }
        }

        /// <summary>Mod dawn (RunManager.OnDawn). A fast clock can step over the short Dawn phase, so this is the line the draft tests should see.</summary>
        public static void NoteDawn()
        {
            if (_dawnLogged)
                return;
            _dawnLogged = true;
            Log("dawn");
        }

        private static void Log(string when)
        {
            var farmers = 0;
            var farming = 0;
            foreach (var f in GameAccess.FindAll<Farmer>())
            {
                if (f == null)
                    continue;
                farmers++;
                if (f._farmland != null || f._currentJob != null || f._isForaging)
                    farming++;
            }
            var free = 0;
            var hunting = 0;
            foreach (var a in GameAccess.FindAll<Archer>())
            {
                if (a == null)
                    continue;
                bool knight;
                try { knight = a.HasKnight(); }
                catch { knight = a._knight != null; }
                if (knight)
                    continue;
                free++;
                var hunt = a._huntingTarget != null;
                if (!hunt)
                {
                    try { hunt = a.ShouldHunt(); }
                    catch { hunt = false; }
                }
                if (hunt)
                    hunting++;
            }
            RogueLog.Info($"[work] {when} farmers {farming}/{farmers} archers {hunting}/{free}");
        }
    }
}
