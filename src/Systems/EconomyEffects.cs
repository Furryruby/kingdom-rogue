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
                if (!__result || !RunManager.HasRun || __0 == null || __0.CurrencyType != CurrencyType.Coins || __instance._playerRef == null)
                    return;
                var chance = RunManager.Stats.CoinBonusChance + RunManager.Stats.GoldTouchChance;
                if (__state)
                {
                    // The coin came out of a monarch's purse (dropped, fell out, knocked out, spilled): no bonus roll and no 漏财,
                    // or dropping and re-collecting would farm (or bleed) coins.
                    if (chance > 0f)
                        CoinMarks.NoteSkip(CoinMarks.Count);
                    return;
                }
                var vanish = DifficultyManager.CoinVanishChance;
                if (vanish > 0f && UnityEngine.Random.value < vanish)
                {
                    __instance.RemoveCurrency(CurrencyType.Coins, 1);
                    DifficultyManager.NoteFirst(CrownKind.CoinVanish, $"picked-up coin vanished ({vanish:0.##}), purse now {__instance.Coins}");
                    if (Plugin.LogDifficulty.Value)
                        RogueLog.Info($"[difficulty] coin vanished on pickup ({vanish:0.##})");
                    return;
                }
                if (chance <= 0f)
                    return;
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
            if (stats.InterestPct > 0f)
            {
                // K26: both monarchs' purses (main + spare purse at level III+) earn one interest together, capped once, paid into the treasury.
                GameAccess.SumWallets(out var c0, out var c1, out _, out _);
                var coop = DifficultyManager.CoopNow;
                var spare = RunManager.Run != null && stats.PurseLevel >= 3 ? RunManager.Run.SpareCoins : 0;
                var sum = (coop ? c0 + c1 : c0) + spare;
                var rate = coop ? stats.InterestPct * 0.5f : stats.InterestPct;
                var interest = Mathf.Min(stats.InterestCap, Mathf.FloorToInt(sum * rate));
                if (coop)
                    RogueLog.Info($"[bank] interest coop base={(spare > 0 ? $"{c0}+{c1}+{spare}" : $"{c0}+{c1}")} rate={stats.InterestPct * 100f:0}%x0.5 -> {interest} (cap {stats.InterestCap})");
                else
                    RogueLog.Info($"[bank] interest base={sum} rate={stats.InterestPct * 100f:0}% -> {interest} (cap {stats.InterestCap})");
                if (interest > 0)
                {
                    TreasuryBank.AddInterest(interest);
                    RunManager.Push($"皇家银行：+{interest} 利息存进国库（国库 {TreasuryBank.Balance}）", RunManager.SchoolColor(School.Treasury));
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
                    HarvestEffects.CampCount(camp);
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
