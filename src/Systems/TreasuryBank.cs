namespace KingdomRogue.Systems
{
    /// <summary>
    /// Placeholder for the treasury of K26 (branch v5-econ owns the real class). Same signatures, empty treasury:
    /// the treasury bond then always falls back to the monarch's purse. Replace with the v5-econ version when merging.
    /// </summary>
    internal static class TreasuryBank
    {
        public static int Balance => 0;

        public static bool TrySpend(int amount) => false;
    }
}
