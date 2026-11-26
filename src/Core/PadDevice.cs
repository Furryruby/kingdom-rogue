using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime;
using Rewired;
using RwPlayer = Rewired.Player;
using UnityEngine;

namespace KingdomRogue.Core
{
    /// <summary>Logical gamepad buttons (positional names, labelled per brand by <see cref="PadDevice.Label"/>).</summary>
    [Flags]
    internal enum PadBtn
    {
        None = 0,
        South = 1 << 0,   // Xbox A / PS ✕        (template actionBottomRow1)
        East = 1 << 1,    // Xbox B / PS ○        (actionBottomRow2)
        West = 1 << 2,    // Xbox X / PS □        (actionTopRow1)
        North = 1 << 3,   // Xbox Y / PS △        (actionTopRow2)
        LB = 1 << 4,      // leftShoulder1
        RB = 1 << 5,      // rightShoulder1
        LT = 1 << 6,      // leftShoulder2 (axis)
        RT = 1 << 7,      // rightShoulder2 (axis)
        View = 1 << 8,    // center1 (Back / Select / Share)
        Menu = 1 << 9,    // center2 (Start / Options)
        L3 = 1 << 10,
        R3 = 1 << 11,
        DUp = 1 << 12,
        DDown = 1 << 13,
        DLeft = 1 << 14,
        DRight = 1 << 15,
    }

    /// <summary>
    /// Thin wrapper over Rewired for the mod's gamepad support (a separate class so Rewired is only touched when a pad is probed).
    /// Reads the "Gamepad" controller template (id 83b427e4-…) elements straight from the device, which works regardless of which
    /// of the game's action maps are enabled; <see cref="SetBlocked"/> disables every Joystick <see cref="ControllerMap"/> of the
    /// owning players so the game sees no gamepad input, and restores each map's previous enabled state afterwards.
    /// </summary>
    internal static class PadDevice
    {
        private const string GamepadTemplateGuid = "83b427e4-086f-47f3-bb06-be266abd1ca5";

        // Gamepad template element ids (read from the game's HardwareJoystickTemplateMap, see docs/调研/v2技术调研_B.md 2.2).
        private const int IdStickX = 0, IdStickY = 1, IdSouth = 4, IdEast = 5, IdWest = 7, IdNorth = 8, IdLB = 10, IdLT = 11,
            IdRB = 12, IdRT = 13, IdView = 14, IdMenu = 15, IdL3 = 17, IdR3 = 18, IdDUp = 19, IdDRight = 20, IdDDown = 21, IdDLeft = 22;

        private sealed class Handle
        {
            public Joystick Joy;
            public int JoyId;
            public RwPlayer Owner;
            public IControllerTemplateButton[] Buttons;   // indexed like ButtonOrder
            public IControllerTemplateAxis[] Axes;        // LT, RT
            public IControllerTemplateAxis StickX, StickY;
            public string Name;
        }

        private static readonly PadBtn[] ButtonOrder =
        {
            PadBtn.South, PadBtn.East, PadBtn.West, PadBtn.North, PadBtn.LB, PadBtn.RB, PadBtn.View, PadBtn.Menu,
            PadBtn.L3, PadBtn.R3, PadBtn.DUp, PadBtn.DDown, PadBtn.DLeft, PadBtn.DRight,
        };

        private static readonly int[] ButtonIds =
        {
            IdSouth, IdEast, IdWest, IdNorth, IdLB, IdRB, IdView, IdMenu, IdL3, IdR3, IdDUp, IdDDown, IdDLeft, IdDRight,
        };

        private static readonly List<Handle> Handles = new();
        private static readonly List<RwPlayer> Owners = new();
        private static int _signature = -1;
        private static bool _loggedFailure;

        /// <summary>Hardware name of the first pad (used to pick Xbox / PlayStation / Switch button labels).</summary>
        public static string HardwareName { get; private set; } = "";

        /// <summary>True when the first pad looks like a PlayStation pad (DualShock / DualSense).</summary>
        public static bool IsPlayStation { get; private set; }

        public static bool IsSwitch { get; private set; }

        // ───────────── discovery ─────────────

        /// <summary>Rebuilds the handle list when the set of joysticks changed. Returns whether at least one usable pad exists.</summary>
        public static bool Probe(bool allowP2)
        {
            try
            {
                if (!ReInput.isReady)
                    return false;
                var sig = Signature(allowP2);
                if (sig != _signature)
                {
                    _signature = sig;
                    Rebuild(allowP2);
                }
                return Handles.Count > 0;
            }
            catch (Exception ex)
            {
                if (!_loggedFailure)
                {
                    _loggedFailure = true;
                    RogueLog.Warn("[pad] probe failed: " + ex);
                }
                return false;
            }
        }

