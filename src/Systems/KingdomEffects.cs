using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Dawn income/costs, night-only wall effects and temporary invulnerability zones.</summary>
    internal static class KingdomEffects
    {
        private const float WallRegenInterval = 10f;

        private sealed class Zone
        {
            public float X;
            public float Radius;
            public float Until;
        }

        private static readonly List<Zone> Zones = new();
        private static readonly HashSet<IntPtr> UndyingUsed = new();
        private static readonly HashSet<IntPtr> KnightUndyingUsed = new();
        // 0–2 城墙、3–5 骑士：血量还没到 0 / 今天已经用过 / 不是致死一击。每种最多 4 行，同一单位同一种只写一次。黎明清掉。
        private const int UndyingMissCap = 4;
        private static readonly int[] UndyingMissCount = new int[6];
        private static readonly HashSet<(int reason, long id)> UndyingMissOnce = new();
        private static readonly List<float> WallXs = new();
        private static Wall[] _walls = Array.Empty<Wall>();
        public static int WallCount => WallXs.Count;
        private static float _nextRegen;
        private static float _nextEternalRegen;
        private static int _eternalLogs;
        private static bool _loneKingUsed;

        public static int StrongWalls { get; private set; }

        public static void Tick()
        {
            if (!GameAccess.IsPlaying)
                return;
            var now = Time.time;
            Zones.RemoveAll(z => z.Until < now);

            var regen = RunManager.HasRun ? RunManager.Stats.WallRegenPerTick : 0;
            if (regen > 0 && RunManager.IsNight && now >= _nextRegen)
            {
                _nextRegen = now + WallRegenInterval;
                try { RegenWalls(regen); }
                catch (Exception ex) { RogueLog.Debug("RegenWalls: " + ex.Message); }
            }
            var pct = RunManager.HasRun && RunManager.Stats != null ? RunManager.Stats.WallRegenPctPerSecond : 0f;
            if (pct > 0f && RunManager.IsNight && now >= _nextEternalRegen)
            {
                _nextEternalRegen = now + 1f;
                try { RegenWallsPct(pct); }
                catch (Exception ex) { RogueLog.Debug("RegenWallsPct: " + ex.Message); }
            }
        }

        /// <summary>Called from the stat refresh, which already found the walls. Keeps dawn tax and night regen off a timer.</summary>
        public static void Remember(Wall[] walls)
        {
            _walls = walls ?? Array.Empty<Wall>();
            WallXs.Clear();
            var strong = 0;
            foreach (var w in _walls)
            {
                var d = w != null ? w._damageable : null;
                if (w == null || d == null || d.isDead)
                    continue;
                WallXs.Add(w.transform.position.x);
                if (w.level >= 3)
                    strong++;
            }
            StrongWalls = strong;
        }

        public static void DumpWalls()
        {
            var parts = new List<string>();
            foreach (var w in GameAccess.FindWalls())
            {
                if (w == null)
                    continue;
                var d = w._damageable;
                parts.Add($"{w.name}@{w.transform.position.x:F0} lv={w.level} intact={w.isIntact} hp={(d != null ? d.hitPoints : -1)}");
            }
            var scaffolds = new List<string>();
            foreach (var s in GameAccess.FindAll<Scaffolding>())
                if (s != null)
                    scaffolds.Add($"{(s.Building != null ? s.Building.name : "?")}@{s.transform.position.x:F0}");
            RogueLog.Info($"[walls] n={parts.Count} " + string.Join("; ", parts) + $" | scaffolds={string.Join(",", scaffolds)}");
            var pay = GameAccess.Mgr?.payables?.AllPayables;
            var payN = pay == null ? -1 : pay.Length;
            var named = 0;
            var withWall = 0;
            string sample = "";
            if (pay != null)
            {
                for (var i = 0; i < pay.Length; i++)
                {
                    var p = pay[i];
                    if (p == null || p.name == null || p.name.IndexOf("Wall", StringComparison.Ordinal) < 0)
                        continue;
                    named++;
                    var wall = p.GetComponent<Wall>() ?? p.GetComponentInChildren<Wall>(true);
                    if (wall != null)
                        withWall++;
                    if (sample.Length == 0 || p.name.IndexOf("Wall3", StringComparison.Ordinal) >= 0)
                    {
                        var comps = p.GetComponents<Component>();
                        var names = new List<string>();
                        if (comps != null)
                            foreach (var c in comps)
                                if (c != null)
                                    names.Add(c.GetIl2CppType().Name);
                        var child = p.GetComponentInChildren<Wall>(true);
                        sample = $"{p.name}@{p.transform.position.x:0} wallComp={(wall != null)} child={(child != null)} comps={string.Join("/", names)}";
                    }
                }
            }
            var damageables = GameAccess.FindAll<Damageable>();
            var workable = GameAccess.FindAll<WorkableBuilding>();
            RogueLog.Info($"[walls] payables={payN} namedWall={named} withWallComp={withWall} damageables={(damageables == null ? -1 : damageables.Length)} workable={(workable == null ? -1 : workable.Length)} sample={sample}");
        }

        private static void RegenWalls(int amount)
        {
            var healed = 0;
            foreach (var w in _walls)
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead)
                    continue;
                var max = w.GetTotalMaxHitPoints();
                if (d.hitPoints >= max)
                    continue;
                d.hitPoints = Math.Min(max, d.hitPoints + amount);
                healed++;
            }
            if (healed > 0)
                RogueLog.Info($"Wall regen +{amount} on {healed} walls");
        }

        private static void RegenWallsPct(float pct)
        {
            var healed = 0;
            var sample = "";
            foreach (var w in _walls)
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead)
                    continue;
                var max = w.GetTotalMaxHitPoints();
                if (d.hitPoints >= max)
                    continue;
                var add = Mathf.Max(1, Mathf.RoundToInt(max * pct));
                var before = d.hitPoints;
                d.hitPoints = Math.Min(max, before + add);
                healed++;
                if (sample.Length == 0)
                    sample = $"{w.name} max={max} hp {before}->{d.hitPoints} heal={d.hitPoints - before}";
            }
            if (healed > 0 && _eternalLogs++ < 30)
                RogueLog.Info($"[wall] eternal regen night pct={pct:0.##} walls={healed} {sample}");
        }

        private static void GiveFurShards(RunState run, Vector3 position, string why)
        {
            var shards = 0;
            var coins = 0;
            for (var i = 0; i < 3; i++)
            {
                if (CardGems.TryDropShard(position, "皮货贸易"))
                {
                    run.GemShards++;
                    shards++;
                }
                else
                    coins += CardGems.CoinsPerShard;
            }
            CardGems.ConvertShards(run, RunManager.Stats != null ? RunManager.Stats.GemShardsPerGem : 5, "皮货贸易");
            RogueLog.Info($"[hunt] fur trade {why} shards+={shards} coinsInstead={coins} held={run.GemShards} cardGems={CardGems.Gained}");
            if (shards > 0)
                RunManager.Push($"皮货贸易：5 枚金币、{shards} 块宝石碎片", RunManager.SchoolColor(School.Hunt));
            else
                RunManager.Push($"皮货贸易：5 枚金币，碎片改为 {coins} 枚金币", RunManager.SchoolColor(School.Hunt));
            RunManager.MarkDirty();
        }

        public static bool NearWall(float x, float range)
        {
            foreach (var wx in WallXs)
                if (Mathf.Abs(wx - x) <= range)
                    return true;
            return false;
        }

        /// <summary>围猎：人在最左和最右城墙之外。没有城墙时不算城外。</summary>
        public static bool OutsideWalls(float x)
        {
            if (WallXs.Count == 0)
                return false;
            var min = float.MaxValue;
            var max = float.MinValue;
            foreach (var wx in WallXs)
            {
                if (wx < min) min = wx;
                if (wx > max) max = wx;
            }
            return x < min - 0.5f || x > max + 0.5f;
        }

        // ───────────── Invulnerability zones ─────────────

        public static void AddZone(float x, float radius, float seconds, string reason)
        {
            Zones.Add(new Zone { X = x, Radius = radius, Until = Time.time + seconds });
            RunManager.Push($"{reason}：周围友军 {seconds:0} 秒内无敌", new Color(1f, 0.95f, 0.6f));
            RogueLog.Info($"Invulnerability zone at x={x:0.0} r={radius} for {seconds}s ({reason})");
        }

        public static bool IsProtected(float x)
        {
            foreach (var z in Zones)
                if (Mathf.Abs(z.X - x) <= z.Radius)
                    return true;
            return false;
        }

        /// <summary>孤王: the first hit on an ally near the monarch each night opens a short shield.</summary>
        public static bool TryLoneKing(float victimX)
        {
            if (_loneKingUsed || !RunManager.IsNight)
                return false;
            Player near = null;
            foreach (var p in GameAccess.ActivePlayers())
            {
                if (p != null && Mathf.Abs(p.transform.position.x - victimX) <= 8f)
                {
                    near = p;
                    break;
                }
            }
            if (near == null)
                return false;
            _loneKingUsed = true;
            AddZone(near.transform.position.x, 8f, 5f, "孤王");
            return true;
        }

        /// <summary>True when x is between the outermost walls. No walls counts as inside.</summary>
        public static bool InsideWalls(float x)
        {
            var xs = new List<float>();
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                if (w == null || !w.gameObject.activeInHierarchy)
                    continue;
                xs.Add(w.transform.position.x);
            }
            if (xs.Count == 0)
                return true;
            var min = xs.Min();
            var max = xs.Max();
            if (Mathf.Abs(max - min) < 0.5f)
            {
                if (min < 0f)
                    return x >= min && x <= 0f;
                return x >= 0f && x <= max;
            }
            return x >= min && x <= max;
        }

        /// <summary>不倒: a wall about to fall is restored to half health once per day. No card means return immediately.</summary>
        public static bool TryUndying(Wall wall, Damageable d, int incoming)
        {
            if (!RunManager.HasRun || RunManager.Stats == null || !RunManager.Stats.DailyRevive)
                return false;
            if (wall == null || d == null)
                return false;
            if (incoming <= 0)
            {
                if (WantUndyingMiss(d.Pointer, 2))
                    RogueLog.Info($"Undying wall {wall.name} incoming={incoming} 不是致死一击");
                return false;
            }
            if (d.hitPoints - incoming > 0)
            {
                if (WantUndyingMiss(d.Pointer, 0))
                    RogueLog.Info($"Undying wall {wall.name} hp={d.hitPoints} incoming={incoming} 血量还没到 0");
                return false;
            }
            if (!UndyingUsed.Add(d.Pointer))
            {
                if (WantUndyingMiss(d.Pointer, 1))
                    RogueLog.Info($"Undying wall {wall.name} skipped 今天已经用过");
                return false;
            }
            var half = Math.Max(1, wall.GetTotalMaxHitPoints() / 2);
            d.hitPoints = half;
            try { wall.UpdateGraphics(); }
            catch (Exception ex) { RogueLog.Warn($"Undying wall graphics: {ex.Message}"); }
            RunManager.Push("不倒：城墙回到一半生命", RunManager.SchoolColor(School.Bulwark));
            RogueLog.Info($"Undying wall {wall.name} restored to {half}");
            return true;
        }

        /// <summary>
        /// 不倒: a knight about to fall is restored to half once per day. Knights and squires have no hit points
        /// (<c>useHitPoints = 0</c>): they fall once a hit leaves at most 1 coin in the purse.
        /// </summary>
        public static bool TryUndyingKnight(Damageable d, int incoming)
        {
            if (!RunManager.HasRun || RunManager.Stats == null || !RunManager.Stats.DailyRevive)
                return false;
            if (d == null)
                return false;
            if (incoming <= 0)
            {
                if (WantUndyingMiss(d.Pointer, 5))
                    RogueLog.Info($"Undying knight {d.name} incoming={incoming} 不是致死一击");
                return false;
            }
            if (!d.useHitPoints)
            {
                var w = d.GetComponent<Knight>()?.Wallet;
                if (w == null || w.Coins - incoming > 1)
                {
                    if (w == null)
                    {
                        if (WantUndyingMiss(d.Pointer, 5))
                            RogueLog.Info($"Undying knight {d.name} incoming={incoming} 不是致死一击");
                    }
                    else if (WantUndyingMiss(d.Pointer, 3))
                        RogueLog.Info($"Undying knight {d.name} purse={w.Coins} incoming={incoming} 血量还没到 0");
                    return false;
                }
                if (!KnightUndyingUsed.Add(d.Pointer))
                {
                    if (WantUndyingMiss(d.Pointer, 4))
                        RogueLog.Info($"Undying knight {d.name} skipped 今天已经用过");
                    return false;
                }
                var before = w.Coins;
                var half = Math.Max(2, w.TotalCapacity / 2);
                if (w.Coins < half)
                    w.AddCurrency(CurrencyType.Coins, half - w.Coins);
                RunManager.Push("不倒：骑士回到一半生命", RunManager.SchoolColor(School.Knight));
                RogueLog.Info($"Undying knight {d.name} purse {before} -> {w.Coins}/{w.TotalCapacity}");
                return true;
            }
            if (d.hitPoints - incoming > 0)
            {
                if (WantUndyingMiss(d.Pointer, 3))
                    RogueLog.Info($"Undying knight {d.name} hp={d.hitPoints} incoming={incoming} 血量还没到 0");
                return false;
            }
            if (!KnightUndyingUsed.Add(d.Pointer))
            {
                if (WantUndyingMiss(d.Pointer, 4))
                    RogueLog.Info($"Undying knight {d.name} skipped 今天已经用过");
                return false;
            }
            var halfHp = Math.Max(1, d.initialHitPoints / 2);
            d.hitPoints = halfHp;
            RunManager.Push("不倒：骑士回到一半生命", RunManager.SchoolColor(School.Knight));
            RogueLog.Info($"Undying knight {d.name} restored to {halfHp}");
            return true;
        }

        /// <summary>城墙 0/1/2、骑士 3/4/5，依次是血量还没到 0、今天已经用过、不是致死一击。没到上限且这个单位这一种还没写过才返回 true。</summary>
        private static bool WantUndyingMiss(IntPtr id, int reason)
        {
            if ((uint)reason >= 6 || UndyingMissCount[reason] >= UndyingMissCap)
                return false;
            if (!UndyingMissOnce.Add((reason, id.ToInt64())))
                return false;
            UndyingMissCount[reason]++;
            return true;
        }

        public static void OnNightfall()
        {
            _loneKingUsed = false;
        }

        // ───────────── Dawn ─────────────

        public static int FarmTaxAmount(RogueStats s, int farms) =>
            s == null ? 0 : Math.Min(10, s.DawnCoinsPerFarmland * Math.Max(0, farms));

        /// <summary>按下时跑一次已拥有的皮货贸易发碎片，并记一座普通传送门。不在每帧调用。</summary>
        public static void DebugOwnedSample()
        {
            var run = RunManager.Run;
            var stats = RunManager.Stats;
            if (run == null || stats == null)
            {
                RogueLog.Info("[persist] no run");
                return;
            }
            if (!stats.FurTrade)
                RogueLog.Info("[persist] fur trade not owned, shards skipped");
            else
            {
                var player = GameAccess.MainPlayer();
                GiveFurShards(run, player != null ? player.transform.position : Vector3.zero, "owned");
            }
            DraftTriggers.DebugNoteRegularPortal();
            var lands = run.IslandLogLands != null ? run.IslandLogLands.Count : 0;
            RogueLog.Info($"[persist] cardGems={CardGems.Gained} shards={run.GemShards} portals={PortalTally.Count} islandLog={lands} land={GameAccess.CurrentLand}");
        }

        /// <summary>按下调试时跑黎明的农业税上限和皮货贸易，打出 [review] 日志。</summary>
        public static void DebugDawnPayouts()
        {
            var s = RunManager.Stats;
            var run = RunManager.Run;
            var player = GameAccess.MainPlayer();
            if (s == null || run == null || player == null)
            {
                RogueLog.Info("[review] dawn payouts: no run");
                return;
            }
            s.DawnCoinsPerFarmland = Math.Max(s.DawnCoinsPerFarmland, 4);
            var farms = StatApplier.FarmlandCount;
            var live = FarmTaxAmount(s, farms);
            var proof = FarmTaxAmount(s, 3);
            if (live > 0)
                GameAccess.GiveCoins(player, live);
            RogueLog.Info($"[review] farm tax farms={farms} rate={s.DawnCoinsPerFarmland} live={live} threeFarms={proof} capped={proof == 10}");
            s.FurTrade = true;
            GameAccess.GiveCoins(player, 5);
            GiveFurShards(run, player != null ? player.transform.position : Vector3.zero, "review");
        }

        public static void OnDawn(RunState run, RogueStats s, bool survivedRedMoon)
        {
            UndyingUsed.Clear();
            KnightUndyingUsed.Clear();
            UndyingMissOnce.Clear();
            Array.Clear(UndyingMissCount, 0, UndyingMissCount.Length);
            var player = GameAccess.MainPlayer();
            var farms = StatApplier.FarmlandCount;

            void Income(int coins, string label, School school)
            {
                if (coins <= 0 || player == null)
                    return;
                GameAccess.GiveCoins(player, coins);
                RunManager.Push($"{label}：+{coins} 金币", RunManager.SchoolColor(school));
            }

            Income(FarmTaxAmount(s, farms), "农业税", School.Harvest);
            Income(s.DawnCoinsPerStrongWall * StrongWalls, "地产税", School.Bulwark);
            if (s.WinterCoinsPerFarmland > 0 && IsWinter())
                Income(s.WinterCoinsPerFarmland * farms, "冬储粮仓", School.Harvest);
            if (s.FarmFlatDaily > 0)
                Income(s.FarmFlatDaily, "千仓万箱", School.Harvest);
            if (s.FurTrade)
            {
                Income(5, "皮货贸易", School.Hunt);
                var x = player != null ? player.transform.position : Vector3.zero;
                GiveFurShards(run, x, "dawn");
            }

            if (s.PeasantsPerDawn > 0)
            {
                var castle = GameAccess.Kingdom?.castle;
                var x = castle != null ? castle.transform.position.x : player != null ? player.transform.position.x : 0f;
                UnitSpawner.SpawnAt("Peasant", x, s.PeasantsPerDawn);
                RunManager.Push($"人口爆炸：{s.PeasantsPerDawn} 名平民来到城堡", RunManager.SchoolColor(School.Harvest));
            }

            run.SacrificeActive = false;
            if (s.SacrificeFire)
            {
                var players = GameAccess.ActivePlayers().Where(p => p != null).ToList();
                var p0 = players.Count > 0 ? players[0] : player;
                var p1 = players.Count > 1 ? players[1] : null;
                var c0 = GameAccess.Coins(p0);
                var c1 = p1 != null ? GameAccess.Coins(p1) : 0;
                if (p0 == null || c0 + c1 < 3)
                {
                    RogueLog.Info($"[sacrifice] skipped have={c0}+{c1}");
                    RunManager.Push("献祭之火：金币不足，今晚没有加成", RunManager.SchoolColor(School.Blood));
                }
                else
                {
                    var t0 = Math.Min(3, c0);
                    var t1 = 3 - t0;
                    GameAccess.TakeCoins(p0, t0);
                    if (t1 > 0)
                        GameAccess.TakeCoins(p1, t1);
                    run.SacrificeActive = true;
                    RogueLog.Info($"[sacrifice] took 1P={t0} 2P={t1}");
                    RunManager.Push("献祭之火：献出 3 金币，到下个黎明前弓箭 25% 概率造成双倍伤害", RunManager.SchoolColor(School.Blood));
                }
            }

            if (run.LoanDawnsLeft > 0 && player != null)
            {
                run.LoanDawnsLeft--;
                var paid = GameAccess.TakeCoins(player, 2);
                RunManager.Push($"高利贷：还款 {paid} 金币（还剩 {run.LoanDawnsLeft} 天）", RunManager.SchoolColor(School.Treasury));
            }
        }

        public static bool IsWinter()
        {
            try { return GameAccess.Director != null && GameAccess.Director.CurrentSeason == Season.Winter; }
            catch { return false; }
        }
    }
}
