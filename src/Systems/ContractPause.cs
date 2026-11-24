using System;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Freezes the game (Time.timeScale = 0 plus the game's own audio pause) while a demon contract or the legacy shop
    /// is on screen (<see cref="RunManager.WantsPause"/>; log lines still say "Contract pause").
    /// <see cref="Sync"/> is called every frame by the driver — also when the mod is switched off — and is the only
    /// code that touches timeScale, so every path ends with the original value restored.
    /// </summary>
    internal static class ContractPause
    {
        private static bool _paused;   // we currently hold the pause
        private static bool _orphan;   // the game left Playing (menu/loading/loss) while we held it; restore once back
        private static bool _audioPaused;
        private static float _saved = 1f;

        public static bool Active => _paused;

        /// <param name="want">A contract is open and the mod is on.</param>
        public static void Sync(bool want)
        {
            var playing = GameAccess.IsPlaying;
            if (want && playing)
            {
                var now = Time.timeScale;
                if (now > 0.001f)
                    _saved = now;
                else if (!_paused && !_orphan)
                    _saved = 1f;   // somebody else had it at 0: fall back to normal speed when we are done
                _orphan = false;
                if (!_paused || now > 0.001f)
                {
                    Time.timeScale = 0f;
                    if (!_paused)
                        RogueLog.Info($"Contract pause: timeScale {_saved:0.##} -> 0");
                }
                if (!_audioPaused)
                {
                    SetAudio(true);
                    _audioPaused = true;
                }
                _paused = true;
                return;
            }

            if (_paused)
            {
                _paused = false;
                if (playing)
                    Restore("contract resolved");
                else
                    _orphan = true;   // menu/loading owns the clock right now; do not fight it
                return;
            }

            if (_orphan && playing)
            {
                _orphan = false;
                Restore("back in play");
            }
        }

        /// <summary>Unconditional release for shutdown paths (mod unloaded, driver destroyed).</summary>
        public static void ForceRelease()
        {
            if (!_paused && !_orphan && !_audioPaused)
                return;
            _paused = false;
            _orphan = false;
            Restore("force release");
        }

        private static void Restore(string why)
        {
            var scale = _saved > 0.001f ? _saved : 1f;
            if (Time.timeScale < 0.001f)
                Time.timeScale = scale;
            if (_audioPaused)
            {
                SetAudio(false);
                _audioPaused = false;
            }
            RogueLog.Info($"Contract pause released ({why}): timeScale={Time.timeScale:0.##}");
        }

        private static void SetAudio(bool pause)
        {
            try
            {
                var audio = GameAccess.Mgr?.audioManager;
                if (audio == null)
                    return;
                if (pause)
                    audio.Pause();
                else
                    audio.Resume();
            }
            catch (Exception ex) { RogueLog.Debug("ContractPause audio: " + ex.Message); }
        }
    }
}