        private static int Signature(bool allowP2)
        {
            // joystick ids + which player owns each one: joining local co-op moves a pad from Player0 (or from nobody) to
            // Player1 without changing the joystick list, so ownership must be part of the signature.
            var h = allowP2 ? 17 : 13;
            var list = ReInput.controllers.Joysticks;
            var n = ReInput.controllers.joystickCount;
            for (var i = 0; i < n; i++)
            {
                var j = list[i];
                if (j != null)
                    h = h * 31 + j.id + (j.isConnected ? 1000 : 0);
            }
            var players = ReInput.players.AllPlayers;
            for (var pi = 0; pi < ReInput.players.allPlayerCount; pi++)
            {
                var p = players[pi];
                if (p == null || p.id >= 1000000)
                    continue;
                var joys = p.controllers.Joysticks;
                for (var ji = 0; ji < p.controllers.joystickCount; ji++)
                    if (joys[ji] != null)
                        h = h * 31 + (p.id + 1) * 7919 + joys[ji].id;
            }
            return h * 31 + n;
        }

        private static void Rebuild(bool allowP2)
        {
            // The owners may change below: give the old owners' maps back first, the caller's watchdog re-blocks the new set.
            if (Blocked.Count > 0)
                Restore();
            Handles.Clear();
            Owners.Clear();
            var seen = new HashSet<int>();
            // Real players only (the Rewired "System" player has a huge id), lowest id first = P1.
            var real = new List<RwPlayer>();
            var allPlayers = ReInput.players.AllPlayers;
            for (var pi = 0; pi < ReInput.players.allPlayerCount; pi++)
            {
                var rp = allPlayers[pi];
                if (rp != null && rp.id < 1000000 && rp.name != "System")
                    real.Add(rp);
            }
            real.Sort((a, b) => a.id.CompareTo(b.id));
            var take = allowP2 ? 2 : 1;
            for (var pi = 0; pi < real.Count && Owners.Count < take; pi++)
            {
                var p = real[pi];
                Owners.Add(p);
                var joys = p.controllers.Joysticks;
                for (var ji = 0; ji < p.controllers.joystickCount; ji++)
                    TryAdd(joys[ji], p, seen);
            }
            // A pad that is connected but not assigned to any player we read yet (assignJoysticksToPlayingPlayersOnly: the second pad
            // stays unassigned until P2 joins). Read it too with AllowP2, otherwise only when there is no other pad.
            if ((allowP2 || Handles.Count == 0) && ReInput.controllers.joystickCount > 0)
            {
                var all = ReInput.controllers.Joysticks;
                for (var ji = 0; ji < ReInput.controllers.joystickCount; ji++)
                    TryAdd(all[ji], null, seen);
            }

            HardwareName = Handles.Count > 0 ? Handles[0].Name : "";
            var lower = HardwareName.ToLowerInvariant();
            IsPlayStation = lower.Contains("dualshock") || lower.Contains("dualsense") || lower.Contains("playstation") || lower.Contains("ps4") || lower.Contains("ps5") || lower.Contains("wireless controller");
            IsSwitch = lower.Contains("switch") || lower.Contains("joy-con") || lower.Contains("joycon") || lower.Contains("pro controller");

            var sb = new StringBuilder();
            sb.Append($"[pad] rebuilt: {Handles.Count} usable pad(s), owners=");
            foreach (var o in Owners)
                sb.Append($"{o.name}({o.id}) ");
            foreach (var h in Handles)
                sb.Append($"| {h.Name} owner={(h.Owner != null ? h.Owner.name : "none")}");
            sb.Append($" ps={IsPlayStation} switch={IsSwitch}");
            RogueLog.Info(sb.ToString());
        }

