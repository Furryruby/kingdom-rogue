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

        private static bool _hold;

        /// <summary>波次方法里，或蓝图本身就是门户防守/接近波。防守波常常改完名单就返回，怪要等一会儿才生成。</summary>
        public static bool ShouldThicken(EnemyBlueprint bp) =>
            Stacks("N11") > 0 && (InWave || _hold || (bp != null && IsGuardWave(bp.waveType)));

        /// <summary>Curse stacks plus the crown tier of the same gate line, capped at the curse's own maximum.</summary>
        private static int Stacks(string id)
        {
            var n = NegativeEffects.Stacks(id);
            n += id switch
            {
                "N9" => DifficultyManager.TierNow(CrownKind.GuardCount),
                "N10" => DifficultyManager.TierNow(CrownKind.GuardCd),
                "N11" => DifficultyManager.TierNow(CrownKind.GuardHp),
                _ => 0,
            };
            var cap = id == "N10" ? 2 : 5;
            return Mathf.Clamp(n, 0, cap);
        }

        /// <summary>Crown line of the same gate, already multiplied by the day-6 half / day-11 full scale. 0 when that line is off.</summary>
        private static float CrownPart(CrownKind kind)
        {
            var tier = DifficultyManager.TierNow(kind);
            return tier <= 0 ? 0f : DifficultyManager.Value(kind, tier) * DifficultyManager.EffectScale;
        }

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
            var curse = NegativeEffects.Stacks("N9");
            var pct = 0.20f * curse + CrownPart(CrownKind.GuardCount);
            var cd = _portal != null ? _portal.defenseSpawnCooldown : -1f;
            var waveName = wave.type.ToString();
            if (pct <= 0f)
            {
                RogueLog.Info($"[negative] portal baseline wave={waveName} count={a} cooldown={cd:0.##}");
                return;
            }
            var c = Math.Max(a + 1, Mathf.CeilToInt(a * (1f + pct)));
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
            if (enemy == null || Stacks("N11") <= 0)
                return false;
            Spawned.Add(enemy.gameObject.GetInstanceID());
            if (Spawned.Count > 4096)
                Spawned.Clear();
            var chance = 0.20f * NegativeEffects.Stacks("N11") + CrownPart(CrownKind.GuardHp);
            if (chance <= 0f)
                return false;
            _hpTotal++;
            var hit = chance >= 1f || UnityEngine.Random.value < chance;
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

        private static float _cleanupUntil;
        private static readonly HashSet<int> _keepEnemies = new();

        /// <summary>调试：对最远的普通或海滩传送门打出防守波。先记基线，再给 1 层 N9 和 5 层 N11 打第二波，然后把这两层负面拿掉。新刷的怪在几秒内清掉。</summary>
        public static void DebugWave()
        {
            if (!RunManager.HasRun)
                return;
            Portal portal = null;
            var best = -1f;
            var king = GameAccess.MainPlayer();
            var kx = king != null ? king.transform.position.x : 0f;
            foreach (var p in GameAccess.FindAll<Portal>(true))
            {
                if (p == null)
                    continue;
                RogueLog.Info($"[negative] portal {p.type} @{p.transform.position.x:0}");
                if (!GuardPortal(p))
                    continue;
                var dist = Mathf.Abs(p.transform.position.x - kx);
                if (dist <= best)
                    continue;
                best = dist;
                portal = p;
            }
            if (portal == null)
            {
                RogueLog.Info("[negative] no regular or dock portal");
                return;
            }
            ArmCleanup(8f);
            RogueLog.Info($"[negative] defense on {portal.type} @{portal.transform.position.x:0} N9={NegativeEffects.Stacks("N9")} N11={NegativeEffects.Stacks("N11")}");
            TryWave(portal);
            NegativeEffects.DebugGrant("N9");
            for (var i = 0; i < 5; i++)
                NegativeEffects.DebugGrant("N11");
            RogueLog.Info($"[negative] defense again N9={NegativeEffects.Stacks("N9")} N11={NegativeEffects.Stacks("N11")}");
            TryWave(portal);
            SpawnGuardBody(portal);
            NegativeEffects.DebugRevokeDown("N9", 0);
            NegativeEffects.DebugRevokeDown("N11", 0);
            RunManager.SaveNow();
        }

        /// <summary>防守波只改名单，怪要等门户自己播才出现。这里用门户防守蓝图走同一条生成钩子，生成后立刻清掉。</summary>
        private static void SpawnGuardBody(Portal portal)
        {
            _hold = true;
            Enemy enemy = null;
            try
            {
                var bp = new EnemyBlueprint(EnemyType.TrollWeak, 0) { waveType = WaveType.PortalDefence };
                enemy = bp.Instantiate(portal.transform.position, portal.transform);
                var d = enemy != null ? enemy.Damageable ?? enemy.GetComponent<Damageable>() : null;
                RogueLog.Info($"[negative] N11 body hp={(d != null ? d.hitPoints : -1)} dead={(enemy == null)}");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[negative] guard body: " + ex.Message);
            }
            finally
            {
                _hold = false;
                if (enemy != null)
                    UnityEngine.Object.Destroy(enemy.gameObject);
            }
        }

        private static void TryWave(Portal portal)
        {
            try { portal.SpawnDefenseWave(); }
            catch (Exception ex) { RogueLog.Warn("[negative] defense wave: " + ex.Message); }
        }

        private static void ArmCleanup(float seconds)
        {
            _keepEnemies.Clear();
            foreach (var e in GameAccess.FindAll<Enemy>())
                if (e != null)
                    _keepEnemies.Add(e.GetInstanceID());
            _cleanupUntil = Time.time + seconds;
        }

        public static void TickCleanup()
        {
            if (Time.time > _cleanupUntil)
                return;
            foreach (var e in GameAccess.FindAll<Enemy>())
            {
                if (e == null || _keepEnemies.Contains(e.GetInstanceID()))
                    continue;
                UnityEngine.Object.Destroy(e.gameObject);
            }
        }

        /// <summary>One cooldown pass even if the timer has not elapsed. Used after a temporary crown change.</summary>
        public static void DebugScan()
        {
            _nextCooldownScan = 0f;
            TickCooldowns();
        }

        public static void TickCooldowns()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying || Time.time < _nextCooldownScan)
                return;
            var cut = 0.15f * NegativeEffects.Stacks("N10") + CrownPart(CrownKind.GuardCd);
            if (cut > 0f)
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
                var want = cut <= 0f ? b : b * (1f - Mathf.Clamp(cut, 0f, 0.9f));
                if (Mathf.Abs(p.defenseSpawnCooldown - want) < 0.01f)
                    continue;
                RogueLog.Info($"[negative] N10 cooldown {b:0.##}->{want:0.##}");
                p.defenseSpawnCooldown = want;
            }
        }
    }
}
