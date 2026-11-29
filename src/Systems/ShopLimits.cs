using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 丰收集市: runtime shop stock caps. The vanilla number is remembered and written back before a save,
    /// so turning the mod off restores the original limit.
    /// </summary>
    internal static class ShopLimits
    {
        public const string CardId = "harvest_market";
        private static readonly Dictionary<int, int> Base = new();
        private static readonly Dictionary<int, int> Applied = new();
        private static bool _catalogued;

        public static void Patch(Harmony harmony)
        {
            var save = AccessTools.Method(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) });
            if (save != null)
                harmony.Patch(save, prefix: new HarmonyMethod(typeof(ShopLimits), nameof(BeforeSave)),
                    postfix: new HarmonyMethod(typeof(ShopLimits), nameof(AfterSave)));
        }

        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            try
            {
                Catalog();
                var stacks = RunManager.Run.Stacks(CardId);
                foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
                {
                    if (shop == null || !Affected(shop))
                        continue;
                    var id = shop.GetInstanceID();
                    if (!Base.TryGetValue(id, out var vanilla))
                    {
                        vanilla = shop.maxItems;
                        Base[id] = vanilla;
                    }
                    else if (Applied.TryGetValue(id, out var applied) && shop.maxItems != applied && shop.maxItems != vanilla)
                    {
                        vanilla = shop.maxItems;
                        Base[id] = vanilla;
                        RogueLog.Info($"[shop] {Label(shop)}@{shop.transform.position.x:0} vanilla cap changed -> {vanilla}");
                    }
                    var want = stacks <= 0 ? vanilla : Mathf.FloorToInt(vanilla * (1f + 0.5f * stacks));
                    if (shop.maxItems == want && Applied.TryGetValue(id, out var already) && already == want)
                        continue;
                    var before = shop.maxItems;
                    shop.maxItems = want;
                    try { shop.LimitNumberOfItems(want); }
                    catch (Exception ex) { RogueLog.Debug("LimitNumberOfItems: " + ex.Message); }
                    Applied[id] = want;
                    if (before != want)
                        RogueLog.Info($"[shop] {Label(shop)}@{shop.transform.position.x:0} max {vanilla} -> {want} (stacks {stacks})");
                }
            }
            catch (Exception ex) { RogueLog.Debug("ShopLimits.Tick: " + ex.Message); }
        }

        public static void RestoreAll()
        {
            foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
            {
                if (shop == null || !Base.TryGetValue(shop.GetInstanceID(), out var vanilla))
                    continue;
                shop.maxItems = vanilla;
                try { shop.LimitNumberOfItems(vanilla); } catch { }
            }
            Applied.Clear();
        }

        private static void BeforeSave()
        {
            try { RestoreAll(); }
            catch (Exception ex) { RogueLog.Debug("ShopLimits.BeforeSave: " + ex.Message); }
        }

        private static void AfterSave() => Applied.Clear();

        private static void Catalog()
        {
            if (_catalogued)
                return;
            _catalogued = true;
            foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
            {
                if (shop == null)
                    continue;
                RogueLog.Info($"[shop] seen {Label(shop)} name={shop.name} @{shop.transform.position.x:0} max={shop.maxItems} affected={Affected(shop)}");
            }
        }

        private static string Label(PayableShop shop)
        {
            var sided = shop.TryCast<PayableSidedShop>();
            if (sided != null)
            {
                try { return sided.SidedShopType.ToString(); }
                catch { return sided.shopType.ToString(); }
            }
            return Guess(shop.name);
        }

        private static string Guess(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "?";
            if (name.IndexOf("Berserk", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Berzerk", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Berserker";
            if (name.IndexOf("Ninja", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Ninja";
            if (name.IndexOf("Shield", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Shield";
            if (name.IndexOf("Scythe", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Scythe";
            if (name.IndexOf("Hammer", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Hammer";
            if (name.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Bow";
            if (name.IndexOf("Pike", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Pike";
            return name;
        }

        private static bool Affected(PayableShop shop)
        {
            var name = shop.name ?? "";
            var berserk = name.IndexOf("Berserk", StringComparison.OrdinalIgnoreCase) >= 0
                          || name.IndexOf("Berzerk", StringComparison.OrdinalIgnoreCase) >= 0;
            var tower = name.IndexOf("Tower", StringComparison.OrdinalIgnoreCase) >= 0;
            if (name.IndexOf("Forge", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Workshop", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("ChangeRuler", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("ChangeItem", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (berserk && !tower)
                return true;
            var sided = shop.TryCast<PayableSidedShop>();
            if (sided != null)
            {
                PayableShop.ShopType type;
                try { type = sided.SidedShopType; }
                catch { type = PayableShop.ShopType.Total; }
                if (type is PayableShop.ShopType.PikeLeft or PayableShop.ShopType.PikeRight or PayableShop.ShopType.Pike_OLDHANDLE)
                    return false;
                if (type is PayableShop.ShopType.Bow or PayableShop.ShopType.Hammer or PayableShop.ShopType.Scythe
                    or PayableShop.ShopType.NinjaLeft or PayableShop.ShopType.NinjaRight
                    or PayableShop.ShopType.ShieldShopLeft or PayableShop.ShopType.ShieldShopRight)
                    return true;
                try
                {
                    if (sided.shopType is PayableShop.UnsidedShopType.Ninja or PayableShop.UnsidedShopType.ShieldShop)
                        return true;
                    if (sided.shopType == PayableShop.UnsidedShopType.Pike)
                        return false;
                }
                catch { }
            }
            if (name.IndexOf("Pike", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (tower)
                return false;
            return name.IndexOf("Bow", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.IndexOf("Hammer", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.IndexOf("Scythe", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.IndexOf("Ninja", StringComparison.OrdinalIgnoreCase) >= 0
                   || name.IndexOf("Shield", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
