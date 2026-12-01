using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>融合王卡里需要挂钩的部分。难民营刷人只在拿了卡、并且原版刚生成一个流民时跑一次。</summary>
    internal static class FusionCards
    {
        public static void Patch(Harmony harmony)
        {
            var spawn = AccessTools.Method(typeof(BeggarCamp), "SpawnBeggar");
            if (spawn != null)
                harmony.Patch(spawn, postfix: new HarmonyMethod(typeof(FusionCards), nameof(SpawnBeggar_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue] BeggarCamp.SpawnBeggar not found");
        }

        private static void SpawnBeggar_Postfix(BeggarCamp __instance)
        {
            if (!RunManager.HasRun || RunManager.Stats == null || !RunManager.Stats.CampTools || __instance == null)
                return;
            try
            {
                var list = __instance._beggars;
                if (list == null || list.Count == 0)
                    return;
                var beggar = list[list.Count - 1];
                var tag = RollTag();
                if (tag == null || beggar == null)
                    return;
                var character = beggar.GetComponent<Character>();
                var promoted = character != null ? character.Promote(tag, null) : null;
                RogueLog.Info(promoted != null
                    ? $"[KingdomRogue] camp beggar -> {tag} {promoted.name}"
                    : $"[KingdomRogue] camp beggar -> {tag} failed, left as beggar");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue] camp beggar roll failed: " + ex.Message);
            }
        }

        /// <summary>10/10/10/5/10，其余流民。没有长矛兵也没有狂战士时，那 10% 分给前四类。</summary>
        private static string RollTag()
        {
            var roll = UnityEngine.Random.value;
            var pike = MapUnits.Biome != MapUnits.Norselands && MapUnits.Biome >= 0;
            var zerk = MapUnits.Biome == MapUnits.Norselands;
            var defense = pike || zerk;
            if (!defense)
            {
                if (roll < 0.125f) return "Archer";
                if (roll < 0.25f) return "Worker";
                if (roll < 0.375f) return "Farmer";
                if (roll < 0.45f) return "Squire";
                return null;
            }
            if (roll < 0.10f) return "Archer";
            if (roll < 0.20f) return "Worker";
            if (roll < 0.30f) return "Farmer";
            if (roll < 0.35f) return "Squire";
            if (roll < 0.45f) return zerk ? "Berserker" : "Pikeman";
            return null;
        }
    }
}
