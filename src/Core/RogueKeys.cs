using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KingdomRogue.Core
{
    /// <summary>
    /// All mod hotkeys that are part of normal play (debug hotkeys live in RogueDriver). Change the defaults here only.
    /// On the first run load <see cref="Resolve"/> checks the game's Rewired keyboard maps and moves a key to the next free
    /// candidate if the default is already bound by the game.
    /// </summary>
    internal static class RogueKeys
    {
        /// <summary>Cycles the selected building in the backpack (default B).</summary>
        public static KeyCode BackpackCycle { get; private set; } = KeyCode.B;

        /// <summary>Places the selected backpack building at the monarch's position (default G).</summary>
        public static KeyCode BackpackPlace { get; private set; } = KeyCode.G;

        // ───────────── Legacy shop panel (only read while the panel is open and the game is paused) ─────────────
        // Digits 1-9 / 0 also jump straight to an item. Arrow keys are movement keys in the game, but nothing moves while paused.

        /// <summary>Selection up / down in the legacy shop.</summary>
        public static KeyCode LegacyUp { get; private set; } = KeyCode.UpArrow;
        public static KeyCode LegacyDown { get; private set; } = KeyCode.DownArrow;
        /// <summary>Buy one level of the selected item (→).</summary>
        public static KeyCode LegacyBuy { get; private set; } = KeyCode.RightArrow;
        /// <summary>Refund one level of the selected item (←).</summary>
        public static KeyCode LegacyRefund { get; private set; } = KeyCode.LeftArrow;
        /// <summary>Refund everything (free reset).</summary>
        public static KeyCode LegacyReset { get; private set; } = KeyCode.Backspace;
        /// <summary>Cycle the school chosen with 流派偏好.</summary>
        public static KeyCode LegacySchoolNext { get; private set; } = KeyCode.Tab;
        /// <summary>Confirm and start the dynasty (KeypadEnter works too).</summary>
        public static KeyCode LegacyConfirm { get; private set; } = KeyCode.Return;

        private static readonly KeyCode[] CycleCandidates = { KeyCode.B, KeyCode.N, KeyCode.V, KeyCode.M, KeyCode.K };
        private static readonly KeyCode[] PlaceCandidates = { KeyCode.G, KeyCode.H, KeyCode.J, KeyCode.L, KeyCode.T };

        private static bool _resolved;

        public static string Label(KeyCode key) => key.ToString();

        /// <summary>Picks non-conflicting keys (once per session) and logs what the game binds on the keyboard.</summary>
        public static void Resolve()
        {
            if (_resolved)
                return;
            _resolved = true;
            try
            {
                var bound = KeyBindingCheck.BoundKeyboardKeys(out var summary);
                RogueLog.Info("[keys] game keyboard bindings: " + summary);
                BackpackCycle = Pick(CycleCandidates, bound, null);
                BackpackPlace = Pick(PlaceCandidates, bound, BackpackCycle);
                RogueLog.Info($"[keys] backpack keys: cycle={BackpackCycle} place={BackpackPlace}" +
                              (BackpackCycle != KeyCode.B || BackpackPlace != KeyCode.G ? " (default B/G conflicts with a game binding)" : " (no conflict with game bindings)"));
                var legacyKeys = new[] { LegacyUp, LegacyDown, LegacyBuy, LegacyRefund, LegacyReset, LegacySchoolNext, LegacyConfirm };
                var shared = legacyKeys.Where(k => bound.Contains(k.ToString())).Select(k => k.ToString()).ToList();
                RogueLog.Info("[keys] legacy panel keys: " + string.Join("/", legacyKeys) +
                              (shared.Count == 0 ? " (none bound by the game)" : $" (also bound by the game: {string.Join(",", shared)}; harmless, the game is paused while the panel is open)"));
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[keys] could not read Rewired bindings, keeping defaults: " + ex.Message);
            }
        }

        private static KeyCode Pick(KeyCode[] candidates, HashSet<string> bound, KeyCode? other)
        {
            foreach (var c in candidates)
                if (c != other && !bound.Contains(c.ToString()))
                    return c;
            return candidates[0];
        }
    }
}