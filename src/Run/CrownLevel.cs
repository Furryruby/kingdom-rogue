namespace KingdomRogue.Run
{
    /// <summary>
    /// Single entry point for the crown level (王冠等级) of the current run.
    /// Owned by <see cref="DifficultyManager"/>: the level locked for the current run (0 in practice mode or with no run).
    /// </summary>
    internal static class CrownLevel
    {
        public static int Current => DifficultyManager.Level;

        /// <summary>Legacy point multiplier numerator over 10: (1 + 0.1 × level) = (10 + level) / 10.</summary>
        public static int LegacyBonusTenths => 10 + Current;
    }
}