        private static void TryAdd(Joystick joy, RwPlayer owner, HashSet<int> seen)
        {
            if (joy == null || !joy.isConnected || !seen.Add(joy.id))
                return;
            try
            {
                var tpl = FindTemplate(joy);
                if (tpl == null)
                {
                    RogueLog.Warn($"[pad] {joy.name}: no Gamepad template (hardware not recognised by Rewired); ignored");
                    return;
                }
                var h = new Handle { Joy = joy, JoyId = joy.id, Owner = owner, Name = joy.hardwareName ?? joy.name ?? "?" };
                h.Buttons = new IControllerTemplateButton[ButtonIds.Length];
                for (var i = 0; i < ButtonIds.Length; i++)
                    h.Buttons[i] = tpl.GetElement(ButtonIds[i])?.TryCast<IControllerTemplateButton>();
                h.Axes = new[]
                {
                    tpl.GetElement(IdLT)?.TryCast<IControllerTemplateAxis>(),
                    tpl.GetElement(IdRT)?.TryCast<IControllerTemplateAxis>(),
                };
                h.StickX = tpl.GetElement(IdStickX)?.TryCast<IControllerTemplateAxis>();
                h.StickY = tpl.GetElement(IdStickY)?.TryCast<IControllerTemplateAxis>();
                var missing = 0;
                foreach (var b in h.Buttons)
                    if (b == null)
                        missing++;
                if (missing > 0 || h.StickX == null || h.StickY == null)
                    RogueLog.Warn($"[pad] {h.Name}: {missing} template buttons / sticks missing (TryCast failed?)");
                Handles.Add(h);
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] could not bind template: " + ex.Message);
            }
        }

        private static IControllerTemplate FindTemplate(Joystick joy)
        {
            var guid = new Il2CppSystem.Guid(GamepadTemplateGuid);
            try
            {
                var t = joy.GetTemplate(guid);
                if (t != null)
                    return t;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("[pad] GetTemplate(Guid) failed: " + ex.Message);
            }
            // fallback: walk the controller's template list
            var list = joy.Templates;
            for (var i = 0; list != null && i < joy.templateCount; i++)
            {
                var t = list[i];
                if (t != null && t.typeGuid.ToString() == guid.ToString())
                    return t;
            }
            return null;
        }

        // ───────────── polling ─────────────

        /// <summary>Held buttons (merged over all handled pads) and the left stick. False when no pad is usable (disconnected).</summary>
        public static bool Poll(out PadBtn held, out Vector2 stick)
        {
            held = PadBtn.None;
            stick = Vector2.zero;
            if (Handles.Count == 0)
                return false;
            try
            {
                foreach (var h in Handles)
                {
                    if (!h.Joy.isConnected)
                        continue;
                    for (var i = 0; i < h.Buttons.Length; i++)
                        if (h.Buttons[i] != null && h.Buttons[i].value)
                            held |= ButtonOrder[i];
                    if (h.Axes[0] != null && h.Axes[0].value > 0.6f)
                        held |= PadBtn.LT;
                    if (h.Axes[1] != null && h.Axes[1].value > 0.6f)
                        held |= PadBtn.RT;
                    var x = h.StickX != null ? h.StickX.value : 0f;
                    var y = h.StickY != null ? h.StickY.value : 0f;
                    if (Mathf.Abs(x) > Mathf.Abs(stick.x))
                        stick.x = x;
                    if (Mathf.Abs(y) > Mathf.Abs(stick.y))
                        stick.y = y;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!_loggedFailure)
                {
                    _loggedFailure = true;
                    RogueLog.Warn("[pad] poll failed: " + ex);
                }
                Handles.Clear();
                _signature = -1;
                return false;
            }
        }

        /// <summary>Small rumble on the first pad that supports it (best effort).</summary>
        public static void Rumble(float strength = 0.5f, float seconds = 0.12f)
        {
            if (Plugin.GamepadRumble != null && !Plugin.GamepadRumble.Value)
                return;
            try
            {
                foreach (var h in Handles)
                    if (h.Joy.supportsVibration)
                    {
                        h.Joy.SetVibration(strength, strength, seconds, seconds);
                        return;
                    }
            }
            catch { }
        }

        // ───────────── blocking the game's own gamepad input ─────────────

        /// <summary>Maps the mod switched off (they were on); only these are switched back on.</summary>
        private static readonly Dictionary<IntPtr, ControllerMap> Blocked = new();
        private static Il2CppSystem.Collections.Generic.List<ControllerMap> _tmp;

        public static bool IsBlocking => Blocked.Count > 0;

        /// <summary>
        /// Disables (on = true) every enabled Joystick map of the owning players except the game's Menu categories and remembers it;
        /// call it every frame while blocking so maps the game re-enables (new pads) get disabled again. on = false re-enables exactly
        /// the remembered maps — maps that were already off stay as the game left them.
        /// </summary>
        public static void SetBlocked(bool on)
        {
            try
            {
                if (!on)
                {
                    Restore();
                    return;
                }
                _tmp ??= new Il2CppSystem.Collections.Generic.List<ControllerMap>();
                foreach (var owner in Owners)
                {
                    _tmp.Clear();
                    owner.controllers.maps.GetAllMaps(ControllerType.Joystick, _tmp);
                    for (var i = 0; i < _tmp.Count; i++)
                    {
                        var m = _tmp[i];
                        if (m == null || IsGameOwnedCategory(m.categoryId))
                            continue;
                        if (!m.enabled)
                            continue;
                        Blocked[m.Pointer] = m;
                        m.enabled = false;
                    }
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] SetBlocked(" + on + "): " + ex.Message);
                if (on)
                    Restore();
            }
        }

