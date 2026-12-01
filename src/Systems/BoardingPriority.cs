using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 敲钟登船时改原版代价。原版分数越小越先上，所以特殊金币、铁剑、老兵从代价里减。
    /// 只在游戏自己算登船代价时跑，不搜索全图。
    /// </summary>
    internal static class BoardingPriority
    {
        private static readonly HashSet<IntPtr> Veterans = new();
        private static int _logs;

        public static void MarkVeteran(Knight knight, bool veteran)
        {
            if (knight == null)
                return;
            if (veteran)
                Veterans.Add(knight.Pointer);
            else
                Veterans.Remove(knight.Pointer);
        }

        public static bool IsVeteran(Knight knight) => knight != null && Veterans.Contains(knight.Pointer);

        public static void Patch(Harmony harmony)
        {
            var score = AccessTools.Method(typeof(EmbarkableRegistrar), "CalculateEmbarkeeScore");
            if (score != null)
                harmony.Patch(score, postfix: new HarmonyMethod(typeof(BoardingPriority), nameof(Score_Postfix)));
            else
                RogueLog.Warn("[boarding] CalculateEmbarkeeScore not found");
        }

        private static void Score_Postfix(EmbarkableRegistrar __instance, int embarkeeIndex, ref int __result)
        {
            if (!RunManager.HasRun || __instance == null)
                return;
            try
            {
                var list = __instance._tempUnitCache;
                if (list == null || embarkeeIndex < 0 || embarkeeIndex >= list.Count)
                    return;
                var embarkee = list[embarkeeIndex];
                var go = embarkee != null ? embarkee.gameObject : null;
                var knight = go != null ? go.GetComponent<Knight>() : null;
                if (knight == null)
                    return;
                var coins = HarvestBond.SpecialCoinCount(knight);
                var iron = HarvestBond.HasIronSword(knight);
                var veteran = IsVeteran(knight);
                var bonus = coins * 1000000 + (iron ? 100000 : 0) + (veteran ? 10000 : 0);
                if (bonus == 0)
                    return;
                __result -= bonus;
                if (_logs < 16)
                {
                    _logs++;
                    RogueLog.Info($"[boarding] {go.name} coins={coins} iron={iron} veteran={veteran} cost={__result}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[boarding] score failed: " + ex.Message);
            }
        }
    }
}
