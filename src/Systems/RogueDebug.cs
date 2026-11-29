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
        private const float FastClock = 20f, SlowClock = 0.25f;

        /// <summary>Director whose clock a debug key changed this session (null = none); the multiplier never outlives it.</summary>
        private static IntPtr _clockDir;

        /// <summary>Ctrl+F7: toggles the in-game clock between normal and x20 speed (skips nights/days quickly).</summary>
        public static void ToggleFastClock() => ToggleClock(FastClock);

        /// <summary>Alt+Ctrl+F7: toggles a x0.25 clock (nights last 4x longer in real time, so slow-walking enemies actually reach the archers).</summary>
        public static void ToggleSlowClock() => ToggleClock(SlowClock);

        private static void ToggleClock(float speed)
        {
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            float cur;
            try { cur = dir.ClockSpeedModifier; }
            catch { cur = 1f; }
            var on = !Mathf.Approximately(cur, speed);
            try { dir.ClockSpeedModifier = on ? speed : 1f; }
            catch (Exception ex) { RogueLog.Warn("ClockSpeedModifier: " + ex.Message); }
            _clockDir = on ? dir.Pointer : IntPtr.Zero;
            RogueLog.Info($"Debug: clock speed x{(on ? speed : 1f):0.##}");
            if (on && Time.timeScale < 0.05f)
                RogueLog.Info("[clock] speed is set, but timeScale is 0. A draft, 先见, notice, legacy shop or F6 details panel is pausing the game, so the day will not advance until that panel is closed.");
            RunManager.Push(on ? $"调试：时间 ×{speed:0.##}" : "调试：时间恢复正常", Color.cyan);
        }

        private static float _nextClockCheck;

        /// <summary>
        /// The game saves Director.ClockSpeedModifier with the campaign (DirectorData.clockSpeedModifier), so a debug x20 / x0.25 left on at save time
        /// came back after a restart. Twice a second: a debug value this session did not set (loaded from a save, or a new Director), or any debug
        /// value once DebugHotkeys is off, is put back to x1.
        /// </summary>
        public static void TickClock()
        {
            if (Time.realtimeSinceStartup < _nextClockCheck)
                return;
            _nextClockCheck = Time.realtimeSinceStartup + 0.5f;
            var dir = GameAccess.Director;
            if (dir == null)
                return;
            try
            {
                var cur = dir.ClockSpeedModifier;
                if (!Mathf.Approximately(cur, FastClock) && !Mathf.Approximately(cur, SlowClock))
                {
                    _clockDir = IntPtr.Zero;
                    return;
                }
                var debugOn = Plugin.DebugHotkeys != null && Plugin.DebugHotkeys.Value;
                var ours = dir.Pointer == _clockDir;
                if (debugOn && ours)
                    return;
                // x0.25 is only undone when this session set it: a slow clock from elsewhere may be the game's own (ghost hints carry a clock modifier).
                if (!ours && !Mathf.Approximately(cur, FastClock))
                    return;
                dir.ClockSpeedModifier = 1f;
                _clockDir = IntPtr.Zero;
                RogueLog.Info($"Debug: clock speed x{cur:0.##} -> x1 ({(debugOn ? "left over from a save / earlier session" : "debug hotkeys off")})");
            }
            catch (Exception ex) { RogueLog.Debug("TickClock: " + ex.Message); }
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

