using System;
using System.Collections.Generic;
using System.Linq;
using Rewired;

namespace KingdomRogue.Core
{
    /// <summary>Reads the game's own keyboard bindings from Rewired (separate class so Rewired is only loaded when called).</summary>
    internal static class KeyBindingCheck
    {
        /// <summary>Names of every keyboard key (Rewired KeyboardKeyCode names match UnityEngine.KeyCode for letters) that has an action.</summary>
        public static HashSet<string> BoundKeyboardKeys(out string summary)
        {
            var keys = new HashSet<string>();
            var parts = new List<string>();
            var players = ReInput.players.AllPlayers;
            var playerCount = ReInput.players.allPlayerCount;
            for (var pi = 0; pi < playerCount; pi++)
            {
                var player = players[pi];
                var maps = new Il2CppSystem.Collections.Generic.List<ControllerMap>();
                player.controllers.maps.GetAllMaps(ControllerType.Keyboard, maps);
                for (var mi = 0; mi < maps.Count; mi++)
                {
                    var elements = maps[mi].ElementMaps;
                    for (var ei = 0; ei < maps[mi].elementMapCount; ei++)
                    {
                        var em = elements[ei];
                        var key = em.keyboardKeyCode.ToString();
                        if (key == "None")
                            continue;
                        keys.Add(key);
                        string action = em.actionId.ToString();
                        try { action = ReInput.mapping.GetAction(em.actionId)?.name ?? action; } catch { }
                        parts.Add($"{player.name}:{key}={action}");
                    }
                }
            }
            summary = parts.Count == 0 ? "(none read)" : string.Join(" ", parts.Distinct());
            return keys;
        }
    }
}