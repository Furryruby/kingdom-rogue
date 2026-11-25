using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// J10: remembers the coin objects that left a monarch's purse (dropped with ↓, fell out of the bag, knocked out by an enemy,
    /// spilled by a purse downgrade, flying to a payable ...). When the monarch picks such a coin up again
    /// <see cref="EconomyEffects"/> must not roll the "extra coin" chance (王室税吏 / 点金), otherwise dropping and re-collecting farms coins.
    /// Research: every coin leaves a player wallet through <c>Wallet.DropCurrency</c> (callers: Player.CoinFellFromBag / OnReceiveDamageHandler /
    /// TryDropCurrency / UpdatePayState / Update, Wallet.PayTaxes / OnGameLossHandler / OnSailAwayHandler / TransferImportantCurrencies,
    /// Character.DropCurrency) or <c>Wallet.PrepareCurrencyObjectBeforeMoving</c> (pay animation); the mod's own purse-downgrade spill goes through
    /// <c>GameAccess.DropCoin(selfDropped: true)</c>. Only wallets with a <c>_playerRef</c> (1P and 2P monarch) are marked; coins of villagers and
    /// vagrants are ordinary world coins.
    /// </summary>
    internal static class CoinMarks
    {
        private static readonly HashSet<long> Marked = new();
        private static int _marks, _skips;

        public static int Count => Marked.Count;

        public static void Patch(Harmony harmony)
        {
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Wallet)).Where(m => m.Name == nameof(Wallet.DropCurrency)))
                PatchOne(harmony, m, nameof(DropCurrency_Postfix));
            var prepare = AccessTools.Method(typeof(Wallet), nameof(Wallet.PrepareCurrencyObjectBeforeMoving));
            PatchOne(harmony, prepare, nameof(Prepare_Postfix));
            // A pooled coin that comes back to life is a new coin.
            PatchOne(harmony, AccessTools.Method(typeof(DroppableCurrency), nameof(DroppableCurrency.OnEnable)), nameof(OnEnable_Prefix), prefix: true);
            PatchOne(harmony, AccessTools.Method(typeof(Managers), "OnLevelLoaded"), nameof(LevelLoaded_Postfix));
        }

        private static void PatchOne(Harmony harmony, System.Reflection.MethodBase m, string handler, bool prefix = false)
        {
            try
            {
                if (m == null)
                {
                    RogueLog.Warn($"CoinMarks: method for {handler} not found — self-dropped coins may farm the pickup bonus");
                    return;
                }
                var hm = new HarmonyMethod(typeof(CoinMarks), handler);
                if (prefix)
                    harmony.Patch(m, prefix: hm);
                else
                    harmony.Patch(m, postfix: hm);
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"CoinMarks: patching {handler} failed: {ex.Message}");
            }
        }

        public static void Mark(DroppableCurrency coin, string why)
        {
            if (coin == null)
                return;
            try
            {
                if (coin.CurrencyType != CurrencyType.Coins)
                    return;
                if (Marked.Add((long)coin.Pointer))
                    _marks++;
                if (Plugin.LogDamage.Value && _marks <= 400)
                    RogueLog.Info($"[coin] mark self-dropped ({why}) #{_marks}, marked now {Marked.Count}");
            }
            catch (Exception ex) { RogueLog.Debug("CoinMarks.Mark: " + ex.Message); }
        }

        public static bool Has(DroppableCurrency coin)
        {
            try { return coin != null && Marked.Count > 0 && Marked.Contains((long)coin.Pointer); }
            catch { return false; }
        }

        public static void Unmark(DroppableCurrency coin)
        {
            try
            {
                if (coin != null && Marked.Count > 0)
                    Marked.Remove((long)coin.Pointer);
            }
            catch { }
        }

        public static void NoteSkip(int total)
        {
            _skips++;
            if (Plugin.LogDamage.Value)
                RogueLog.Info($"[coin] skip self-dropped (#{_skips}, marked left {total})");
        }

        public static void Clear(string why)
        {
            if (Marked.Count > 0)
                RogueLog.Info($"[coin] cleared {Marked.Count} self-dropped marks ({why})");
            Marked.Clear();
        }

        private static void DropCurrency_Postfix(Wallet __instance, DroppableCurrency __result)
        {
            try
            {
                if (__result == null || __instance == null || __instance._playerRef == null)
                    return;
                Mark(__result, "DropCurrency");
            }
            catch (Exception ex) { RogueLog.Debug("DropCurrency_Postfix: " + ex.Message); }
        }

        private static void Prepare_Postfix(Wallet __instance, DroppableCurrency __result)
        {
            try
            {
                if (__result == null || __instance == null || __instance._playerRef == null)
                    return;
                Mark(__result, "PrepareCurrencyObjectBeforeMoving");
            }
            catch (Exception ex) { RogueLog.Debug("Prepare_Postfix: " + ex.Message); }
        }

        private static int _enableUnmarks;

        private static void OnEnable_Prefix(DroppableCurrency __instance)
        {
            try
            {
                // Diagnostic (LogDamage): a coin that is still marked when the pool re-enables it is treated as a new coin.
                if (Plugin.LogDamage.Value && Has(__instance) && _enableUnmarks++ < 80)
                    RogueLog.Info($"[coin] OnEnable cleared a marked coin (#{_enableUnmarks}, marked now {Marked.Count})");
            }
            catch { }
            Unmark(__instance);
        }

        private static void LevelLoaded_Postfix() => Clear("level loaded");
    }
}
