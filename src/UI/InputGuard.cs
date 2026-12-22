using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.UI
{
    /// <summary>
    /// While a mod panel wants the game paused, purse coins must not fall out (keyboard or pad).
    /// The cursor is shown so the cards can be clicked, and hidden again afterwards.
    /// </summary>
    internal static class InputGuard
    {
        private static bool _cursorOn;
        private static bool _cursorWas;
        private static CursorLockMode _lockWas;

        public static void Patch(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(Wallet), "DropCurrency");
            if (m == null)
                RogueLog.Warn("[input] Wallet.DropCurrency not found; panel coin-drop block is keyboard-map only");
            else
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(InputGuard), nameof(Drop_Prefix)));
        }

        private static bool Drop_Prefix()
        {
            if (RunManager.WantsPause || DebugPanel.PointerOver)
                return false;
            return true;
        }

        public static void SyncCursor(bool pause)
        {
            if (pause && !_cursorOn)
            {
                _cursorWas = Cursor.visible;
                _lockWas = Cursor.lockState;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                _cursorOn = true;
                PadDevice.LogPanelOwners();
            }
            else if (!pause && _cursorOn)
            {
                Cursor.visible = _cursorWas;
                Cursor.lockState = _lockWas;
                _cursorOn = false;
            }
            PadDevice.SetKeyboardBlocked(pause);
        }
    }
}
