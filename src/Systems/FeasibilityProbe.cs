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
        private static int _extraDepth;
        private static int _extraLogs;
        private static int _embarkLogs;
        private static bool _refused;
        private static bool _loggedCampaign;
        private static int _bellWait;
        private static bool _didBell;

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

        /// <summary>继续游戏读的不是我们写进 currentCampaign 的值。测试开关打开时，让这次读取直接返回槽位 3。</summary>
        private static void CampaignIndex_Postfix(ref int __result)
        {
            if (Plugin.LoadTestSlot == null || !Plugin.LoadTestSlot.Value || __result == 2)
                return;
            if (!_loggedCampaign)
            {
                _loggedCampaign = true;
                RogueLog.Info($"[KingdomRogue][probe] currentCampaign read {__result} -> 2");
            }
            __result = 2;
        }

        public static void Tick()
        {
            if (!ProbeEmbarkOn() || _didBell || !RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            if (GameAccess.CampaignKey != "ch0_c2")
                return;
            if (++_bellWait < 180)
                return;
            _didBell = true;
            RogueLog.Info("[KingdomRogue][probe] ringing boat bells");
            VoyageEffects.DebugSummon();
            UnitSpawner.SpawnNearPlayer("Pikeman", 1);
        }

        public static void Patch(Harmony harmony)
        {
            var campaign = AccessTools.PropertyGetter(typeof(GlobalSaveData), "currentCampaign");
            if (campaign != null)
                harmony.Patch(campaign, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(CampaignIndex_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] currentCampaign getter not found");

            var shoot = AccessTools.Method(typeof(Archer), "FireArrow", new[] { typeof(int), typeof(bool) });
            if (shoot != null)
                harmony.Patch(shoot, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(PlayerShoot_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] Archer.FireArrow not found");

            var score = AccessTools.Method(typeof(EmbarkableRegistrar), "CalculateEmbarkeeScore");
            if (score != null)
                harmony.Patch(score, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(Score_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] CalculateEmbarkeeScore not found");
        }

        private static void PlayerShoot_Postfix(Archer __instance)
        {
            if (_extraDepth > 0 || __instance == null)
                return;
            var stats = RunManager.HasRun ? RunManager.Stats : null;
            var probe = ProbeArrowOn() && OnTestSlot();
            var paidCard = stats != null && stats.PaidExtraArrow;
            var freeCard = stats != null && stats.ExtraArrowChance > 0f && UnityEngine.Random.value < stats.ExtraArrowChance;
            if (!probe && !paidCard && !freeCard)
                return;
            var attack = __instance.ActiveArrowAttack;
            var target = __instance._shootingTarget;
            if (attack == null || target == null)
                return;
            string pocket = null;
            var mainBefore = 0;
            var mainAfter = 0;
            if (paidCard || probe)
            {
                var main = GameAccess.MainPlayer();
                mainBefore = GameAccess.Coins(main);
                pocket = TakeShotCoin(__instance);
                mainAfter = GameAccess.Coins(main);
                if (pocket == null && !freeCard)
                {
                    if (_extraLogs < 8)
                    {
                        _extraLogs++;
                        RogueLog.Info($"[KingdomRogue][probe] no extra arrow, no coin in archer/treasury/spare, main {mainBefore}->{mainAfter}");
                    }
                    return;
                }
            }
            _extraDepth++;
            try
            {
                attack.FireArrow(__instance.gameObject, target, false, false, false);
                if (_extraLogs < 12)
                {
                    _extraLogs++;
                    RogueLog.Info($"[KingdomRogue][probe] extra arrow from {__instance.name} -> {target.name} paid={pocket} main {mainBefore}->{mainAfter}");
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

        /// <summary>弓手钱袋，然后国库，然后备用钱袋。不扣君主主钱袋。</summary>
        private static bool _seededArcher;

        private static string TakeShotCoin(Archer archer)
        {
            var wallet = archer.Wallet;
            if (!_seededArcher && wallet != null && wallet.Coins <= 0)
            {
                wallet.AddCurrency(CurrencyType.Coins, 1);
                _seededArcher = true;
            }
            if (wallet != null && wallet.Coins > 0)
            {
                wallet.RemoveCurrency(CurrencyType.Coins, 1);
                return "archer";
            }
            if (TreasuryBank.TrySpend(1))
                return "treasury";
            var run = RunManager.Run;
            if (run != null && run.SpareCoins > 0)
            {
                run.SpareCoins--;
                if (run.SpareFrom0 > 0)
                    run.SpareFrom0--;
                else if (run.SpareFrom1 > 0)
                    run.SpareFrom1--;
                return "spare";
            }
            return null;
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
