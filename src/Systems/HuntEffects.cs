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

        /// <summary>每级每天最多 6 只，优先放在离城堡最近的草地上。森林之王把这个上限 ×2。全图仍不超过 30。冬天不生成。</summary>
        public static int SpawnRabbits(RogueStats stats, bool debug)
        {
            var stacks = stats.RabbitsPerDawn / 2;
            var cap = 6 * Math.Max(0, stacks);
            if (stats.RabbitDoubling)
                cap *= 2;
            if (!debug && cap <= 0)
                return 0;
            if (IsWinter())
            {
                RogueLog.Info("Rabbits skipped (winter)");
                if (debug)
                    RunManager.Push("调试：冬天不生成兔子", Color.cyan);
                return 0;
            }

            var alive = AliveRabbits();
            var room = MaxRabbits - alive.Count;
            if (!debug && room <= 0)
                return 0;

            var budget = debug ? Math.Max(2, cap) : cap;
            budget = Math.Min(budget, Math.Max(0, room));
            var patches = GrassPatches();
            var spawned = 0;
            if (patches.Count == 0)
            {
                spawned = alive.Count > 0 ? CloneRabbits(alive, budget) : SpawnFromPrefab(budget);
            }
            else
            {
                var castle = GameAccess.Kingdom != null ? GameAccess.Kingdom.castle : null;
                var cx = castle != null ? castle.transform.position.x : 0f;
                var nearest = patches.OrderBy(p => Mathf.Abs(p.transform.position.x - cx)).First();
                var x = nearest.transform.position.x;
                spawned = alive.Count > 0
                    ? CloneRabbits(alive, budget, x)
                    : SpawnFromPrefab(budget, x);
            }

            if (spawned > 0)
            {
                RunManager.Push($"兔群繁衍：{spawned} 只兔子出现在草地上", RunManager.SchoolColor(School.Hunt));
                RogueLog.Info($"Rabbits spawned +{spawned} on {patches.Count} grass patches (total {alive.Count + spawned})");
            }
            else if (debug)
            {
                RunManager.Push("调试：没有活兔子，也找不到兔子预制体/流民营地", Color.cyan);
            }
            return spawned;
        }

        /// <summary>Leftmost blade of each linked grass run. One meadow, not one sprite.</summary>
        private static List<Grass> GrassPatches()
        {
            var all = GameAccess.FindAll<Grass>().Where(g => g != null).ToList();
            var ids = new HashSet<int>(all.Select(g => g.GetInstanceID()));
            var roots = new List<Grass>();
            foreach (var g in all)
            {
                var left = g._leftPatch;
                if (left != null && ids.Contains(left.GetInstanceID()))
                    continue;
                roots.Add(g);
            }
            return roots;
        }

        private static int CloneRabbits(List<Critter> alive, int want, float nearX = float.NaN)
        {
            var spawned = 0;
            for (var i = 0; i < want && alive.Count > 0; i++)
            {
                var source = alive[UnityEngine.Random.Range(0, alive.Count)];
                try
                {
                    var t = source.transform;
                    var x = float.IsNaN(nearX) ? t.position.x : nearX;
                    var pos = new Vector3(x + UnityEngine.Random.Range(-2f, 2f), t.position.y, t.position.z);
                    UnityEngine.Object.Instantiate(source.gameObject, pos, t.rotation, t.parent);
                    spawned++;
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("Clone rabbit failed: " + ex.Message);
                    break;
                }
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
        private static int SpawnFromPrefab(int want, float nearX = float.NaN)
        {
            var prefab = FindCritterPrefab();
            if (prefab == null)
            {
                RogueLog.Warn("Rabbit spawn: no critter prefab found");
                return 0;
            }
            var parent = GameAccess.GameLayer();
            var anchor = nearX;
            if (float.IsNaN(anchor))
            {
                var camps = GameAccess.FindAll<BeggarCamp>().Where(c => c != null).ToList();
                if (camps.Count == 0)
                {
                    RogueLog.Warn("Rabbit spawn: no beggar camp to spawn near");
                    return 0;
                }
                anchor = camps[UnityEngine.Random.Range(0, camps.Count)].transform.position.x;
            }
            var spawned = 0;
            for (var i = 0; i < want; i++)
            {
                try
                {
                    var pos = new Vector3(anchor + UnityEngine.Random.Range(-2f, 2f), 0f, 0f);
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

        private static int _huntGoldDay = int.MinValue;
        private static int _huntGoldUsed;

        /// <summary>皮毛商人（以及同样加这个概率的融合）每天额外金币上限：每 33% 一层 8 枚。森林之王把上限 ×2。先扣上限，再乘金币倍率。</summary>
        private static int TakeHuntGold(RogueStats stats, int want)
        {
            if (want <= 0 || stats == null)
                return 0;
            var day = RunManager.Run != null ? RunManager.Run.DawnCount : 0;
            if (day != _huntGoldDay)
            {
                _huntGoldDay = day;
                _huntGoldUsed = 0;
            }
            var stacks = stats.RabbitExtraCoinChance > 0.01f
                ? Math.Max(1, Mathf.RoundToInt(stats.RabbitExtraCoinChance / 0.33f))
                : 0;
            var cap = 8 * stacks;
            if (stats.RabbitDoubling)
                cap *= 2;
            var room = Math.Max(0, cap - _huntGoldUsed);
            var give = Math.Min(want, room);
            _huntGoldUsed += give;
            return give;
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
                bonus = TakeHuntGold(stats, bonus);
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
                var s = RunManager.Stats;
                if (!s.RabbitSnare && !s.PerfectAim)
                    return;
                var target = __instance._shootingTarget;
                var kind = AimKind(target);
                var force = (s.RabbitSnare && kind == "Rabbit") || (s.PerfectAim && kind is "Rabbit" or "Deer" or "Portal" or "PortalGuard");
                RogueLog.Info($"[aim] arrow target={kind} hit={(force ? 1 : 0)}");
                if (!force || target == null)
                    return;
                var d = target.GetComponent<Damageable>();
                if (d == null || d.isDead)
                    return;
                Pending.Add(new PendingHit { Target = d, Source = __instance.gameObject, At = Time.time + HitDelay });
            }
            catch (Exception ex)
            {
                RogueLog.Debug("FireArrow_Postfix: " + ex.Message);
            }
        }

        private static string AimKind(GameObject go)
        {
            if (go == null)
                return "none";
            if (IsRabbit(go))
                return "Rabbit";
            if (go.GetComponent<Deer>() != null)
                return "Deer";
            if (go.GetComponent<Portal>() != null || go.GetComponentInParent<Portal>() != null)
                return "Portal";
            var id = go.GetInstanceID();
            if (PortalGuard.IsRemembered(id))
                return "PortalGuard";
            var n = go.name ?? "";
            if (n.IndexOf("Portal", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Portal";
            return n;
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
                    if (p.Target != null && !p.Target.isDead)
                    {
                        RogueLog.Debug("Snare: forced arrow hit on rabbit");
                        p.Target.ReceiveDamage(1, p.Source, DamageSource.Arrow);
                    }
                }
                catch (Exception ex)
                {
                    RogueLog.Debug("Snare hit failed: " + ex.Message);
                }
            }
        }
    }
}
