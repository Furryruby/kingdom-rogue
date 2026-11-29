using System;
using System.Collections.Generic;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Dawn income/costs, night-only wall effects and temporary invulnerability zones.</summary>
    internal static class KingdomEffects
    {
        private const float WallScanInterval = 2f;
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
        private static readonly List<float> WallXs = new();
        public static int WallCount => WallXs.Count;
        private static float _nextWallScan;
        private static float _nextRegen;
        private static bool _loneKingUsed;

        public static int StrongWalls { get; private set; }

        public static void Tick()
        {
            if (!GameAccess.IsPlaying)
                return;
            var now = Time.time;
            Zones.RemoveAll(z => z.Until < now);

            if (now >= _nextWallScan)
            {
                _nextWallScan = now + WallScanInterval;
                try { ScanWalls(); }
                catch (Exception ex) { RogueLog.Debug("ScanWalls: " + ex.Message); }
            }

            var regen = RunManager.HasRun ? RunManager.Stats.WallRegenPerTick : 0;
            if (regen > 0 && RunManager.IsNight && now >= _nextRegen)
            {
                _nextRegen = now + WallRegenInterval;
                try { RegenWalls(regen); }
                catch (Exception ex) { RogueLog.Debug("RegenWalls: " + ex.Message); }
            }
        }

        private static void ScanWalls()
        {
            WallXs.Clear();
            var strong = 0;
            foreach (var w in GameAccess.FindAll<Wall>())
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
            foreach (var w in GameAccess.FindAll<Wall>())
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
        }

        private static void RegenWalls(int amount)
        {
            var healed = 0;
            foreach (var w in GameAccess.FindAll<Wall>())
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

        public static bool NearWall(float x, float range)
        {
            foreach (var wx in WallXs)
                if (Mathf.Abs(wx - x) <= range)
                    return true;
            return false;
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
            foreach (var player in GameAccess.ActivePlayers())
            {
                if (player == null)
                    continue;
                var px = player.transform.position.x;
                if (Mathf.Abs(px - victimX) > 8f)
                    continue;
                _loneKingUsed = true;
                AddZone(px, 8f, 5f, "孤王");
                RogueLog.Info($"[loneking] player={GameAccess.PlayerIndex(player)} x={px:0}");
                return true;
            }
            return false;
        }

        /// <summary>永恒城墙: a wall about to fall is restored to half health once per night.</summary>
        public static bool TryUndying(Wall wall, Damageable d, int incoming)
        {
            if (wall == null || d == null || d.hitPoints - incoming > 0 || !UndyingUsed.Add(d.Pointer))
                return false;
            var half = Math.Max(1, wall.GetTotalMaxHitPoints() / 2);
            d.hitPoints = half;
            RunManager.Push("永恒城墙：城墙重新屹立！", RunManager.SchoolColor(School.Bulwark));
            RogueLog.Info($"Undying wall {wall.name} restored to {half}");
            return true;
        }

        /// <summary>
        /// 王者之剑: a knight about to fall is restored to full health once per night (per knight). Knights and squires have no hit points
        /// (<c>useHitPoints = 0</c>): they are demoted once a hit leaves at most 1 coin in the purse, and full health is a full purse.
        /// </summary>
        public static bool TryUndyingKnight(Damageable d, int incoming)
        {
            if (d == null)
                return false;
            if (!d.useHitPoints)
            {
                var w = d.GetComponent<Knight>()?.Wallet;
                if (w == null || w.Coins - incoming > 1 || !KnightUndyingUsed.Add(d.Pointer))
                    return false;
                var before = w.Coins;
                w.AddCurrency(CurrencyType.Coins, Math.Max(0, w.TotalCapacity - before));
                RunManager.Push("王者之剑：骑士重新站了起来！", RunManager.SchoolColor(School.Knight));
                RogueLog.Info($"Undying knight {d.name} purse {before} -> {w.Coins}/{w.TotalCapacity}");
                return true;
            }
            if (d.hitPoints - incoming > 0 || !KnightUndyingUsed.Add(d.Pointer))
                return false;
            var full = Math.Max(1, d.initialHitPoints);
            d.hitPoints = full;
            RunManager.Push("王者之剑：骑士重新站了起来！", RunManager.SchoolColor(School.Knight));
            RogueLog.Info($"Undying knight {d.name} restored to {full}");
            return true;
        }

        public static void OnNightfall()
        {
            UndyingUsed.Clear();
            KnightUndyingUsed.Clear();
            _loneKingUsed = false;
        }

        // ───────────── Dawn ─────────────

        public static void OnDawn(RunState run, RogueStats s, bool survivedRedMoon)
        {
            var player = GameAccess.MainPlayer();
            var farms = StatApplier.FarmlandCount;

            void Income(int coins, string label, School school)
            {
                if (coins <= 0 || player == null)
                    return;
                GameAccess.GiveCoins(player, coins);
                RunManager.Push($"{label}：+{coins} 金币", RunManager.SchoolColor(school));
            }

            Income(s.DawnCoinsPerFarmland * farms, "农业税", School.Harvest);
            Income(s.DawnCoinsPerStrongWall * StrongWalls, "地产税", School.Bulwark);
            if (survivedRedMoon)
                Income(s.RedMoonDawnCoinsPerFarmland * farms, "收获之月", School.Harvest);
            if (s.WinterCoinsPerFarmland > 0 && IsWinter())
                Income(s.WinterCoinsPerFarmland * farms, "冬储粮仓", School.Harvest);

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
                var p0 = GameAccess.PlayerAt(0) ?? player;
                var p1 = GameAccess.PlayerAt(1);
                var from0 = GameAccess.TakeCoins(p0, 3);
                var from1 = from0 < 3 && p1 != null && p1.Pointer != p0?.Pointer ? GameAccess.TakeCoins(p1, 3 - from0) : 0;
                if (from0 + from1 == 3)
                {
                    run.SacrificeActive = true;
                    RogueLog.Info($"[sacrifice] paid {from0}+{from1}");
                    RunManager.Push("献祭之火：献出 3 金币，今晚弓箭 60% 概率造成双倍伤害", RunManager.SchoolColor(School.Blood));
                }
                else
                {
                    GameAccess.GiveCoins(p0, from0);
                    GameAccess.GiveCoins(p1, from1);
                    RogueLog.Info($"[sacrifice] refund {from0}+{from1} (not enough)");
                    RunManager.Push("献祭之火：金币不足，今晚没有加成", RunManager.SchoolColor(School.Blood));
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
