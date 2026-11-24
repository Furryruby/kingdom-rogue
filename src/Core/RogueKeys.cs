using System;
using System.Collections.Generic;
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