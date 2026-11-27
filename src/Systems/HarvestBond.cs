using System;
using System.Collections.Generic;

namespace KingdomRogue.Systems
{
    /// <summary>K33 丰收 bond (铁剑 / 特殊金币).</summary>
    internal static class HarvestBond
    {
        public const int CapPerCoin = 6, AttackPerCoin = 2;

        /// <summary>Special coins held per knight / squire (by object pointer).</summary>
        private static readonly Dictionary<IntPtr, int> Held = new();

        /// <summary>After a level load the bonuses are handed out again before over-cap coins are clamped.</summary>
        public static bool RestorePending { get; private set; }

        private static int HeldBy(Knight k) => k != null && Held.TryGetValue(k.Pointer, out var n) ? n : 0;
        public static int CapBonus(Knight k) => HeldBy(k) * CapPerCoin;
        public static int AttackBonus(Knight k) => HeldBy(k) * AttackPerCoin;
    }
}
