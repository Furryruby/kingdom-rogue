using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>狩猎图腾、皮货贸易、宝石矿脉给出的宝石。本局最多 10 颗；满额后碎片改掉 5 枚金币。</summary>
    internal static class CardGems
    {
        public const int Cap = 10;
        public const float SpeedPerGem = 0.05f;
        public const float SpeedCap = 0.50f;
        public const int CoinsPerShard = 5;

        public static int Gained => RunManager.HasRun && RunManager.Run != null ? RunManager.Run.CardGemsGained : 0;

        public static bool AtCap => Gained >= Cap;

        public static float AttackSpeedBonus => Mathf.Min(SpeedCap, SpeedPerGem * Gained);

        public static bool TryGiveGem(string why)
        {
            if (!RunManager.HasRun || RunManager.Run == null)
                return false;
            var run = RunManager.Run;
            if (run.CardGemsGained >= Cap)
            {
                RogueLog.Info($"[cardgem] skip gem from {why}: gained={run.CardGemsGained}/{Cap}");
                return false;
            }
            GameAccess.GiveCoins(GameAccess.MainPlayer(), 1, CurrencyType.Gems);
            run.CardGemsGained++;
            RunManager.MarkDirty();
            RogueLog.Info($"[cardgem] +1 gem from {why}: gained={run.CardGemsGained}/{Cap} atkspd +{AttackSpeedBonus * 100f:0}%");
            RunManager.Push($"{why}：+1 宝石（卡牌宝石 {run.CardGemsGained}/{Cap}）", new Color(0.6f, 1f, 0.9f));
            StatApplier.ForceNextTick();
            return true;
        }

        /// <summary>掉 1 块碎片。已满 10 颗时改掉 5 枚金币，返回 false。</summary>
        public static bool TryDropShard(Vector3 position, string why)
        {
            if (!RunManager.HasRun || RunManager.Run == null)
                return false;
            if (AtCap)
            {
                GameAccess.DropCoin(position, CoinsPerShard);
                RogueLog.Info($"[cardgem] shard replaced by {CoinsPerShard} coins ({why}): gained={Gained}/{Cap}");
                RunManager.Push($"卡牌宝石已满 {Cap} 颗，碎片改为 {CoinsPerShard} 枚金币", RunManager.SchoolColor(Data.School.Hunt), 5f);
                return false;
            }
            return true;
        }

        public static void ConvertShards(RunState run, int perGem, string why)
        {
            if (run == null || perGem <= 0)
                return;
            while (run.GemShards >= perGem)
            {
                if (AtCap)
                {
                    RogueLog.Info($"[cardgem] shards held {run.GemShards} but gem cap reached, no convert ({why})");
                    break;
                }
                run.GemShards -= perGem;
                TryGiveGem(why);
            }
        }
    }
}
