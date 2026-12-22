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

        /// <summary>0 = 1P, 1 = 2P. -1 when the player is null.</summary>
        public static int PlayerIndex(Player player)
        {
            if (player == null)
                return -1;
            var kingdom = Kingdom;
            if (kingdom == null)
                return 0;
            for (var i = 0; i < 2; i++)
            {
                try
                {
                    if (kingdom.GetPlayer(i) == player)
                        return i;
                }
                catch { break; }
            }
            return 0;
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
                // Return the engine array as-is. Copying it every scan allocated a second array and the GC
                // pause showed up as one dropped frame, then the camera jumping ahead to catch up.
                return UnityEngine.Object.FindObjectsByType<T>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            }
            catch (Exception ex)
            {
                RogueLog.Debug($"FindAll<{typeof(T).Name}> failed: {ex.Message}");
                return Array.Empty<T>();
            }
        }

        private static bool _wallFallbackLogged;

        /// <summary>
        /// Live walls. FindObjectsByType&lt;Wall&gt; sometimes returns empty after a reload even though Wall3 payables are standing,
        /// so an empty result falls back to the payable list, then to scene objects.
        /// </summary>
        public static Wall[] FindWalls()
        {
            var found = FindAll<Wall>();
            if (found != null && found.Length > 0)
                return found;
            var list = new List<Wall>();
            var seen = new HashSet<int>();
            void Add(Wall w)
            {
                if (w == null || !w.gameObject.scene.IsValid())
                    return;
                if (!seen.Add(w.GetInstanceID()))
                    return;
                list.Add(w);
            }
            var all = Mgr?.payables?.AllPayables;
            if (all != null)
            {
                for (var i = 0; i < all.Length; i++)
                {
                    var p = all[i];
                    if (p == null)
                        continue;
                    Add(p.GetComponent<Wall>());
                    Add(p.GetComponentInParent<Wall>());
                    Add(p.GetComponentInChildren<Wall>(true));
                }
            }
            if (list.Count == 0)
            {
                foreach (var w in Resources.FindObjectsOfTypeAll<Wall>())
                    Add(w);
            }
            if (!_wallFallbackLogged)
            {
                _wallFallbackLogged = true;
                RogueLog.Info($"[walls] FindAll empty, fallback count={list.Count}");
            }
            return list.ToArray();
        }
    }
}
