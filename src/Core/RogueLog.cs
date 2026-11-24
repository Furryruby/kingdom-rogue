using BepInEx.Logging;

namespace KingdomRogue.Core
{
    internal static class RogueLog
    {
        private static ManualLogSource _log;
        public static bool Verbose;

        public static void Init(ManualLogSource log) => _log = log;
        public static void Info(string msg) => _log?.LogInfo(msg);
        public static void Warn(string msg) => _log?.LogWarning(msg);
        public static void Error(string msg) => _log?.LogError(msg);

        public static void Debug(string msg)
        {
            if (Verbose)
                _log?.LogInfo("[dbg] " + msg);
        }
    }
}
