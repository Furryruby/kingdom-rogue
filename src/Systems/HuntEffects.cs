using System;
using System.Linq;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Hunt school: extra deer at dawn and wildlife kill rewards.</summary>
    internal static class HuntEffects
    {
        private const int MaxDeer = 24;

        public static bool IsWildlife(GameObject go) => go.GetComponent<Deer>() != null || go.GetComponent<Boar>() != null;

        public static void OnDawn(RogueStats stats) => SpawnDeer(stats, false);

        /// <summary>Clones living deer next to themselves; vanilla has no public deer spawner to call.</summary>
        public static int SpawnDeer(RogueStats stats, bool debug)
        {
            var alive = GameAccess.FindAll<Deer>().Where(d => d != null && d._damageable != null && !d._damageable.isDead).ToList();
            if (alive.Count == 0)
            {
                if (debug)
                    RunManager.Push("调试：附近没有活着的鹿可以复制", Color.cyan);
                return 0;
            }

            var want = debug ? Math.Max(1, stats.DeerPerDawn) : stats.DeerPerDawn;
            if (stats.DeerDoubling)
                want = Math.Max(want, Math.Min(6, alive.Count));
            want = Math.Min(want, MaxDeer - alive.Count);
            if (want <= 0)
                return 0;

            var spawned = 0;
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
                    RogueLog.Warn("Clone deer failed: " + ex.Message);
                    break;
                }
            }
            if (spawned > 0)
            {
                RunManager.Push($"鹿群迁徙：{spawned} 头鹿来到了森林", RunManager.SchoolColor(School.Hunt));
                RogueLog.Info($"Spawned {spawned} deer (alive before: {alive.Count})");
            }
            return spawned;
        }

        public static void OnWildlifeKilled(Damageable victim, RunState run, RogueStats stats)
        {
            var pos = victim.transform.position;
            if (stats.BoarKillCoins > 0 && victim.GetComponent<Boar>() != null)
            {
                GameAccess.DropCoin(pos, stats.BoarKillCoins);
                RunManager.Push($"猎王：猎杀野猪，额外 {stats.BoarKillCoins} 枚金币", RunManager.SchoolColor(School.Hunt));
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
    }
}
