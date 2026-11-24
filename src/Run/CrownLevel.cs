namespace KingdomRogue.Run
{
    /// <summary>
    /// Single entry point for the crown level (王冠等级) of the current run.
    /// TODO: the difficulty manager (docs/难度管理器.md) will own this value; until it exists the level is always 0,
    /// so every consumer (legacy point bonus, king-card cap penalty, ...) already goes through here.
    /// Practice mode (peaceful difficulty / cfg Difficulty.Practice) must also return 0 there.
    /// </summary>
    internal static class CrownLevel
    {
        public static int Current => 0;

        /// <summary>Legacy point multiplier numerator over 10: (1 + 0.1 × level) = (10 + level) / 10.</summary>
        public static int LegacyBonusTenths => 10 + Current;
    }
}
