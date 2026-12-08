using System.Linq;
using KingdomRogue.Core;

namespace KingdomRogue.Systems
{
    /// <summary>G9: one total, split across the two purses. The odd coin goes to 1P. Solo pays 1P the whole amount.</summary>
    internal static class CoopPayout
    {
        public static (int a, int b) Give(int total)
        {
            var players = GameAccess.ActivePlayers().Where(p => p != null).ToList();
            if (total <= 0 || players.Count == 0)
                return (0, 0);
            if (players.Count < 2)
            {
                GameAccess.GiveCoins(players[0], total);
                RogueLog.Info($"[payout] total={total} -> {total}/0");
                return (total, 0);
            }
            var b = total / 2;
            var a = total - b;
            GameAccess.GiveCoins(players[0], a);
            if (b > 0)
                GameAccess.GiveCoins(players[1], b);
            RogueLog.Info($"[payout] total={total} -> {a}/{b}");
            return (a, b);
        }
    }
}
