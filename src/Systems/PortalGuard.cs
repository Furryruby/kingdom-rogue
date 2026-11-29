using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// N9–N11: regular portals and beach (dock) portals only. Cliff portals, caves, retaliation and night waves are left alone.
    /// Counts and cooldowns are runtime values; cooldowns are put back before a save.
    /// </summary>
    internal static class PortalGuard
    {
        private static readonly Dictionary<int, float> CooldownBase = new();
        private static Portal _portal;
        private static bool _guard;
        private static string _wave = "";
        private static int _spawned, _boosted;

        public static void Patch(Harmony harmony)
        {
            void Hook(string name, string prefix, string postfix)
            {
                var m = AccessTools.Method(typeof(Portal), name);
                if (m == null)
                {
                    RogueLog.Warn("[negative] Portal." + name + " not found");
                    return;
                }
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(PortalGuard), prefix), postfix: new HarmonyMethod(typeof(PortalGuard), postfix));
            }
            Hook(nameof(Portal.SpawnDefenseWave), nameof(Defense_Prefix), nameof(Spawn_Postfix));
            Hook(nameof(Portal.SpawnProximityWave), nameof(Proximity_Prefix), nameof(Spawn_Postfix));
            var save = AccessTools.Method(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) });
            if (save != null)
                harmony.Patch(save, prefix: new HarmonyMethod(typeof(PortalGuard), nameof(BeforeSave)),
                    postfix: new HarmonyMethod(typeof(PortalGuard), nameof(AfterSave)));
        }

        public static bool InGuardWave => _guard;

        private static int N(string id) => NegativeEffects.Stacks(id);

        private static bool IsGuardPortal(Portal p)
        {
            if (p == null)
                return false;
            try
            {
                if (DraftTriggers.IsCliffStructure(p.gameObject) || p.type == Portal.Type.Cliff)
                    return false;
                return p.type == Portal.Type.Regular || p.type == Portal.Type.Dock;
            }
            catch { return false; }
        }

        private static void Begin(Portal portal, string wave)
        {
            _portal = portal;
            _wave = wave;
            _guard = IsGuardPortal(portal);
            _spawned = 0;
            _boosted = 0;
            if (!_guard || portal == null)
                return;
            var id = portal.GetInstanceID();
            if (!CooldownBase.ContainsKey(id))
                CooldownBase[id] = portal.defenseSpawnCooldown;
            var b = CooldownBase[id];
            var n10 = N("N10");
            var want = n10 <= 0 ? b : b * Mathf.Max(0.05f, 1f - 0.15f * n10);
            if (Mathf.Abs(portal.defenseSpawnCooldown - want) > 0.01f)
                portal.defenseSpawnCooldown = want;
            var n9 = N("N9");
            var n11 = N("N11");
            if (n9 == 0 && n10 == 0 && n11 == 0)
                RogueLog.Info($"[negative] portal baseline wave={wave} count=? cooldown={b:0.###} portal={portal.type}@{portal.transform.position.x:0}");
            if (n10 > 0)
                RogueLog.Info($"[negative] N10 cooldown {b:0.###}->{want:0.###} wave={wave}");
        }

        private static void Defense_Prefix(Portal __instance) => Begin(__instance, "PortalDefence");
        private static void Proximity_Prefix(Portal __instance) => Begin(__instance, "PortalProximity");

        private static void Spawn_Postfix()
        {
            if (_guard && N("N11") > 0)
                RogueLog.Info($"[negative] N11 hp+1 {_boosted}/{_spawned} wave={_wave}");
            _guard = false;
            _portal = null;
        }

        /// <summary>Called from the enemy-list postfix while a guard wave is being built.</summary>
        public static void AdjustList(Il2CppSystem.Collections.Generic.List<EnemyBlueprint> list)
        {
            if (!_guard || list == null || list.Count == 0)
                return;
            var n9 = N("N9");
            var before = list.Count;
            if (n9 <= 0)
            {
                RogueLog.Info($"[negative] portal baseline wave={_wave} count={before} cooldown={(_portal != null ? _portal.defenseSpawnCooldown : -1):0.###}");
                return;
            }
            var want = Mathf.Max(before + 1, Mathf.CeilToInt(before * (1f + 0.25f * n9)));
            var sample = list[0];
            while (list.Count > want)
                list.RemoveAt(list.Count - 1);
            while (list.Count < want && sample != null)
                list.Add(new EnemyBlueprint(sample.type, sample.waveID) { waveType = sample.waveType, trollRetreatAtDawn = sample.trollRetreatAtDawn });
            RogueLog.Info($"[negative] N9 wave={_wave} count {before}->{list.Count}");
        }

        public static void OnSpawned(Enemy enemy)
        {
            if (!_guard || enemy == null)
                return;
            _spawned++;
            var n11 = N("N11");
            if (n11 <= 0)
                return;
            var chance = 0.2f * n11;
            if (UnityEngine.Random.value >= chance)
                return;
            var d = enemy.Damageable ?? enemy.GetComponent<Damageable>();
            if (d == null || !d.useHitPoints || d.isDead)
                return;
            d.hitPoints += 1;
            d.initialHitPoints += 1;
            _boosted++;
        }

        private static void BeforeSave()
        {
            try
            {
                foreach (var p in GameAccess.FindAll<Portal>(includeInactive: true))
                {
                    if (p != null && CooldownBase.TryGetValue(p.GetInstanceID(), out var b))
                        p.defenseSpawnCooldown = b;
                }
            }
            catch (Exception ex) { RogueLog.Debug("PortalGuard.BeforeSave: " + ex.Message); }
        }

        private static void AfterSave() { }
    }
}
