using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 可行性探针。两个开关默认关：关着的时候挂钩只读一个布尔就返回，不搜索、不分配。
    /// 额外箭走现成的 <see cref="ArrowAttack.FireArrow"/>，不再次进入 <see cref="Archer.PlayerShoot"/>。
    /// 登船加分只在原版 <c>CalculateEmbarkeeScore</c> 里加，那是摇铃时才跑的。
    /// </summary>
    internal static class FeasibilityProbe
    {
        private static float _nextSlotTry;
        private static bool _slotRequested;
        private static int _extraDepth;
        private static int _extraLogs;
        private static int _embarkLogs;
        private static bool _refused;

        /// <summary>只在测试槽位 3（基础战役 ch0_c2）里做事。其他存档，包括继续上次的局，直接返回。</summary>
        private static bool OnTestSlot()
        {
            if (GameAccess.CampaignKey == "ch0_c2")
                return true;
            if (!_refused && (ProbeArrowOn() || ProbeEmbarkOn()))
            {
                _refused = true;
                RogueLog.Info($"[KingdomRogue][probe] refused on {GameAccess.CampaignKey ?? "?"} (only ch0_c2)");
            }
            return false;
        }

        private static bool ProbeArrowOn() => Plugin.ProbeExtraArrow != null && Plugin.ProbeExtraArrow.Value;
        private static bool ProbeEmbarkOn() => Plugin.ProbeEmbarkRank != null && Plugin.ProbeEmbarkRank.Value;

        /// <summary>Alt+Shift+F3：把离君主最近的工匠晋升成狂战士、最近的农民晋升成长枪兵，并记下是不是同一个对象。</summary>
        public static void PromoteNearest()
        {
            if (!OnTestSlot())
            {
                RogueLog.Info("[KingdomRogue][probe] promote skipped: not slot 3");
                RunManager.Push("探针只在槽位 3 里运行", Color.cyan);
                return;
            }
            var player = GameAccess.MainPlayer();
            var x = player != null ? player.transform.position.x : 0f;
            TryPromote<Worker>("Berserker", x);
            TryPromote<Farmer>("Pikeman", x);
        }

        private static void TryPromote<T>(string tag, float x) where T : Component
        {
            T best = null;
            var bestDist = float.MaxValue;
            foreach (var unit in GameAccess.FindAll<T>())
            {
                if (unit == null)
                    continue;
                var dist = Mathf.Abs(unit.transform.position.x - x);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = unit;
                }
            }
            if (best == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] no {typeof(T).Name} near the monarch");
                RunManager.Push($"探针：附近没有{typeof(T).Name}", Color.cyan);
                return;
            }
            var before = best.gameObject;
            var beforeId = before.GetInstanceID();
            var character = best.GetComponent<Character>();
            Character promoted = null;
            try
            {
                promoted = character != null ? character.Promote(tag, null) : null;
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"[KingdomRogue][probe] Promote {typeof(T).Name} -> {tag} threw: {ex.Message}");
                return;
            }
            if (promoted == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] Promote {before.name}#{beforeId} -> {tag} returned null");
                RunManager.Push($"探针：{typeof(T).Name} 晋升 {tag} 失败", Color.cyan);
                return;
            }
            var same = promoted.gameObject.GetInstanceID() == beforeId;
            RogueLog.Info($"[KingdomRogue][probe] Promote {typeof(T).Name} -> {tag}: {before.name}#{beforeId} -> {promoted.name}#{promoted.gameObject.GetInstanceID()} sameObject={same}");
            RunManager.Push($"探针：{typeof(T).Name}→{tag}，{(same ? "仍是同一个对象" : "换成了新对象")}", Color.cyan);
        }

        /// <summary>只在 <see cref="Plugin.LoadTestSlot"/> 打开时，每秒尝试把存档菜单切到槽位 3。关着就立刻返回。</summary>
        public static void Tick()
        {
            if (Plugin.LoadTestSlot == null || !Plugin.LoadTestSlot.Value || _slotRequested)
                return;
            if (GameAccess.CampaignKey == "ch0_c2")
            {
                _slotRequested = true;
                RogueLog.Info("[KingdomRogue][probe] already on slot 3 (ch0_c2)");
                return;
            }
            if (Time.unscaledTime < _nextSlotTry)
                return;
            _nextSlotTry = Time.unscaledTime + 1f;
            try
            {
                var menus = GameAccess.FindAll<global::UI.SaveSlotsMenu>(true);
                var menu = menus != null && menus.Length > 0 ? menus[0] : null;
                if (menu == null)
                    return;
                _slotRequested = true;
                RogueLog.Info($"[KingdomRogue][probe] LoadCampaign(2) from {GameAccess.CampaignKey ?? "menu"}");
                menu.LoadCampaign(2);
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue][probe] LoadCampaign(2) failed: " + ex.Message);
            }
        }

        public static void Patch(Harmony harmony)
        {
            var shoot = AccessTools.Method(typeof(Archer), "PlayerShoot");
            if (shoot != null)
                harmony.Patch(shoot, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(PlayerShoot_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] Archer.PlayerShoot not found");

            var score = AccessTools.Method(typeof(EmbarkableRegistrar), "CalculateEmbarkeeScore");
            if (score != null)
                harmony.Patch(score, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(Score_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] CalculateEmbarkeeScore not found");
        }

        private static void PlayerShoot_Postfix(Archer __instance)
        {
            if (!ProbeArrowOn() || !OnTestSlot() || _extraDepth > 0 || __instance == null)
                return;
            var attack = __instance.ActiveArrowAttack;
            var target = __instance._shootingTarget;
            if (attack == null || target == null)
                return;
            _extraDepth++;
            try
            {
                attack.FireArrow(__instance.gameObject, target, false, false, false);
                if (_extraLogs < 30)
                {
                    _extraLogs++;
                    RogueLog.Info($"[KingdomRogue][probe] extra arrow from {__instance.name} -> {target.name}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue][probe] extra arrow failed: " + ex.Message);
            }
            finally
            {
                _extraDepth--;
            }
        }

        private static void Score_Postfix(EmbarkableRegistrar __instance, int embarkeeIndex, int slotIndex, ref int __result)
        {
            if (!ProbeEmbarkOn() || !OnTestSlot() || __instance == null)
                return;
            try
            {
                var list = __instance._tempUnitCache;
                if (list == null || embarkeeIndex < 0 || embarkeeIndex >= list.Count)
                    return;
                var embarkee = list[embarkeeIndex];
                var go = embarkee != null ? embarkee.gameObject : null;
                var knight = go != null ? go.GetComponent<Knight>() : null;
                var coins = knight != null ? HarvestBond.SpecialCoinCount(knight) : 0;
                var iron = knight != null && HarvestBond.HasIronSword(knight);
                var bonus = coins * 10000 + (iron ? 100 : 0);
                if (bonus != 0)
                    __result += bonus;
                if (_embarkLogs < 40)
                {
                    _embarkLogs++;
                    RogueLog.Info($"[KingdomRogue][probe] embark idx={embarkeeIndex} slot={slotIndex} score={__result} coins={coins} iron={iron} unit={(go != null ? go.name : "?")}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue][probe] embark score failed: " + ex.Message);
            }
        }
    }
}
