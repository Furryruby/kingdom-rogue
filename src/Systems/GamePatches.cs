using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;

namespace KingdomRogue.Systems
{
    internal static class GamePatches
    {
        public static void Patch(Harmony harmony)
        {
            var lose = AccessTools.Method(typeof(Game), nameof(Game.Lose));
            if (lose != null)
                harmony.Patch(lose, postfix: new HarmonyMethod(typeof(GamePatches), nameof(Lose_Postfix)));
            else
                RogueLog.Warn("Game.Lose not found — runs will not end automatically");
        }

        private static void Lose_Postfix(bool __0)
        {
            try
            {
                if (__0)
                    return;
                StructureManager.ResetForRunEnd();
                RunManager.OnGameLost();
            }
            catch (Exception ex)
            {
                RogueLog.Error("Lose_Postfix: " + ex);
            }
        }
    }
}
