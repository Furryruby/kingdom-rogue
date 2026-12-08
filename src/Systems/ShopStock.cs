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
    /// G4 丰收集市. The raised cap is applied at runtime and put back to the vanilla value before the
    /// shop serializes, so a save made with the mod does not keep the bonus after the mod is off.
    /// A castle upgrade that writes a new max (neither our last write nor the remembered vanilla) becomes the new vanilla.
    /// </summary>
    internal static class ShopStock
    {
        private static readonly Dictionary<int, int> Vanilla = new();
        private static readonly Dictionary<int, int> Applied = new();
        private static readonly Dictionary<int, float> BaseSpacing = new();
        private static Dictionary<string, int> _prefabCaps;
        private static System.Reflection.MethodBase _createItem;
        private static readonly HashSet<int> FillStopped = new();
        private static readonly HashSet<int> _rowLogged = new();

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

        /// <summary>临时按 1 层丰收集市把货架拉高并排好，日志写完再放回。</summary>
        public static void DebugRaise()
        {
            if (!RunManager.HasRun)
                return;
            PayableShop spawned = null;
            if (!HasKind("Hammer"))
            {
                var player = GameAccess.MainPlayer();
                var x = (player != null ? player.transform.position.x : 0f) + 6f;
                var y = player != null ? player.transform.position.y : 0f;
                foreach (var prefab in Resources.FindObjectsOfTypeAll<PayableShop>())
                {
                    if (prefab == null || prefab.gameObject.scene.IsValid() || !KindOf(prefab, out var kind) || kind != "Hammer")
                        continue;
                    var go = UnityEngine.Object.Instantiate(prefab.gameObject, new Vector3(x, y, 0f), Quaternion.identity);
                    spawned = go.GetComponent<PayableShop>();
                    try { AccessTools.Method(typeof(PayableShop), "HandleOnConstructionComplete")?.Invoke(spawned, null); }
                    catch (Exception ex) { RogueLog.Debug("[shop] build: " + ex.Message); }
                    RogueLog.Info($"[shop] placed hammer {prefab.name} items={spawned.GetItemCount()} tool={(spawned.itemPrefab != null ? spawned.itemPrefab.name : "none")}");
                    break;
                }
            }
            var was = RunManager.Stats.ShopStockStacks;
            RunManager.Stats.ShopStockStacks = 1;
            FillStopped.Clear();
            Tick(1);
            if (spawned != null && spawned.GetItemCount() == 0)
                FillTo(spawned, Math.Max(spawned.maxItems, 6));
            RunManager.Stats.ShopStockStacks = was;
            FillStopped.Clear();
            Tick(was);
            if (spawned != null)
                UnityEngine.Object.Destroy(spawned.gameObject);
            RogueLog.Info($"[shop] raise test restored stacks={was}");
        }

        private static bool HasKind(string kind)
        {
            foreach (var shop in GameAccess.FindAll<PayableShop>(includeInactive: true))
                if (shop != null && KindOf(shop, out var found) && found == kind)
                    return true;
            return false;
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
            var prefab = PrefabCap(shop);
            if (cur <= 0 && prefab <= 0)
                return;
            if (!Vanilla.TryGetValue(id, out var vanilla))
            {
                vanilla = OriginalCap(prefab, cur);
                Vanilla[id] = vanilla;
                RogueLog.Info($"[shop] seen {kind}@{shop.transform.position.x:0} name={shop.name} max={cur} prefab={prefab} vanilla={vanilla}");
            }
            else if (cur > vanilla && cur != Applied.GetValueOrDefault(id, vanilla))
            {
                vanilla = cur;
                Vanilla[id] = cur;
                RogueLog.Info($"[shop] {kind}@{shop.transform.position.x:0} vanilla cap -> {cur}");
            }
            if (kind == "Shield" && MapUnits.Biome == MapUnits.Norselands)
            {
                if (vanilla != 10)
                    RogueLog.Info($"[shop] norse shield {shop.name}@{shop.transform.position.x:0} base {vanilla} -> 10 live={cur} stacks={stacks}");
                vanilla = 10;
                Vanilla[id] = 10;
            }
            var want = stacks <= 0 ? vanilla : Mathf.FloorToInt(vanilla * (1f + 0.5f * stacks));
            if (want < 1)
                want = 1;
            Applied[id] = want;
            if (!BaseSpacing.ContainsKey(id))
                BaseSpacing[id] = shop.itemSpacing;
            var origin = BaseSpacing[id];
            var space = want <= 1 || vanilla <= 1 ? origin : origin * ((vanilla - 1f) / (want - 1f));
            if (shop.itemSpacing != space)
                shop.itemSpacing = space;
            if (cur != want)
            {
                RogueLog.Info($"[shop] {kind}@{shop.transform.position.x:0} max {cur} -> {want} (stacks {stacks}) spacing {origin} -> {space}");
                shop.maxItems = want;
                shop._limitedNumItems = want;
                try { shop.LimitNumberOfItems(want); }
                catch (Exception ex) { RogueLog.Debug("[shop] LimitNumberOfItems: " + ex.Message); }
            }
            Grow(shop, want);
            if (shop.GetItemCount() > 0)
                PlaceRow(shop, space);
        }

        /// <summary>
        /// 每家店用自己的原上限，不把大于 4 的店收成 4。北欧盾牌原上限不是锤子店的 4。
        /// 存档里如果已经被收小，或曾经按丰收集市的倍率存进去，以预制体上的原上限为准。
        /// </summary>
        private static int OriginalCap(int prefab, int cur)
        {
            if (prefab <= 0)
                return Mathf.Max(1, cur);
            if (cur <= 0 || cur < prefab)
                return prefab;
            if (cur > prefab && InflatedFrom(prefab, cur))
                return prefab;
            return cur;
        }

        /// <summary>1 层是原数 ×1.5 向下取整，2 层是 ×2。只有正好落在这两档上，才当成我们改过的上限。</summary>
        private static bool InflatedFrom(int prefab, int cur)
        {
            for (var stacks = 1; stacks <= 2; stacks++)
            {
                if (Mathf.FloorToInt(prefab * (1f + 0.5f * stacks)) == cur)
                    return true;
            }
            return false;
        }

        private static int PrefabCap(PayableShop shop)
        {
            if (_prefabCaps == null)
            {
                var scanned = ScanPrefabCaps();
                if (scanned.Count > 0)
                    _prefabCaps = scanned;
                else
                    return 0;
            }
            return _prefabCaps.TryGetValue(PrefabKey(shop), out var cap) ? cap : 0;
        }

        private static Dictionary<string, int> ScanPrefabCaps()
        {
            var caps = new Dictionary<string, int>();
            foreach (var shop in Resources.FindObjectsOfTypeAll<PayableShop>())
            {
                if (shop == null || shop.gameObject.scene.IsValid() || shop.maxItems <= 0)
                    continue;
                if (!KindOf(shop, out _))
                    continue;
                var key = PrefabKey(shop);
                if (caps.ContainsKey(key))
                    continue;
                caps[key] = shop.maxItems;
                RogueLog.Info($"[shop] prefab {shop.name} max={shop.maxItems}");
            }
            return caps;
        }

        private static string PrefabKey(PayableShop shop)
        {
            var name = shop.name ?? "";
            var cut = name.IndexOf("(Clone)", StringComparison.Ordinal);
            if (cut >= 0)
                name = name.Substring(0, cut);
            return name.Trim();
        }

        /// <summary>货架原来占的那一段长度不变。上限提高后把同一段分给新的个数，避免多出来的工具落到架子外面。</summary>
        private static void PlaceRow(PayableShop shop, float space)
        {
            var place = shop.itemPlacement;
            var row = new List<Transform>();
            for (var c = 0; c < shop.transform.childCount; c++)
                CollectTools(shop.transform.GetChild(c), row, 1);
            row.Sort((a, b) => a.localPosition.x.CompareTo(b.localPosition.x));
            for (var i = 0; i < row.Count; i++)
            {
                var p = row[i].localPosition;
                row[i].localPosition = new Vector3(place.x + space * i, place.y, p.z);
            }
            if (row.Count > 0 && _rowLogged.Add(shop.GetInstanceID()))
            {
                var last = row.Count - 1;
                RogueLog.Info($"[shop] row {shop.name}@{shop.transform.position.x:0} n={row.Count} counted={shop.GetItemCount()} space={space:0.00} x0={row[0].localPosition.x:0.00} end={row[last].localPosition.x:0.00}");
            }
        }

        private static void CollectTools(Transform node, List<Transform> row, int depth)
        {
            if (node == null || depth > 3)
                return;
            if (node.GetComponent<Droppable>() != null)
                row.Add(node);
            for (var c = 0; c < node.childCount; c++)
                CollectTools(node.GetChild(c), row, depth + 1);
        }

        /// <summary>The vanilla item list is a fixed array sized to the original cap. Past that, new tools spawn but are not stored, so the shop keeps making more.</summary>
        private static void Grow(PayableShop shop, int want)
        {
            var list = shop._items;
            if (list != null && list.Length >= want)
                return;
            var bigger = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Droppable>(want);
            if (list != null)
                for (var i = 0; i < list.Length; i++)
                    bigger[i] = list[i];
            shop._items = bigger;
            RogueLog.Info($"[shop] array {(list == null ? 0 : list.Length)} -> {want} on {shop.name}");
        }

        private static void FillTo(PayableShop shop, int want)
        {
            var id = shop.GetInstanceID();
            if (FillStopped.Contains(id) || shop.GetItemCount() >= want)
                return;
            _createItem ??= AccessTools.Method(typeof(PayableShop), "CreateItem", new[] { typeof(bool) });
            if (_createItem == null)
            {
                FillStopped.Add(id);
                return;
            }
            Grow(shop, want);
            var guard = 0;
            while (shop.GetItemCount() < want && guard++ < 16)
            {
                var before = shop.GetItemCount();
                try { _createItem.Invoke(shop, new object[] { false }); }
                catch (Exception ex)
                {
                    RogueLog.Debug("[shop] create: " + ex.Message);
                    FillStopped.Add(id);
                    break;
                }
                if (shop.GetItemCount() <= before)
                {
                    RogueLog.Info($"[shop] create stopped {shop.name} at {before}/{want}");
                    break;
                }
            }
            while (shop.GetItemCount() < want && shop.itemPrefab != null && guard++ < 24)
            {
                var before = shop.GetItemCount();
                var go = UnityEngine.Object.Instantiate(shop.itemPrefab.gameObject, shop.transform);
                var tool = go.GetComponent<Droppable>();
                if (tool == null)
                {
                    UnityEngine.Object.Destroy(go);
                    break;
                }
                try { shop.AddItem(tool); }
                catch (Exception ex)
                {
                    RogueLog.Debug("[shop] add: " + ex.Message);
                    break;
                }
                if (shop.GetItemCount() <= before)
                {
                    UnityEngine.Object.Destroy(go);
                    break;
                }
            }
            if (shop.GetItemCount() > 0)
                RogueLog.Info($"[shop] filled {shop.name}@{shop.transform.position.x:0} items={shop.GetItemCount()} max={shop.maxItems}");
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
