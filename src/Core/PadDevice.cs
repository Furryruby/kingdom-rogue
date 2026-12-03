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

    internal enum StickFlick { None, Left, Right, Up, Down }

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
        private const int IdStickX = 0, IdStickY = 1, IdRStickX = 2, IdRStickY = 3, IdSouth = 4, IdEast = 5, IdWest = 7, IdNorth = 8, IdLB = 10, IdLT = 11,
            IdRB = 12, IdRT = 13, IdView = 14, IdMenu = 15, IdL3 = 17, IdR3 = 18, IdDUp = 19, IdDRight = 20, IdDDown = 21, IdDLeft = 22;

        private sealed class Handle
        {
            public Joystick Joy;
            public int JoyId;
            public RwPlayer Owner;
            public IControllerTemplateButton[] Buttons;   // indexed like ButtonOrder
            public IControllerTemplateAxis[] Axes;        // LT, RT
            public IControllerTemplateAxis StickX, StickY, RStickX, RStickY;
            public string Name;
            public int OwnerIndex = -1;                  // 0 = P1, 1 = P2, -1 = not assigned to a player yet
            public PadBtn Held, Prev;
            public bool Primed;
            public bool RArmed = true;                   // right stick returned to centre since the last flick
            public StickFlick RFlick;                    // flick detected in the last Poll
        }

        // Right-stick flicks (K24): fire past FlickOn along the dominant axis, re-arm only once the stick is back inside FlickOff.
        private const float FlickOn = 0.6f, FlickOff = 0.3f;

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
            RestoreReserved();
            _reserved = false;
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
                    TryAdd(joys[ji], p, pi, seen);
            }
            // A pad that is connected but not assigned to any player we read yet (assignJoysticksToPlayingPlayersOnly: the second pad
            // stays unassigned until P2 joins). Read it too with AllowP2, otherwise only when there is no other pad.
            if ((allowP2 || Handles.Count == 0) && ReInput.controllers.joystickCount > 0)
            {
                var all = ReInput.controllers.Joysticks;
                for (var ji = 0; ji < ReInput.controllers.joystickCount; ji++)
                    TryAdd(all[ji], null, -1, seen);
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

        private static void TryAdd(Joystick joy, RwPlayer owner, int ownerIndex, HashSet<int> seen)
        {
            if (joy == null || !joy.isConnected || !seen.Add(joy.id))
                return;
            try
            {
                var tpl = FindTemplate(joy);
                if (tpl == null)
                {
                    RogueLog.Warn($"[pad] takeover failed device={joy.hardwareName ?? joy.name} player={ownerIndex} reason=no Gamepad template");
                    return;
                }
                var h = new Handle { Joy = joy, JoyId = joy.id, Owner = owner, OwnerIndex = ownerIndex, Name = joy.hardwareName ?? joy.name ?? "?" };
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
                h.RStickX = tpl.GetElement(IdRStickX)?.TryCast<IControllerTemplateAxis>();
                h.RStickY = tpl.GetElement(IdRStickY)?.TryCast<IControllerTemplateAxis>();
                // A stick already pushed when the pad is (re)bound must come back to centre before it can flick.
                h.RArmed = false;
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
                    var mine = PadBtn.None;
                    if (h.Joy.isConnected)
                    {
                        for (var i = 0; i < h.Buttons.Length; i++)
                            if (h.Buttons[i] != null && h.Buttons[i].value)
                                mine |= ButtonOrder[i];
                        if (h.Axes[0] != null && h.Axes[0].value > 0.6f)
                            mine |= PadBtn.LT;
                        if (h.Axes[1] != null && h.Axes[1].value > 0.6f)
                            mine |= PadBtn.RT;
                    }
                    h.Prev = h.Primed ? h.Held : mine;
                    h.Held = mine;
                    h.Primed = true;
                    held |= mine;
                    h.RFlick = StickFlick.None;
                    if (!h.Joy.isConnected)
                    {
                        h.RArmed = false;
                        continue;
                    }
                    var rx = h.RStickX != null ? h.RStickX.value : 0f;
                    var ry = h.RStickY != null ? h.RStickY.value : 0f;
                    if (Mathf.Abs(rx) < FlickOff && Mathf.Abs(ry) < FlickOff)
                        h.RArmed = true;
                    else if (h.RArmed)
                    {
                        // dominant axis only, so a diagonal push never counts as both "sideways" and "down"
                        if (Mathf.Abs(rx) >= Mathf.Abs(ry))
                            h.RFlick = rx <= -FlickOn ? StickFlick.Left : rx >= FlickOn ? StickFlick.Right : StickFlick.None;
                        else if (ry <= -FlickOn)
                            h.RFlick = StickFlick.Down;
                        else if (ry >= FlickOn)
                            h.RFlick = StickFlick.Up;
                        if (h.RFlick != StickFlick.None)
                            h.RArmed = false;
                    }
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

        /// <summary>
        /// Player index (0 = P1, 1 = P2, -1 = a pad no player owns yet) of the first pad on which <paramref name="b"/> went down in
        /// the last <see cref="Poll"/>; false when no pad pressed it.
        /// </summary>
        public static bool PressedOn(PadBtn b, out int playerIndex)
        {
            playerIndex = -1;
            foreach (var h in Handles)
            {
                if ((h.Held & ~h.Prev & b) == 0)
                    continue;
                playerIndex = h.OwnerIndex;
                return true;
            }
            return false;
        }

        /// <summary>
        /// First right-stick flick seen in the last <see cref="Poll"/> and the player index of that pad (0 = P1, 1 = P2, -1 = a pad
        /// no player owns yet). One push gives one flick; the stick must return to centre before the next.
        /// </summary>
        public static StickFlick RightFlick(out int playerIndex)
        {
            playerIndex = -1;
            foreach (var h in Handles)
            {
                if (h.RFlick == StickFlick.None)
                    continue;
                playerIndex = h.OwnerIndex;
                return h.RFlick;
            }
            return StickFlick.None;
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
                BlockMaps(ControllerType.Joystick, ownersOnly: true);
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] SetBlocked(" + on + "): " + ex.Message);
                if (on)
                    Restore();
            }
        }

        private static bool _keyboardBlocked;
        private static bool _mouseBlocked;

        /// <summary>
        /// While the pointer is over the debug panel, mouse maps stay off so a button click does not also command the monarch.
        /// Keyboard maps are left alone.
        /// </summary>
        public static void SetMouseBlocked(bool on)
        {
            try
            {
                if (!ReInput.isReady)
                    return;
                if (on)
                {
                    if (_mouseBlocked)
                        return;
                    BlockMaps(ControllerType.Mouse, ownersOnly: false);
                    _mouseBlocked = true;
                    return;
                }
                if (!_mouseBlocked)
                    return;
                var drop = new List<IntPtr>();
                foreach (var kv in Blocked)
                {
                    try
                    {
                        if (kv.Value != null && kv.Value.controllerType == ControllerType.Mouse)
                        {
                            kv.Value.enabled = true;
                            drop.Add(kv.Key);
                        }
                    }
                    catch (Exception ex) { RogueLog.Warn("[pad] restore mouse map: " + ex.Message); }
                }
                foreach (var k in drop)
                    Blocked.Remove(k);
                _mouseBlocked = false;
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] SetMouseBlocked(" + on + "): " + ex.Message);
            }
        }

        /// <summary>
        /// Gameplay keyboard maps (coin drop, move) while a mod panel is open. Menu maps stay so Esc still works.
        /// Restoring waits until S / Down are up, otherwise a held drop key fires the moment the panel closes.
        /// </summary>
        public static void SetKeyboardBlocked(bool on)
        {
            try
            {
                if (!ReInput.isReady)
                    return;
                if (on)
                {
                    BlockMaps(ControllerType.Keyboard, ownersOnly: false);
                    _keyboardBlocked = true;
                    return;
                }
                if (!_keyboardBlocked)
                    return;
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
                    return;
                RestoreKeyboard();
                _keyboardBlocked = false;
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] SetKeyboardBlocked(" + on + "): " + ex.Message);
            }
        }

        /// <summary>Who can drive the open panel. Also logs a takeover failure for a connected pad we could not read.</summary>
        public static void LogPanelOwners()
        {
            try
            {
                var allow = Plugin.GamepadAllowP2 == null || Plugin.GamepadAllowP2.Value;
                Probe(allow);
                if (ReInput.isReady)
                {
                    var all = ReInput.controllers.Joysticks;
                    for (var i = 0; i < ReInput.controllers.joystickCount; i++)
                    {
                        var joy = all[i];
                        if (joy == null || !joy.isConnected)
                            continue;
                        var known = false;
                        foreach (var h in Handles)
                            if (h.JoyId == joy.id)
                                known = true;
                        if (known)
                            continue;
                        RogueLog.Warn($"[pad] takeover failed device={joy.hardwareName ?? joy.name} player=-1 reason=not bound (no Gamepad template or probe skipped it)");
                    }
                }
                var slots = new string[2];
                foreach (var h in Handles)
                {
                    var slot = h.OwnerIndex >= 0 && h.OwnerIndex < 2 ? h.OwnerIndex : -1;
                    if (slot < 0)
                    {
                        for (var i = 0; i < 2; i++)
                            if (slots[i] == null)
                            {
                                slot = i;
                                break;
                            }
                    }
                    if (slot >= 0 && slots[slot] == null)
                        slots[slot] = h.Name;
                }
                var parts = new List<string>();
                for (var i = 0; i < 2; i++)
                    if (slots[i] != null)
                        parts.Add($"P{i + 1}:{slots[i]}");
                if (parts.Count == 0)
                    parts.Add("P1:keyboard");
                RogueLog.Info("[pad] panel input owners=[" + string.Join(", ", parts) + "]");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] LogPanelOwners: " + ex.Message);
            }
        }

        private static void BlockMaps(ControllerType type, bool ownersOnly)
        {
            _tmp ??= new Il2CppSystem.Collections.Generic.List<ControllerMap>();
            if (ownersOnly)
            {
                foreach (var owner in Owners)
                    BlockPlayer(owner, type);
                return;
            }
            if (!ReInput.isReady)
                return;
            var players = ReInput.players.AllPlayers;
            for (var pi = 0; pi < ReInput.players.allPlayerCount; pi++)
            {
                var p = players[pi];
                if (p != null && p.id < 1000000 && p.name != "System")
                    BlockPlayer(p, type);
            }
        }

        private static void BlockPlayer(RwPlayer owner, ControllerType type)
        {
            _tmp.Clear();
            owner.controllers.maps.GetAllMaps(type, _tmp);
            for (var i = 0; i < _tmp.Count; i++)
            {
                var m = _tmp[i];
                if (m == null || IsGameOwnedCategory(m.categoryId) || !m.enabled)
                    continue;
                Blocked[m.Pointer] = m;
                m.enabled = false;
            }
        }

        private static void RestoreKeyboard()
        {
            var drop = new List<IntPtr>();
            foreach (var kv in Blocked)
            {
                try
                {
                    if (kv.Value != null && kv.Value.controllerType == ControllerType.Keyboard)
                    {
                        kv.Value.enabled = true;
                        drop.Add(kv.Key);
                    }
                }
                catch (Exception ex) { RogueLog.Warn("[pad] restore keyboard map: " + ex.Message); }
            }
            foreach (var k in drop)
                Blocked.Remove(k);
        }

        private static void Restore()
        {
            var drop = new List<IntPtr>();
            foreach (var kv in Blocked)
            {
                try
                {
                    // Keyboard maps wait until the drop keys are up (SetKeyboardBlocked).
                    if (kv.Value != null && kv.Value.controllerType == ControllerType.Keyboard)
                        continue;
                    if (kv.Value != null)
                        kv.Value.enabled = true;
                    drop.Add(kv.Key);
                }
                catch (Exception ex) { RogueLog.Warn("[pad] restore map: " + ex.Message); }
            }
            foreach (var k in drop)
                Blocked.Remove(k);
        }

        // ───────────── reserving the right stick (K24: backpack while the game keeps the pad) ─────────────

        /// <summary>Right-stick bindings the mod switched off (they were on); only these are switched back on.</summary>
        private static readonly Dictionary<IntPtr, ActionElementMap> Unbound = new();
        private static bool _reserved;

        public static bool RightStickReserved => _reserved;

        /// <summary>
        /// Takes the right stick away from the game without touching anything else: every enabled binding of its two physical axes in the
        /// owners' Joystick maps (except the game's Menu categories) is switched off, so the left stick / D-pad keep moving the monarch
        /// and every button keeps working. false gives it back. No-op unless the state changed or <paramref name="refresh"/>
        /// (watchdog for maps the game reloaded or pads that got assigned meanwhile).
        /// </summary>
        public static void SetRightStickReserved(bool on, bool refresh = false)
        {
            if (on == _reserved && !refresh)
                return;
            RestoreReserved();
            _reserved = on;
            if (!on)
                return;
            try
            {
                _tmp ??= new Il2CppSystem.Collections.Generic.List<ControllerMap>();
                foreach (var h in Handles)
                {
                    if (h.Owner == null || !h.Joy.isConnected)
                        continue;
                    var ids = new HashSet<int>();
                    AddHardwareIds(h.RStickX, ids);
                    AddHardwareIds(h.RStickY, ids);
                    if (ids.Count == 0)
                        continue;
                    _tmp.Clear();
                    h.Owner.controllers.maps.GetAllMaps(ControllerType.Joystick, _tmp);
                    for (var mi = 0; mi < _tmp.Count; mi++)
                    {
                        var m = _tmp[mi];
                        if (m == null || m.controllerId != h.JoyId || IsGameOwnedCategory(m.categoryId))
                            continue;
                        var aems = m.GetElementMaps(false);
                        for (var ai = 0; aems != null && ai < aems.Length; ai++)
                        {
                            var a = aems[ai];
                            if (a == null || !a.enabled || !ids.Contains(a.elementIdentifierId))
                                continue;
                            Unbound[a.Pointer] = a;
                            a.enabled = false;
                        }
                    }
                }
                if (!refresh)
                    RogueLog.Info($"[pad] right stick reserved for the backpack: {Unbound.Count} game binding(s) switched off");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[pad] SetRightStickReserved: " + ex.Message);
                RestoreReserved();
            }
        }

        private static void RestoreReserved()
        {
            foreach (var a in Unbound.Values)
            {
                try { a.enabled = true; }
                catch { }
            }
            Unbound.Clear();
        }

        /// <summary>Element identifier ids of the physical axis (or split half-axes) behind a template axis.</summary>
        private static void AddHardwareIds(IControllerTemplateAxis axis, HashSet<int> ids)
        {
            try
            {
                var s = axis?.source;
                if (s == null)
                    return;
                foreach (var t in new[] { s.fullTarget, s.positiveTarget, s.negativeTarget })
                    if (t != null && t.hasTarget)
                        ids.Add(t.elementIdentifierId);
            }
            catch { }
        }

        /// <summary>
        /// Debug: the game's actual pad bindings per owner and category, "Default(on): A→Submit+Pay; LB→ActivateRulerAbility; …".
        /// Lets the K23 "which buttons does the game use" table be checked in game.
        /// </summary>
        public static string DescribeBindings()
        {
            try
            {
                _tmp ??= new Il2CppSystem.Collections.Generic.List<ControllerMap>();
                var sb = new StringBuilder();
                foreach (var h in Handles)
                {
                    if (h.Owner == null)
                        continue;
                    sb.Append($"\n  {h.Owner.name} / {h.Name}:");
                    _tmp.Clear();
                    h.Owner.controllers.maps.GetAllMaps(ControllerType.Joystick, _tmp);
                    for (var mi = 0; mi < _tmp.Count; mi++)
                    {
                        var m = _tmp[mi];
                        if (m == null || m.controllerId != h.JoyId)
                            continue;
                        string cat;
                        try { cat = ReInput.mapping.GetMapCategory(m.categoryId)?.name ?? m.categoryId.ToString(); }
                        catch { cat = m.categoryId.ToString(); }
                        var byElement = new SortedDictionary<string, List<string>>();
                        var aems = m.GetElementMaps(false);
                        for (var ai = 0; aems != null && ai < aems.Length; ai++)
                        {
                            var a = aems[ai];
                            if (a == null)
                                continue;
                            string action;
                            try { action = ReInput.mapping.GetAction(a.actionId)?.name ?? a.actionId.ToString(); }
                            catch { action = a.actionId.ToString(); }
                            var el = a.elementIdentifierName ?? a.elementIdentifierId.ToString();
                            if (!byElement.TryGetValue(el, out var list))
                                byElement[el] = list = new List<string>();
                            list.Add(a.enabled ? action : action + "(off)");
                        }
                        sb.Append($"\n    {cat}({(m.enabled ? "on" : "off")}): ");
                        foreach (var kv in byElement)
                            sb.Append($"{kv.Key}→{string.Join("+", kv.Value)}; ");
                    }
                }
                return sb.Length > 0 ? sb.ToString() : "no owned pad";
            }
            catch (Exception ex) { return "bindings: " + ex.Message; }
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