        private static void Restore()
        {
            foreach (var m in Blocked.Values)
            {
                try { m.enabled = true; }
                catch (Exception ex) { RogueLog.Warn("[pad] restore map: " + ex.Message); }
            }
            Blocked.Clear();
        }

        private static readonly Dictionary<int, bool> GameOwnedCategories = new();

        /// <summary>
        /// The "Menu" / "Menu.PS4-JP" categories are switched by the game itself (Menu.SetMenuInput) and are off during play;
        /// the mod never blocks or restores them, so a snapshot can not leave them on (LB/RB paging, A/B swapped) after mod mode.
        /// </summary>
        private static bool IsGameOwnedCategory(int categoryId)
        {
            if (GameOwnedCategories.TryGetValue(categoryId, out var owned))
                return owned;
            try
            {
                var name = ReInput.mapping.GetMapCategory(categoryId)?.name ?? "";
                owned = name.StartsWith("Menu", StringComparison.OrdinalIgnoreCase);
            }
            catch { owned = false; }
            GameOwnedCategories[categoryId] = owned;
            return owned;
        }

        /// <summary>"Player0: Default 1/1, Menu 0/1" — enabled Joystick maps per category of each owner (diagnostics).</summary>
        public static string DescribeMaps()
        {
            try
            {
                _tmp ??= new Il2CppSystem.Collections.Generic.List<ControllerMap>();
                var sb = new StringBuilder();
                foreach (var owner in Owners)
                {
                    _tmp.Clear();
                    owner.controllers.maps.GetAllMaps(ControllerType.Joystick, _tmp);
                    var cats = new SortedDictionary<string, (int on, int all)>();
                    for (var i = 0; i < _tmp.Count; i++)
                    {
                        var m = _tmp[i];
                        if (m == null)
                            continue;
                        string name;
                        try { name = ReInput.mapping.GetMapCategory(m.categoryId)?.name ?? m.categoryId.ToString(); }
                        catch { name = m.categoryId.ToString(); }
                        cats.TryGetValue(name, out var c);
                        cats[name] = (c.on + (m.enabled ? 1 : 0), c.all + 1);
                    }
                    if (sb.Length > 0)
                        sb.Append(" | ");
                    sb.Append(owner.name).Append(':');
                    foreach (var kv in cats)
                        sb.Append($" {kv.Key} {kv.Value.on}/{kv.Value.all}");
                }
                return sb.Length > 0 ? sb.ToString() : "no owners";
            }
            catch (Exception ex) { return "maps: " + ex.Message; }
        }

        // ───────────── labels ─────────────

        public static string Label(PadBtn b)
        {
            switch (b)
            {
                case PadBtn.South: return IsPlayStation ? "✕" : IsSwitch ? "B" : "A";
                case PadBtn.East: return IsPlayStation ? "○" : IsSwitch ? "A" : "B";
                case PadBtn.West: return IsPlayStation ? "□" : IsSwitch ? "Y" : "X";
                case PadBtn.North: return IsPlayStation ? "△" : IsSwitch ? "X" : "Y";
                case PadBtn.LB: return IsPlayStation ? "L1" : IsSwitch ? "L" : "LB";
                case PadBtn.RB: return IsPlayStation ? "R1" : IsSwitch ? "R" : "RB";
                case PadBtn.LT: return IsPlayStation ? "L2" : IsSwitch ? "ZL" : "LT";
                case PadBtn.RT: return IsPlayStation ? "R2" : IsSwitch ? "ZR" : "RT";
                case PadBtn.View: return IsPlayStation ? "Share" : IsSwitch ? "−" : "View";
                case PadBtn.Menu: return IsPlayStation ? "Options" : IsSwitch ? "+" : "Start";
                case PadBtn.L3: return "L3";
                case PadBtn.R3: return "R3";
                case PadBtn.DUp: return "↑";
                case PadBtn.DDown: return "↓";
                case PadBtn.DLeft: return "←";
                case PadBtn.DRight: return "→";
                default: return b.ToString();
            }
        }
    }
}
