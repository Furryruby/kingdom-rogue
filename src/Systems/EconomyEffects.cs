using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    internal static class EconomyEffects
    {
        public static void Patch(Harmony harmony)
        {
            var suck = AccessTools.Method(typeof(Wallet), nameof(Wallet.SuckCurrency));
            if (suck != null)
                harmony.Patch(suck, prefix: new HarmonyMethod(typeof(EconomyEffects), nameof(SuckCurrency_Prefix)),
                    postfix: new HarmonyMethod(typeof(EconomyEffects), nameof(SuckCurrency_Postfix)));
            else
                RogueLog.Warn("Wallet.SuckCurrency not found — coin pickup bonus disabled");
            CoinMarks.Patch(harmony);
        }

        // J10: read the "self-dropped" mark before the game consumes (and possibly deactivates) the coin.
        private static void SuckCurrency_Prefix(DroppableCurrency __0, out bool __state)
        {
            __state = false;
            try { __state = CoinMarks.Has(__0); }
            catch { }
        }

        private static void SuckCurrency_Postfix(Wallet __instance, DroppableCurrency __0, bool __result, bool __state)
        {
            try
            {
                if (__state && __result)
                    CoinMarks.Unmark(__0, "consumed");   // consumed: the mark never outlives the coin
                if (!__result || !RunManager.HasRun)
                    return;
                var chance = RunManager.Stats.CoinBonusChance + RunManager.Stats.GoldTouchChance;
                if (chance <= 0f || __0 == null || __0.CurrencyType != CurrencyType.Coins)
                    return;
                if (__instance._playerRef == null)
                    return;
                if (__state)
                {
                    // The coin came out of a monarch's purse (dropped, fell out, knocked out, spilled): no bonus roll, or dropping and re-collecting would farm coins.
                    CoinMarks.NoteSkip(CoinMarks.Count);
                    return;
                }
                var bonus = (int)chance + (UnityEngine.Random.value < chance - (int)chance ? 1 : 0);
                if (Plugin.LogDamage.Value)
                    RogueLog.Info($"[coin] pickup chance={chance:P0} bonus={bonus}" + (CoinMarks.FateOf(__0) is { } fate ? $" (was marked, lost: {fate})" : ""));
                if (bonus > 0)
                    __instance.AddCurrency(CurrencyType.Coins, bonus);
            }
            catch (Exception ex)
            {
                RogueLog.Debug("SuckCurrency_Postfix: " + ex.Message);
            }
        }

        public static void OnDawn(RunState run, RogueStats stats)
        {
            // 诅咒「漏底钱袋」: lose a share of the purse before any dawn income.
            if (stats.DawnPurseLossPct > 0f)
            {
                foreach (var player in GameAccess.ActivePlayers())
                {
                    var coins = player.wallet?.Coins ?? 0;
                    var loss = Mathf.FloorToInt(coins * Mathf.Min(0.9f, stats.DawnPurseLossPct));
                    if (loss <= 0)
                        continue;
                    var paid = GameAccess.TakeCoins(player, loss);
                    RunManager.Push($"漏底钱袋：流失 {paid} 金币", RunManager.SchoolColor(School.Blood));
                }
            }

            if (stats.InterestPct > 0f)
            {
                foreach (var player in GameAccess.ActivePlayers())
                {
                    var coins = SynergyEffects.InterestBase(player); // main purse (+ spare purse at level III+)
                    var interest = DifficultyManager.CutInterest(Mathf.Min(stats.InterestCap, Mathf.FloorToInt(coins * stats.InterestPct)));
                    if (interest <= 0)
                        continue;
                    GameAccess.GiveCoins(player, interest);
                    RunManager.Push($"皇家银行：+{interest} 利息", RunManager.SchoolColor(School.Treasury));
                }
            }

            if (stats.GemEveryNDawns > 0 && run.DawnCount % stats.GemEveryNDawns == 0)
            {
                GameAccess.GiveCoins(GameAccess.MainPlayer(), 1, CurrencyType.Gems);
                RunManager.Push("宝石矿脉：+1 宝石", new Color(0.6f, 1f, 0.9f));
            }

            if (stats.BeggarsPerDawn > 0)
            {
                var spawned = 0;
                // SpawnBeggar ignores the camp limit, so only fill the camp up to maxBeggars (raised by the card in StatApplier).
                foreach (var camp in GameAccess.FindAll<BeggarCamp>())
                {
                    if (camp == null)
                        continue;
                    var list = camp._beggars;
                    var room = camp.maxBeggars - (list != null ? list.Count : 0);
                    for (var i = 0; i < Math.Min(stats.BeggarsPerDawn, room); i++)
                    {
                        try { camp.SpawnBeggar(); spawned++; }
                        catch (Exception ex) { RogueLog.Debug("SpawnBeggar: " + ex.Message); }
                    }
                }
                if (spawned > 0)
                    RunManager.Push($"流民收容所：{spawned} 名流民前来投奔", RunManager.SchoolColor(School.Harvest));
            }
        }
    }
}
