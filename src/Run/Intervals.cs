using System;

namespace KingdomRogue.Run
{
    /// <summary>
    /// Draft spacing and negative spacing. The level-16 crown adds one day to drafts only.
    /// That extra day follows the chosen crown (<see cref="DifficultyManager.Level"/>), not
    /// <see cref="DifficultyManager.EffectiveLevel"/>: other crown pressure still waits for
    /// ActivateAfterDay, but a level-16 run must already skip dawn 4 (4 % 4 == 0).
    /// Practice mode reports level 0, so peaceful games keep the configured interval.
    /// </summary>
    internal static class Intervals
    {
        public static int NegativeDays() => Math.Max(1, Plugin.DraftEveryNDawns?.Value ?? 4);

        public static int DraftDays()
        {
            var n = NegativeDays();
            if (DifficultyManager.Level >= 16)
                n++;
            return Math.Max(1, n);
        }
    }
}
