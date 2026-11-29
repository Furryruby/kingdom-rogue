using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomRogue.Core
{
    /// <summary>Null-safe accessors for the game singletons used across the mod.</summary>
    internal static class GameAccess
    {
        public static Managers Mgr
        {
            get
            {
                try { return Managers.Inst; }
                catch { return null; }
            }
        }

        public static Kingdom Kingdom => Mgr?.kingdom;
        public static Director Director => Mgr?.director;

        public static bool IsPlaying
        {
            get
            {
                var game = Mgr?.game;
                if (game == null)
                    return false;
                return game.state == Game.State.Playing;
            }
        }

        /// <summary>游戏菜单（开始菜单 / 暂停菜单）是否打开：此时 Game.state == Menu。</summary>
        public static bool InMenu
        {
            get
            {
                try { return Mgr?.game?.state == Game.State.Menu; }
                catch { return false; }
            }
        }

        public static bool HasAuthority
        {
            get
            {
                try { return NetworkBigBoss.HasWorldAuth; }
                catch { return true; }
            }
        }

        public static int CurrentLand
        {
            get
            {
                try { return CampaignSaveData.current?.CurrentLand ?? -1; }
                catch { return -1; }
            }
        }

        public static string CampaignKey
        {
            get
            {
                try
                {
                    var g = GlobalSaveData.loaded;
                    if (g == null)
                        return null;
                    return $"ch{g.currentChallenge}_c{g.currentCampaign}";
                }
                catch { return null; }
            }
        }

        /// <summary>When the current campaign was started (CampaignSaveData.realStartDateTime): a new game in the same slot gets a new value. 0 = unknown.</summary>
        public static int CampaignStamp
        {
            get
            {
                try { return CampaignSaveData.current?.realStartDateTime ?? 0; }
                catch { return 0; }
            }
        }

        /// <summary>Days of the current reign (Director.TotalDaysInReign, all islands); -1 = no director yet.</summary>
        public static int ReignDays
        {
            get
            {
                try
                {
                    var d = Director;
                    return d != null ? d.TotalDaysInReign : -1;
                }
                catch { return -1; }
            }
        }

        public static int IslandDay
        {
            get
            {
                try { return Director?.CurrentIslandDays ?? -1; }
                catch { return -1; }
            }
        }

        public static IEnumerable<Player> ActivePlayers()
        {
            var kingdom = Kingdom;
            if (kingdom == null)
                yield break;
            for (var i = 0; i < 2; i++)
            {
                Player p = null;
                try { p = kingdom.GetPlayer(i); } catch { }
                if (p != null && p.isActiveAndEnabled)
                    yield return p;
            }
        }

        public static Player MainPlayer()
        {
            foreach (var p in ActivePlayers())
                return p;
            return null;
        }

        public static Transform GameLayer()
        {
            try { return GameObject.FindGameObjectWithTag("GameLayer")?.transform; }
            catch { return null; }
        }

        /// <summary>Ground height of the playfield, taken from the castle when present.</summary>
        public static float GroundY()
        {
            try
            {
                var castle = Kingdom?.castle;
                if (castle != null)
                    return castle.transform.position.y;
            }
            catch { }
            // The monarch's own Y is the saddle height, not the ground; the playfield ground sits at 0.
            return 0f;
        }

        public static void GiveCoins(Player player, int amount, CurrencyType type = CurrencyType.Coins)
        {
            if (player == null || amount <= 0)
                return;
            try
            {
                player.wallet.AddCurrency(type, amount);
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"GiveCoins({type},{amount}) failed: {ex.Message}");
            }
        }

        /// <summary>Removes up to <paramref name="amount"/> coins and returns how many were actually taken.</summary>
        public static int TakeCoins(Player player, int amount)
        {
            if (player?.wallet == null || amount <= 0)
                return 0;
            try
            {
                var taken = Math.Min(amount, player.wallet.Coins);
                if (taken > 0)
                    player.wallet.RemoveCurrency(CurrencyType.Coins, taken);
                return taken;
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"TakeCoins({amount}) failed: {ex.Message}");
                return 0;
            }
        }

        public static int Coins(Player player)
        {
            try { return player?.wallet?.Coins ?? 0; }
            catch { return 0; }
        }

        public static int Gems(Player player)
        {
            try { return player?.wallet?.Gems ?? 0; }
            catch { return 0; }
        }

        public static int PlayerIndex(Player player)
        {
            if (player == null)
                return -1;
            for (var i = 0; i < 2; i++)
            {
                Player p = null;
                try { p = Kingdom?.GetPlayer(i); } catch { }
                if (p != null && p.Pointer == player.Pointer)
                    return i;
            }
            return -1;
        }

        public static Player PlayerAt(int index)
        {
            try { return Kingdom?.GetPlayer(index); }
            catch { return null; }
        }

        public static int CountPlayers()
        {
            var n = 0;
            foreach (var _ in ActivePlayers())
                n++;
            return n;
        }

        public static void SumWallets(out int c0, out int c1, out int g0, out int g1)
        {
            c0 = c1 = g0 = g1 = 0;
            var i = 0;
            foreach (var p in ActivePlayers())
            {
                if (i == 0) { c0 = Coins(p); g0 = Gems(p); }
                else { c1 += Coins(p); g1 += Gems(p); }
                i++;
            }
        }

        public static int TotalCoins()
        {
            var n = 0;
            foreach (var p in ActivePlayers())
                n += Coins(p);
            return n;
        }

        public static bool NearAnyMonarch(float x, float range)
        {
            foreach (var p in ActivePlayers())
            {
                try
                {
                    if (p != null && Mathf.Abs(p.transform.position.x - x) <= range)
                        return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>True when x is between the outermost intact walls. No walls yet counts as inside.</summary>
        public static bool InsideWalls(float x)
        {
            var castle = Kingdom?.castle;
            var cx = castle != null ? castle.transform.position.x : 0f;
            float? left = null, right = null;
            foreach (var w in FindAll<Wall>())
            {
                if (w == null)
                    continue;
                try
                {
                    if (!w.isIntact)
                        continue;
                }
                catch { continue; }
                var wx = w.transform.position.x;
                if (wx < cx - 0.5f)
                    left = left.HasValue ? Mathf.Min(left.Value, wx) : wx;
                else if (wx > cx + 0.5f)
                    right = right.HasValue ? Mathf.Max(right.Value, wx) : wx;
            }
            if (left == null && right == null)
                return true;
            if (left.HasValue && x < left.Value - 0.75f)
                return false;
            if (right.HasValue && x > right.Value + 0.75f)
                return false;
            return true;
        }

        /// <summary>Sets the purse to an exact count (debug). Gems stay when <paramref name="gems"/> is negative.</summary>
        public static void SetPurse(Player player, int coins, int gems = -1)
        {
            if (player?.wallet == null)
                return;
            try
            {
                player.wallet.SetCurrency(CurrencyType.Coins, Math.Max(0, coins));
                if (gems >= 0)
                    player.wallet.SetCurrency(CurrencyType.Gems, gems);
            }
            catch (Exception ex) { RogueLog.Warn("SetPurse failed: " + ex.Message); }
        }

        /// <summary>One total, split across the two monarchs. The odd coin goes to player 0. One monarch gets the whole total.</summary>
        public static void GiveSplit(int total, string why)
        {
            if (total <= 0)
                return;
            var players = new List<Player>();
            foreach (var p in ActivePlayers())
                players.Add(p);
            if (players.Count == 0)
                return;
            if (players.Count == 1)
            {
                GiveCoins(players[0], total);
                RogueLog.Info($"[coop] {why} total={total} -> {total}/0 (single)");
                return;
            }
            var second = total / 2;
            var first = total - second;
            GiveCoins(players[0], first);
            GiveCoins(players[1], second);
            RogueLog.Info($"[coop] {why} total={total} -> {first}/{second}");
        }

        /// <summary>Spawns a physical coin in the world; falls back to the nearest wallet.</summary>
        /// <param name="selfDropped">The coins come out of a monarch's purse (J10): the pickup bonus is not rolled when they are collected again.</param>
        public static void DropCoin(Vector3 position, int amount = 1, bool selfDropped = false)
        {
            var parent = GameLayer();
            for (var i = 0; i < amount; i++)
            {
                try
                {
                    var coin = CurrencyManagerExt.SpawnCurrency(CurrencyType.Coins, position + new Vector3(UnityEngine.Random.Range(-0.3f, 0.3f), 1.2f, 0f), Quaternion.identity, parent);
                    if (coin != null)
                    {
                        if (selfDropped)
                            Systems.CoinMarks.Mark(coin, "GameAccess.DropCoin");
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    RogueLog.Debug("SpawnCurrency failed: " + ex.Message);
                }

                Player nearest = null;
                try { nearest = Kingdom?.GetNearestPlayer(position.x); } catch { }
                GiveCoins(nearest ?? MainPlayer(), 1);
            }
        }

        public static T[] FindAll<T>(bool includeInactive = false) where T : UnityEngine.Object
        {
            try
            {
                var arr = UnityEngine.Object.FindObjectsByType<T>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var result = new T[arr.Length];
                for (var i = 0; i < arr.Length; i++)
                    result[i] = arr[i];
                return result;
            }
            catch (Exception ex)
            {
                RogueLog.Debug($"FindAll<{typeof(T).Name}> failed: {ex.Message}");
                return Array.Empty<T>();
            }
        }
    }
}
