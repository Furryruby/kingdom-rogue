using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Hunt school. Common cards act on rabbits (<see cref="Critter"/>: extra rabbits at dawn, extra coins, archers never miss with
    /// 猎兔陷阱); deer come from 鹿群 / 鹿王 and get coin bonuses from those and fusion/king cards.
    /// </summary>
    internal static class HuntEffects
    {
        public const int MaxDeer = 24;
        public const int MaxRabbits = 30;
        private const int DoublingCap = 10;

        public static bool IsRabbit(GameObject go) => go.GetComponent<Critter>() != null;

        public static bool IsWildlife(GameObject go) => go.GetComponent<Deer>() != null || go.GetComponent<Boar>() != null || IsRabbit(go);

        public const int MaxHerdDeer = 8;
        public const int TrainingKills = 3;

        public static void OnDawn(RogueStats stats)
        {
            if (HunterKills.Count > 0)
                RogueLog.Info($"[hunt] 猎手训练 reset at dawn ({HunterKills.Count} archers had kills)");
            HunterKills.Clear();
            try { SpawnRabbits(stats, false); }
            catch (Exception ex) { RogueLog.Error("SpawnRabbits: " + ex); }
            if (stats.DeerHerdPerDawn > 0)
                CloneDeer(stats.DeerHerdPerDawn, MaxHerdDeer, "鹿群", false, capClonesOnly: true);
            SpawnDeer(stats, false);
        }

        // ───────────── 猎手训练: wildlife kills of the day speed the archer up for the night ─────────────

        private static readonly Dictionary<IntPtr, int> HunterKills = new();

        public static void OnArcherHunt(GameObject attacker, RogueStats stats)
        {
            var archer = attacker != null ? attacker.GetComponent<Archer>() : null;
            if (archer == null || stats.HunterTrainingPct <= 0f)
                return;
            var ptr = archer.Pointer;
            var n = HunterKills.TryGetValue(ptr, out var k) ? k : 0;
            if (n >= TrainingKills)
                return;
            HunterKills[ptr] = ++n;
            RogueLog.Info($"[hunt] 猎手训练 {archer.name}: kill {n}/{TrainingKills} today -> tonight cooldown -{stats.HunterTrainingPct * n * 100f:0}%");
        }

        public static int TrainedKills(Archer archer) =>
            archer != null && HunterKills.TryGetValue(archer.Pointer, out var n) ? n : 0;

        // ───────────── Rabbits ─────────────

        private static bool IsWinter()
        {
            try { return GameAccess.Mgr?.world != null && GameAccess.Mgr.world.IsWinter; }
            catch { return false; }
        }

        private static List<Critter> AliveRabbits() =>
            GameAccess.FindAll<Critter>().Where(c => c != null && (c._damageable == null || !c._damageable.isDead)).ToList();

        /// <summary>Clones living rabbits; with none on the map, spawns from the critter prefab near a beggar camp. Skipped in winter.</summary>
        public static int SpawnRabbits(RogueStats stats, bool debug)
        {
            var perDawn = stats.RabbitsPerDawn;
            if (!debug && perDawn <= 0 && !stats.RabbitDoubling)
                return 0;
            if (IsWinter())
            {
                RogueLog.Info("Rabbits skipped (winter)");
                if (debug)
                    RunManager.Push("调试：冬天不生成兔子", Color.cyan);
                return 0;
            }

            var alive = AliveRabbits();
            var want = debug ? Math.Max(2, perDawn) : perDawn;
            if (stats.RabbitDoubling)
                want = Math.Max(want, Math.Min(DoublingCap, alive.Count));
            want = Math.Min(want, MaxRabbits - alive.Count);
            if (want <= 0)
                return 0;

            var spawned = 0;
            if (alive.Count > 0)
            {
                for (var i = 0; i < want; i++)
                {
                    var source = alive[UnityEngine.Random.Range(0, alive.Count)];
                    try
                    {
                        var t = source.transform;
                        var pos = t.position + new Vector3(UnityEngine.Random.Range(-3f, 3f), 0f, 0f);
                        UnityEngine.Object.Instantiate(source.gameObject, pos, t.rotation, t.parent);
                        spawned++;
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("Clone rabbit failed: " + ex.Message);
                        break;
                    }
                }
            }
            else
            {
                spawned = SpawnFromPrefab(want);
            }

            if (spawned > 0)
            {
                RunManager.Push($"兔群繁衍：{spawned} 只兔子出现在草地上", RunManager.SchoolColor(School.Hunt));
                RogueLog.Info($"Rabbits spawned +{spawned} (total {alive.Count + spawned}, x={string.Join(",", AliveRabbits().Take(6).Select(c => Mathf.RoundToInt(c.transform.position.x)))})");
            }
            else if (debug)
            {
                RunManager.Push("调试：没有活兔子，也找不到兔子预制体/流民营地", Color.cyan);
            }
            return spawned;
        }

        private static GameObject FindCritterPrefab()
        {
            try
            {
                foreach (var pc in GameAccess.FindAll<PopulationController>(true))
                    if (pc != null && pc.prefab != null && pc.prefab.GetComponent<Critter>() != null)
                        return pc.prefab;
            }
            catch (Exception ex) { RogueLog.Debug("PopulationController prefab: " + ex.Message); }
            try
            {
                foreach (var c in Resources.FindObjectsOfTypeAll<Critter>())
                    if (c != null && !c.gameObject.scene.IsValid())
                        return c.gameObject;
            }
            catch (Exception ex) { RogueLog.Debug("FindObjectsOfTypeAll<Critter>: " + ex.Message); }
            return null;
        }

        /// <summary>No rabbit alive: instantiate the critter prefab on the grass around the beggar camps.</summary>
        private static int SpawnFromPrefab(int want)
        {
            var prefab = FindCritterPrefab();
            if (prefab == null)
            {
                RogueLog.Warn("Rabbit spawn: no critter prefab found");
                return 0;
            }
            var camps = GameAccess.FindAll<BeggarCamp>().Where(c => c != null).ToList();
            if (camps.Count == 0)
            {
                RogueLog.Warn("Rabbit spawn: no beggar camp to spawn near");
                return 0;
            }
            var parent = GameAccess.GameLayer();
            var spawned = 0;
            for (var i = 0; i < want; i++)
            {
                try
                {
                    var camp = camps[UnityEngine.Random.Range(0, camps.Count)];
                    var cp = camp.transform.position;
                    var pos = new Vector3(cp.x + UnityEngine.Random.Range(-6f, 6f), cp.y, cp.z);
                    UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity, parent);
                    spawned++;
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("Spawn rabbit from prefab failed: " + ex.Message);
                    break;
                }
            }
            if (spawned > 0)
                RogueLog.Info($"Rabbits spawned from prefab {prefab.name} near beggar camps: {spawned}");
            return spawned;
        }

        // ───────────── Deer (count bonuses: 鹿群 / 鹿王 cards) ─────────────

        /// <summary>Clones living deer next to themselves; vanilla has no public deer spawner to call.</summary>
        public static int SpawnDeer(RogueStats stats, bool debug) =>
            CloneDeer(debug ? Math.Max(1, stats.DeerPerDawn) : stats.DeerPerDawn, MaxDeer, "鹿王", debug);

        private const string CloneTag = " [rogue]";

        private static int CloneDeer(int want, int cap, string label, bool debug, bool capClonesOnly = false)
        {
            if (want <= 0)
                return 0;
            var alive = GameAccess.FindAll<Deer>().Where(d => d != null && d._damageable != null && !d._damageable.isDead).ToList();
            if (alive.Count == 0)
            {
                if (debug)
                    RunManager.Push("调试：附近没有活着的鹿可以复制", Color.cyan);
                else
                    RogueLog.Info($"{label}: no living deer to clone");
                return 0;
            }

            // Vanilla maps already hold ~9 deer, so a small cap must only count the deer we added.
            var counted = capClonesOnly ? alive.Count(d => d.gameObject.name.EndsWith(CloneTag)) : alive.Count;
            want = Math.Min(want, cap - counted);
            if (want <= 0)
            {
                if (!debug)
                    RogueLog.Info($"{label}: deer cap reached ({counted}/{cap})");
                return 0;
            }

            var spawned = 0;
            for (var i = 0; i < want; i++)
            {
                var source = alive[UnityEngine.Random.Range(0, alive.Count)];
                try
                {
                    var t = source.transform;
                    var pos = t.position + new Vector3(UnityEngine.Random.Range(-3f, 3f), 0f, 0f);
                    var clone = UnityEngine.Object.Instantiate(source.gameObject, pos, t.rotation, t.parent);
                    if (!clone.name.EndsWith(CloneTag))
                        clone.name += CloneTag;
                    spawned++;
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("Clone deer failed: " + ex.Message);
                    break;
                }
            }
            if (spawned > 0)
            {
                RunManager.Push($"{label}：{spawned} 头鹿来到了森林", RunManager.SchoolColor(School.Hunt));
                RogueLog.Info($"Spawned {spawned} deer by {label} (alive before: {alive.Count}, counted {counted}/{cap})");
            }
            return spawned;
        }

        // ───────────── Kill rewards ─────────────

        public static void OnWildlifeKilled(Damageable victim, RunState run, RogueStats stats)
        {
            // Vanilla drops exactly one coin per rabbit; the bonus is dropped on top ((1 + bonus) x mult in total).
            if (IsRabbit(victim.gameObject))
            {
                // J1: every 1.0 of chance is a guaranteed extra coin, the remainder is rolled per rabbit (132% = 1 sure + 32% for another).
                var chance = Mathf.Max(0f, stats.RabbitExtraCoinChance);
                var sure = Mathf.FloorToInt(chance + 1e-4f);
                var frac = chance - sure;
                var bonus = sure + (frac > 1e-4f && UnityEngine.Random.value < frac ? 1 : 0);
                var total = Mathf.RoundToInt((1 + bonus) * stats.RabbitCoinMult);
                var extra = total - 1;
                if (extra > 0)
                {
                    GameAccess.DropCoin(victim.transform.position, extra);
                    RogueLog.Info($"Rabbit killed: +{extra} coins (total {total}, chance {chance:P0}, rolled bonus {bonus})");
                }
                else
                {
                    RogueLog.Info($"Rabbit killed: no extra coin (chance {chance:P0}, rolled bonus {bonus})");
                }
            }

            if (stats.GemShardChance > 0f && UnityEngine.Random.value < stats.GemShardChance)
            {
                run.GemShards++;
                RogueLog.Info($"Gem shard from {victim.name}: {run.GemShards}/{stats.GemShardsPerGem}");
                if (run.GemShards >= stats.GemShardsPerGem)
                {
                    run.GemShards -= stats.GemShardsPerGem;
                    GameAccess.GiveCoins(GameAccess.MainPlayer(), 1, CurrencyType.Gems);
                    RunManager.Push("宝石碎片凑齐，+1 宝石", new Color(0.6f, 1f, 0.9f));
                }
                else
                {
                    RunManager.Push($"宝石碎片 {run.GemShards}/{stats.GemShardsPerGem}", RunManager.SchoolColor(School.Hunt));
                }
                RunManager.MarkDirty();
            }
        }

        // ───────────── 猎兔陷阱: archers never miss rabbits ─────────────

        private sealed class PendingHit
        {
            public Damageable Target;
            public GameObject Source;
            public float At;
            public string Kind;
            public bool Force;
        }

        private static readonly List<PendingHit> Pending = new();
        private const float HitDelay = 0.25f;

        public static void Patch(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(Archer), nameof(Archer.FireArrow), new[] { typeof(int), typeof(bool) });
            if (m == null)
            {
                RogueLog.Warn("Archer.FireArrow not found — 猎兔陷阱 disabled");
                return;
            }
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(HuntEffects), nameof(FireArrow_Postfix)));
        }

        private static void FireArrow_Postfix(Archer __instance)
        {
            try
            {
                if (!RunManager.HasRun || __instance == null)
                    return;
                var target = __instance._shootingTarget;
                if (RunManager.Stats.RabbitSnare && target != null && IsRabbit(target))
                {
                    var d = target.GetComponent<Damageable>();
                    if (d != null && !d.isDead)
                        Pending.Add(new PendingHit { Target = d, Source = __instance.gameObject, At = Time.time + HitDelay, Kind = "Rabbit", Force = true });
                }
                if (target != null && !(RunManager.Stats.RabbitSnare && IsRabbit(target)))
                    Pending.Add(new PendingHit { Target = target.GetComponent<Damageable>(), Source = __instance.gameObject, At = Time.time + 0.85f, Kind = AimKind(target), Force = RunManager.Stats.PerfectAim });
            }
            catch (Exception ex)
            {
                RogueLog.Debug("FireArrow_Postfix: " + ex.Message);
            }
        }

        private static string AimKind(GameObject target)
        {
            if (target == null)
                return "None";
            if (IsRabbit(target))
                return "Rabbit";
            if (target.GetComponent<Deer>() != null)
                return "Deer";
            if (target.GetComponent<Portal>() != null || target.GetComponent<BombablePortal>() != null)
                return "Portal";
            var enemy = target.GetComponent<Enemy>();
            return enemy != null ? enemy.Type.ToString() : target.name;
        }

        public static void Tick()
        {
            if (Pending.Count == 0)
                return;
            var now = Time.time;
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var p = Pending[i];
                if (p.At > now)
                    continue;
                Pending.RemoveAt(i);
                try
                {
                    var id = p.Target != null ? p.Target.GetInstanceID() : 0;
                    var hit = p.Target == null || p.Target.isDead || DamageHooks.AimConsume(id);
                    if (!hit && p.Force && p.Target != null && !p.Target.isDead)
                    {
                        p.Target.ReceiveDamage(1, p.Source, DamageSource.Arrow);
                        hit = true;
                    }
                    if (!string.IsNullOrEmpty(p.Kind))
                        RogueLog.Info($"[aim] arrow target={p.Kind} hit={(hit ? 1 : 0)}");
                }
                catch (Exception ex)
                {
                    RogueLog.Debug("Snare hit failed: " + ex.Message);
                }
            }
        }
    }
}
