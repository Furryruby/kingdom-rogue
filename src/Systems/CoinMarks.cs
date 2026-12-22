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
        // coin pointer -> unscaled expiry time. Coins are pooled and (de)activated by range culling, so a mark must NOT be dropped on OnEnable
        // (v3 验收 C1：这样会让约一半自己丢的币重新触发加成)；改为只靠"被捡走即消耗"和过期（防止付给建筑后消失的币把陈旧标记留给复用同指针的新币）。
        private static readonly Dictionary<long, float> Marked = new();
        private const float DropTtl = 900f;   // 丢在地上的币：15 分钟（真实时间）
        private const float PayTtl = 20f;     // 飞向建筑的付款币：很快就会消失
        private static float Now => Time.realtimeSinceStartup;
        private static int _marks, _skips;

        public static int Count => Marked.Count;

        public static void Patch(Harmony harmony)
        {
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Wallet)).Where(m => m.Name == nameof(Wallet.DropCurrency)))
                PatchOne(harmony, m, nameof(DropCurrency_Postfix));
            var prepare = AccessTools.Method(typeof(Wallet), nameof(Wallet.PrepareCurrencyObjectBeforeMoving));
            PatchOne(harmony, prepare, nameof(Prepare_Postfix));
            // 不再在 OnEnable 清标记：远离/靠近时币会被范围剔除后重新激活（C1 验收：约一半自己丢的币因此被当成新币）。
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
                var key = (long)coin.Pointer;
                var ttl = why == "PrepareCurrencyObjectBeforeMoving" ? PayTtl : DropTtl;
                if (!Marked.ContainsKey(key))
                    _marks++;
                // DropCurrency 和付款路径都可能标同一枚币：取较长的过期时间
                var until = Now + ttl;
                if (!Marked.TryGetValue(key, out var old) || until > old)
                    Marked[key] = until;
                if (Plugin.LogDamage.Value && _marks <= 400)
                    RogueLog.Info($"[coin] mark self-dropped ({why}) #{_marks}, marked now {Marked.Count}");
            }
            catch (Exception ex) { RogueLog.Debug("CoinMarks.Mark: " + ex.Message); }
        }

        public static bool Has(DroppableCurrency coin)
        {
            try
            {
                if (coin == null || Marked.Count == 0)
                    return false;
                var key = (long)coin.Pointer;
                if (!Marked.TryGetValue(key, out var until))
                    return false;
                if (until >= Now)
                    return true;
                Marked.Remove(key);   // expired
                return false;
            }
            catch { return false; }
        }

        // Diagnostic: why a once-marked coin lost its mark (key = coin pointer).
        private static readonly Dictionary<long, string> Fate = new();

        public static string FateOf(DroppableCurrency coin)
        {
            try { return coin != null && Fate.TryGetValue((long)coin.Pointer, out var f) ? f : null; }
            catch { return null; }
        }

        public static void Unmark(DroppableCurrency coin, string why = "unmark")
        {
            try
            {
                if (coin != null && Marked.Count > 0 && Marked.Remove((long)coin.Pointer) && Plugin.LogDamage.Value)
                {
                    if (Fate.Count > 300) Fate.Clear();
                    Fate[(long)coin.Pointer] = why;
                }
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
                if (__result.CurrencyType == CurrencyType.Coins)
                    Promotions.OnBuildingCoins(1);
            }
            catch (Exception ex) { RogueLog.Debug("Prepare_Postfix: " + ex.Message); }
        }

        private static void LevelLoaded_Postfix() => Clear("level loaded");
    }
}
