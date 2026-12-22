using System.Collections.Generic;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>本局摧毁过的传送门。普通门、灯塔门、尽头洞穴/悬崖门都记。同一座门只记一次。</summary>
    internal static class PortalTally
    {
        public const float SpeedPerPortal = 0.05f;
        public const float SpeedCap = 0.50f;
        private const float RestoreGraceSeconds = 8f;

        public static int Count => RunManager.HasRun && RunManager.Run?.DestroyedPortals != null
            ? RunManager.Run.DestroyedPortals.Count
            : 0;

        public static float AttackSpeedBonus
        {
            get
            {
                if (!RunManager.HasRun || RunManager.Stats == null || !RunManager.Stats.PortalAttackSpeed)
                    return 0f;
                return Mathf.Min(SpeedCap, SpeedPerPortal * Count);
            }
        }

        public static void Note(GameObject go, string kind, bool ignoreGrace = false)
        {
            if (go == null || !RunManager.HasRun || RunManager.Run == null)
                return;
            if (!ignoreGrace && Time.timeSinceLevelLoad < RestoreGraceSeconds)
            {
                RogueLog.Info($"[portal] ignored {go.name} ({kind}): {Time.timeSinceLevelLoad:F1}s after level load");
                return;
            }
            var run = RunManager.Run;
            run.DestroyedPortals ??= new HashSet<string>();
            var key = Key(go);
            if (!run.DestroyedPortals.Add(key))
            {
                RogueLog.Info($"[portal] already counted {key}");
                return;
            }
            RunManager.MarkDirty();
            var bonus = RunManager.Stats != null && RunManager.Stats.PortalAttackSpeed
                ? AttackSpeedBonus
                : 0f;
            RogueLog.Info($"[portal] destroyed {kind} key={key} count={run.DestroyedPortals.Count} dynastyAtkspd +{bonus * 100f:0}%");
            if (RunManager.Stats != null && RunManager.Stats.PortalAttackSpeed)
                StatApplier.ForceNextTick();
        }

        public static string Key(GameObject go)
        {
            var land = GameAccess.CurrentLand;
            var x = Mathf.RoundToInt(go.transform.position.x);
            var name = go.name ?? "portal";
            return land + ":" + name + ":" + x;
        }
    }
}
