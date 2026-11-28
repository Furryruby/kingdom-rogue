using System;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// The run file is keyed by challenge + campaign slot, so a slot that is deleted, restarted or started anew in the save menu
    /// must drop its run here; otherwise the next game in that slot inherits the old cards, negatives and growth days.
    /// </summary>
    internal static class SaveSlotHooks
    {
        public static void Patch(Harmony harmony)
        {
            Hook(harmony, AccessTools.Method(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync)), nameof(Delete_Prefix), "GlobalSaveData.TryDeleteCampaignAsync");
            Hook(harmony, AccessTools.Method(typeof(global::UI.SaveSlotsMenu), nameof(global::UI.SaveSlotsMenu.StartNewCampaign)), nameof(StartNew_Prefix), "SaveSlotsMenu.StartNewCampaign");
            Hook(harmony, AccessTools.Method(typeof(global::UI.SaveSlotsMenu), nameof(global::UI.SaveSlotsMenu.RestartCampaign)), nameof(Restart_Prefix), "SaveSlotsMenu.RestartCampaign");
        }

        private static void Hook(Harmony harmony, System.Reflection.MethodInfo m, string patch, string label)
        {
            if (m == null)
            {
                RogueLog.Warn($"{label} not found — save-slot reset hook missing (the in-game stale-run check still applies)");
                return;
            }
            harmony.Patch(m, prefix: new HarmonyMethod(typeof(SaveSlotHooks), patch));
        }

        private static void Delete_Prefix(int __0) => Forget(__0, "save slot deleted", true);

        private static void StartNew_Prefix(int __0) => Forget(__0, "new game in save slot");

        private static void Restart_Prefix(int __0) => Forget(__0, "save slot restarted");

        private static void Forget(int campaignIndex, string why, bool slotsShiftUp = false)
        {
            try { RunManager.ForgetCampaignSlot(campaignIndex, why, slotsShiftUp); }
            catch (Exception ex) { RogueLog.Error($"ForgetCampaignSlot({campaignIndex}): {ex}"); }
        }
    }
}
