using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// G6 N9–N11. Only the regular and beach (dock) portals' defence and proximity waves.
    /// Cliff portals, cave spawners, retaliation and the night attack waves are not touched.
    /// </summary>
    internal static class PortalGuard
    {
        private static int _depth;
        private static Portal _portal;
        private static readonly Dictionary<int, float> VanillaCooldown = new();
        private static readonly HashSet<int> Spawned = new();
        private static int _hpHits, _hpTotal;

        public static bool InWave => _depth > 0 && _portal != null;

        public static void Patch(Harmony harmony)
        {
            PatchOne(harmony, nameof(Portal.SpawnDefenseWave));
            PatchOne(harmony, nameof(Portal.SpawnProximityWave));
        }

        private static void PatchOne(Harmony harmony, string name)
        {
            var m = AccessTools.Method(typeof(Portal), name);
            if (m == null)
            {
                RogueLog.Warn("[negative] Portal." + name + " not found");
                return;
            }
            harmony.Patch(m,
                prefix: new HarmonyMethod(typeof(PortalGuard), nameof(Enter)),
                postfix: new HarmonyMethod(typeof(PortalGuard), nameof(Leave)));
        }

        public static bool IsRemembered(int instanceId) => Spawned.Contains(instanceId);

        private static bool GuardPortal(Portal p) =>
            p != null && p.type is Portal.Type.Regular or Portal.Type.Dock;

        private static void Enter(Portal __instance)
        {
            if (!GuardPortal(__instance))
                return;
            if (_depth == 0)
                _portal = __instance;
            _depth++;
        }

        private static void Leave()
        {
            if (_depth <= 0)
                return;
            _depth--;
            if (_depth == 0)
                _portal = null;
        }

        public static bool IsGuardWave(WaveType t) => t is WaveType.PortalDefence or WaveType.PortalProximity;

        /// <summary>Called from GetEnemies while a guard portal is spawning. Scales the blueprint list for N9 and logs the baseline.</summary>
        public static void Scale(Il2CppSystem.Collections.Generic.List<EnemyBlueprint> list, Wave wave)
        {
            if (list == null || wave == null || !IsGuardWave(wave.type))
                return;
            var a = list.Count;
            var n = NegativeEffects.Stacks("N9");
            var cd = _portal != null ? _portal.defenseSpawnCooldown : -1f;
            var waveName = wave.type.ToString();
            if (n <= 0)
            {
                RogueLog.Info($"[negative] portal baseline wave={waveName} count={a} cooldown={cd:0.##}");
                return;
            }
            var c = Math.Max(a + 1, Mathf.CeilToInt(a * (1f + 0.25f * n)));
            if (a > 0)
            {
                var sample = list[0];
                while (list.Count < c)
                    list.Add(new EnemyBlueprint(sample.type, sample.waveID) { waveType = sample.waveType, trollRetreatAtDawn = sample.trollRetreatAtDawn });
            }
            RogueLog.Info($"[negative] N9 wave={waveName} count {a}->{list.Count}");
        }

        /// <summary>N11: 20% per stack, +1 hp, any enemy this guard wave spawns. Returns whether this one was buffed.</summary>
        public static bool TryBonusHp(Enemy enemy)
        {
            if (!InWave || enemy == null)
                return false;
            Spawned.Add(enemy.gameObject.GetInstanceID());
            if (Spawned.Count > 4096)
                Spawned.Clear();
            var n = NegativeEffects.Stacks("N11");
            if (n <= 0)
                return false;
            _hpTotal++;
            var hit = n > 0 && (0.2f * n >= 1f || UnityEngine.Random.value < 0.2f * n);
            if (!hit)
            {
                if (_hpTotal <= 8 || _hpTotal % 10 == 0)
                    RogueLog.Info($"[negative] N11 hp+1 {_hpHits}/{_hpTotal}");
                return false;
            }
            var d = enemy.Damageable ?? enemy.GetComponent<Damageable>();
            if (d != null && d.useHitPoints && !d.isDead)
                d.hitPoints = d.hitPoints + 1;
            _hpHits++;
            RogueLog.Info($"[negative] N11 hp+1 {_hpHits}/{_hpTotal}");
            return true;
        }

        private static float _nextCooldownScan;
        private static float _scanGap = 10f;
        private static int _idleScans;

        public static void TickCooldowns()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying || Time.time < _nextCooldownScan)
                return;
            var n = Mathf.Min(NegativeEffects.Stacks("N10"), 2);
            if (n > 0)
            {
                _idleScans = 0;
                _scanGap = 1f;
            }
            else if (_scanGap <= 1f)
            {
                _idleScans++;
                if (_idleScans >= 10)
                {
                    _idleScans = 0;
                    _scanGap = 10f;
                }
            }
            _nextCooldownScan = Time.time + _scanGap;
            foreach (var p in GameAccess.FindAll<Portal>())
            {
                if (!GuardPortal(p) || p.defenseSpawnCooldown <= 0f)
                    continue;
                var id = p.GetInstanceID();
                if (!VanillaCooldown.TryGetValue(id, out var b))
                {
                    b = p.defenseSpawnCooldown;
                    VanillaCooldown[id] = b;
                    RogueLog.Info($"[negative] portal baseline wave=cooldown count=0 cooldown={b:0.##} portal={p.type}@{p.transform.position.x:0}");
                }
                var want = n <= 0 ? b : b * (1f - 0.15f * n);
                if (Mathf.Abs(p.defenseSpawnCooldown - want) < 0.01f)
                    continue;
                RogueLog.Info($"[negative] N10 cooldown {b:0.##}->{want:0.##}");
                p.defenseSpawnCooldown = want;
            }
        }
    }
}
