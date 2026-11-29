using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// G4 丰收集市. The raised cap is applied at runtime and put back to the vanilla value before the
    /// shop serializes, so a save made with the mod does not keep the bonus after the mod is off.
    /// A castle upgrade that writes a new max (neither our last write nor the remembered vanilla) becomes the new vanilla.
    /// </summary>
    internal static class ShopStock
    {
        private static readonly Dictionary<int, int> Vanilla = new();
        private static readonly Dictionary<int, int> Applied = new();

        public static void Patch(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(PayableShop), "Persistent_IBehaviour_RetrieveData");
            if (m == null)
            {
                RogueLog.Warn("[shop] PayableShop.Persistent_IBehaviour_RetrieveData not found");
                return;
            }
            harmony.Patch(m,
                prefix: new HarmonyMethod(typeof(ShopStock), nameof(Retrieve_Prefix)),
                postfix: new HarmonyMethod(typeof(ShopStock), nameof(Retrieve_Postfix)));
        }

        public static void Tick(int stacks)
        {
            if (!GameAccess.IsPlaying)
                return;
            foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
                if (shop != null)
                    Apply(shop, stacks);
        }

        /// <summary>Mod switched off, or a save is about to be written: put every touched shop back.</summary>
        public static void RestoreAll()
        {
            foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
            {
                if (shop == null)
                    continue;
                if (Vanilla.TryGetValue(shop.GetInstanceID(), out var v) && shop.maxItems != v)
                    shop.maxItems = v;
            }
        }

        public static void Dump()
        {
            foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
            {
                if (shop == null)
                    continue;
                var hit = KindOf(shop, out var kind);
                RogueLog.Info($"[shop] dump name={shop.name} kind={(hit ? kind : "-")} max={shop.maxItems} vanilla={(Vanilla.TryGetValue(shop.GetInstanceID(), out var v) ? v.ToString() : "?")}");
            }
        }

        private static void Retrieve_Prefix(PayableShop __instance)
        {
            if (__instance == null)
                return;
            if (Vanilla.TryGetValue(__instance.GetInstanceID(), out var v) && __instance.maxItems != v)
                __instance.maxItems = v;
        }

        private static void Retrieve_Postfix(PayableShop __instance)
        {
            if (__instance == null || !RunManager.HasRun)
                return;
            Apply(__instance, RunManager.Stats.ShopStockStacks);
        }

        private static void Apply(PayableShop shop, int stacks)
        {
            if (!KindOf(shop, out var kind))
                return;
            var id = shop.GetInstanceID();
            var cur = shop.maxItems;
            if (!Vanilla.TryGetValue(id, out var vanilla))
            {
                vanilla = cur;
                Vanilla[id] = cur;
                RogueLog.Info($"[shop] seen {kind}@{shop.transform.position.x:0} name={shop.name} max={cur}");
            }
            else if (cur != Applied.GetValueOrDefault(id, vanilla) && cur != vanilla)
            {
                vanilla = cur;
                Vanilla[id] = cur;
                RogueLog.Info($"[shop] {kind}@{shop.transform.position.x:0} vanilla cap -> {cur}");
            }
            var want = stacks <= 0 ? vanilla : Mathf.FloorToInt(vanilla * (1f + 0.5f * stacks));
            if (want < 1)
                want = 1;
            Applied[id] = want;
            if (cur == want)
                return;
            RogueLog.Info($"[shop] {kind}@{shop.transform.position.x:0} max {cur} -> {want} (stacks {stacks})");
            shop.maxItems = want;
            try { shop.LimitNumberOfItems(want); }
            catch (Exception ex) { RogueLog.Debug("[shop] LimitNumberOfItems: " + ex.Message); }
        }

        /// <summary>
        /// Bow / hammer / scythe / ninja / Norse shield shops / the Norse berserker recruit point.
        /// Pike shops, the berserker tower (knight shields), forges and ruler shrines are left alone.
        /// </summary>
        private static bool KindOf(PayableShop shop, out string kind)
        {
            kind = null;
            var name = shop.name ?? "";
            if (name.IndexOf("Pike", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (shop is PayableSidedShop sided)
            {
                switch (sided.sidedShopType)
                {
                    case PayableShop.ShopType.NinjaLeft:
                    case PayableShop.ShopType.NinjaRight:
                        kind = "Ninja";
                        return true;
                    case PayableShop.ShopType.ShieldShopLeft:
                    case PayableShop.ShopType.ShieldShopRight:
                        kind = "Shield";
                        return true;
                    case PayableShop.ShopType.PikeLeft:
                    case PayableShop.ShopType.PikeRight:
                        return false;
                    case PayableShop.ShopType.Bow:
                        kind = "Bow";
                        return true;
                    case PayableShop.ShopType.Hammer:
                        kind = "Hammer";
                        return true;
                    case PayableShop.ShopType.Scythe:
                        kind = "Scythe";
                        return true;
                }
            }
            if (Has(name, "Berserker") || Has(name, "Berzerker"))
            {
                if (Has(name, "Tower") || Has(name, "Shield"))
                    return false;
                kind = "Berserker";
                return true;
            }
            if (Has(name, "Ninja")) { kind = "Ninja"; return true; }
            if (Has(name, "Shield"))
            {
                if (Has(name, "Castle") || Has(name, "Tower"))
                    return false;
                kind = "Shield";
                return true;
            }
            if (Has(name, "Scythe") || Has(name, "Sickle")) { kind = "Scythe"; return true; }
            if (Has(name, "Hammer")) { kind = "Hammer"; return true; }
            if (Has(name, "Bow")) { kind = "Bow"; return true; }
            return false;
        }

        private static bool Has(string name, string part) =>
            name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
