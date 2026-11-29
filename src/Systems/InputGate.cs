using KingdomRogue.Core;
using KingdomRogue.Run;
using KingdomRogue.UI;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// While any mod panel is open, the vanilla keyboard, mouse and both gamepads do not reach the game.
    /// Unity's own input (the panel) still works. The cursor is shown and restored afterwards.
    /// </summary>
    internal static class InputGate
    {
        private static bool _held;
        private static bool _hadCursor;
        private static bool _cursorVisible;
        private static CursorLockMode _lock;
        private static bool _logged;

        public static bool Held => _held;

        public static void Sync(bool panel)
        {
            if (panel)
            {
                if (!_held)
                {
                    _hadCursor = true;
                    _cursorVisible = Cursor.visible;
                    _lock = Cursor.lockState;
                    _logged = false;
                    _held = true;
                }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                try
                {
                    PadDevice.Probe(true);
                    PadDevice.SetBlocked(true);
                    PadDevice.SetKeyboardBlocked(true);
                }
                catch (System.Exception ex) { RogueLog.Debug("InputGate block: " + ex.Message); }
                if (!_logged)
                {
                    _logged = true;
                    RogueLog.Info("[pad] panel input owners=[" + PadDevice.FormatOwners() + "]");
                    PadDevice.LogUncaptured();
                }
                return;
            }
            if (!_held)
                return;
            _held = false;
            _logged = false;
            try { PadDevice.SetKeyboardBlocked(false); }
            catch (System.Exception ex) { RogueLog.Debug("InputGate unblock keys: " + ex.Message); }
            if (!GamepadInput.Active)
            {
                try { PadDevice.SetBlocked(false); }
                catch (System.Exception ex) { RogueLog.Debug("InputGate unblock pad: " + ex.Message); }
            }
            if (_hadCursor)
            {
                Cursor.visible = _cursorVisible;
                Cursor.lockState = _lock;
            }
        }
    }
}
