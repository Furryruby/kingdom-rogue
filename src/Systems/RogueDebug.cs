using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Debug-only helpers (dumps for the test log, fast clock). Nothing here runs unless a debug hotkey is pressed.</summary>
    internal static class RogueDebug
    {
        private static bool _fast;

        /// <summary>Ctrl+F7: toggles the in-game clock between normal and x20 speed (skips nights/days quickly).</summary>
        public static void ToggleFastClock()
        {
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            _fast = !_fast;
            try { dir.ClockSpeedModifier = _fast ? 20f : 1f; }
            catch (Exception ex) { RogueLog.Warn("ClockSpeedModifier: " + ex.Message); }
            RogueLog.Info($"Debug: clock speed x{(_fast ? 20 : 1)}");
            RunManager.Push(_fast ? "调试：时间 ×20" : "调试：时间恢复正常", Color.cyan);
        }

        private static bool _slow;

        /// <summary>Alt+Ctrl+F7: toggles a x0.25 clock (nights last 4x longer in real time, so slow-walking enemies actually reach the archers).</summary>
        public static void ToggleSlowClock()
        {
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            _slow = !_slow;
            _fast = false;
            try { dir.ClockSpeedModifier = _slow ? 0.25f : 1f; }
            catch (Exception ex) { RogueLog.Warn("ClockSpeedModifier: " + ex.Message); }
            RogueLog.Info($"Debug: clock speed x{(_slow ? 0.25f : 1f)}");
            RunManager.Push(_slow ? "调试：时间 ×0.25" : "调试：时间恢复正常", Color.cyan);
        }

        /// <summary>Payables within 14 units of the monarch: type, x, price, whether the monarch could pay.</summary>
        public static void DumpNear()
        {
            var player = GameAccess.MainPlayer();
            var px = player != null ? player.transform.position.x : 0f;
            var parts = new List<string>();
            var all = GameAccess.Mgr?.payables?.AllPayables;
            if (all == null)
                return;
            for (var i = 0; i < all.Length; i++)
            {
                var p = all[i];
                if (p == null)
                    continue;
                var x = p.transform.position.x;
                if (Mathf.Abs(x - px) > 14f)
                    continue;
                string can = "?";
                try { can = p.CanPay(player) ? "pay" : "nopay"; } catch { }
                parts.Add($"{p.name}[{p.GetType().Name}]@{x:F0} price={p.Price} {can} active={p.gameObject.activeInHierarchy}");
            }
            RogueLog.Info($"[near] kingX={px:F1} " + string.Join("; ", parts));
        }

        public static void DumpFarms()
        {
            var parts = new List<string>();
            foreach (var h in GameAccess.FindAll<Farmhouse>(includeInactive: true))
            {
                if (h == null)
                    continue;
                int count = -1, curMax = -1;
                try { count = h.farmlands != null ? h.farmlands.Count : 0; } catch { }
                try { curMax = h.CurrentMaxFarmlands(); } catch { }
                parts.Add($"{h.name}@{h.transform.position.x:F0} lv={h.level} max={h.maxFarmlands} curMax={curMax} farmlands={count} active={h.gameObject.activeInHierarchy}");
            }
            var yields = GameAccess.FindAll<Farmland>().Where(f => f != null).Select(f => f.coinYield).ToList();
            var farmers = GameAccess.FindAll<Farmer>().Count(f => f != null);
            RogueLog.Info($"[farm] farmers={farmers} farmlands={yields.Count} yields=[{string.Join(",", yields)}] | " + string.Join("; ", parts));
        }

        public static void DumpUnits()
        {
            int N<T>() where T : UnityEngine.Object => GameAccess.FindAll<T>().Count(u => u != null);
            RogueLog.Info($"[units] archers={N<Archer>()} knights={N<Knight>()} workers={N<Worker>()} farmers={N<Farmer>()} pikemen={N<Pikeman>()} peasants={N<Peasant>()} " +
                          $"catapults={N<Catapult>()} ballistas={N<Ballista>()} walls={N<Wall>()} towers={N<Tower>()} deer={N<Deer>()}");
        }
    }
}

