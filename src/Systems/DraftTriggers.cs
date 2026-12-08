using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// J7: the draft that used to come from "any portal destroyed" now only comes from the end-of-map cliff portal / cave
    /// (research: docs/调研/v3调研_抽卡时机.md). In the game the cave IS the cliff portal: <c>CliffPortalState</c> (state machine) +
    /// <c>Portal</c> with <c>type == Cliff</c> + <c>BombablePortal</c>/<c>UnreachableCavePortal</c> on the same object. It is destroyed either
    /// by damage (Damageable death → DamageHooks) or by the bomb sequence (<c>CliffPortalState.ChangeState</c> → <c>Portal.SetDestroyed</c>).
    /// Each cliff structure pays at most once (instance pointer), whichever route fires first.
    /// </summary>
    internal static class DraftTriggers
    {
        private static readonly HashSet<long> Paid = new();
        private static int _paidLand = int.MinValue;
        /// <summary>Destroyed portals are restored with SetDestroyed while a level loads: ignore events this soon after a level load.</summary>
        private const float RestoreGraceSeconds = 8f;

        public static void Patch(Harmony harmony)
        {
            var destroyed = AccessTools.Method(typeof(Portal), nameof(Portal.SetDestroyed));
            if (destroyed != null)
                harmony.Patch(destroyed, postfix: new HarmonyMethod(typeof(DraftTriggers), nameof(SetDestroyed_Postfix)));
            else
                RogueLog.Warn("Portal.SetDestroyed not found — bombed caves give no draft");
            var cave = AccessTools.Method(typeof(CliffPortalState), nameof(CliffPortalState.DestroyCave));
            if (cave != null)
                harmony.Patch(cave, postfix: new HarmonyMethod(typeof(DraftTriggers), nameof(DestroyCave_Postfix)));
            else
                RogueLog.Warn("CliffPortalState.DestroyCave not found — debug cave destruction gives no draft");
        }

        /// <summary>Called by DamageHooks when a portal-like object died from damage.</summary>
        public static void OnPortalKilled(GameObject go, bool ignoreGrace = false)
        {
            if (go == null)
                return;
            if (IsCliffStructure(go))
                Award(go, "摧毁了尽头的特殊传送门", "damage", ignoreGrace);
            else if (IsLighthousePortal(go))
                Award(go, "摧毁了掉灯塔的传送门", "lighthouse", ignoreGrace);
            else
                RogueLog.Info($"Portal destroyed: {go.name} (ordinary portal, no draft)");
        }

        /// <summary>海滩上还没灯塔的那座门。摧毁后灯塔才会落下，以前被当成普通门，不给抽卡。</summary>
        public static bool IsLighthousePortal(GameObject go)
        {
            if (go == null)
                return false;
            var name = go.name ?? "";
            if (name.IndexOf("NoLighthouse", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("BeachPortal", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            try
            {
                var portal = go.GetComponent<Portal>();
                if (portal != null && portal.type == Portal.Type.Dock)
                    return true;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("IsLighthousePortal: " + ex.Message);
            }
            if (name.IndexOf("Lighthouse", StringComparison.OrdinalIgnoreCase) >= 0 && go.GetComponent<Portal>() != null)
                return true;
            var root = go.transform.root != null ? go.transform.root.gameObject.name : "";
            return root.IndexOf("NoLighthouse", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>列出这座岛上的传送门，标出哪些算掉灯塔、哪些算尽头。</summary>
        public static void DebugListPortals()
        {
            var n = 0;
            foreach (var portal in GameAccess.FindAll<Portal>(true))
            {
                if (portal == null)
                    continue;
                n++;
                var go = portal.gameObject;
                RogueLog.Info($"[draft] portal {go.name} type={portal.type} cliff={IsCliffStructure(go)} lighthouse={IsLighthousePortal(go)}");
            }
            RogueLog.Info($"[draft] portals listed={n}");
            if (!RunManager.HasRun)
                return;
            var before = RunManager.Run.PendingDrafts;
            GameObject dock = null;
            foreach (var portal in GameAccess.FindAll<Portal>(true))
            {
                if (portal != null && IsLighthousePortal(portal.gameObject))
                {
                    dock = portal.gameObject;
                    break;
                }
            }
            if (dock == null)
            {
                RogueLog.Info("[draft] lighthouse test found none");
                return;
            }
            OnPortalKilled(dock, ignoreGrace: true);
            var gained = RunManager.Run.PendingDrafts - before;
            RunManager.Run.PendingDrafts = before;
            RogueLog.Info($"[draft] lighthouse test {dock.name} drafts +{gained} expect=1 restored");
        }

        /// <summary>True for the end-of-map cliff portal / cave (also the skull boss variant).</summary>
        public static bool IsCliffStructure(GameObject go)
        {
            if (go == null)
                return false;
            try
            {
                if (go.GetComponent<CliffPortalState>() != null || go.GetComponent<BombablePortal>() != null || go.GetComponent<UnreachableCavePortal>() != null)
                    return true;
                var portal = go.GetComponent<Portal>();
                return portal != null && portal.type == Portal.Type.Cliff;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("IsCliffStructure: " + ex.Message);
                return false;
            }
        }

        private static void SetDestroyed_Postfix(Portal __instance, bool __0)
        {
            try
            {
                if (__instance == null || !RunManager.HasRun)
                    return;
                var go = __instance.gameObject;
                if (IsCliffStructure(go))
                    Award(go, "炸毁了山洞（尽头传送门）", $"SetDestroyed force={__0}");
                else if (IsLighthousePortal(go))
                    Award(go, "摧毁了掉灯塔的传送门", $"SetDestroyed force={__0}");
            }
            catch (Exception ex) { RogueLog.Debug("SetDestroyed_Postfix: " + ex.Message); }
        }

        private static void DestroyCave_Postfix(CliffPortalState __instance)
        {
            try
            {
                if (__instance == null || !RunManager.HasRun)
                    return;
                Award(__instance.gameObject, "炸毁了山洞（尽头传送门）", "DestroyCave");
            }
            catch (Exception ex) { RogueLog.Debug("DestroyCave_Postfix: " + ex.Message); }
        }

        private static void Award(GameObject go, string what, string via, bool ignoreGrace = false)
        {
            if (!RunManager.HasRun)
                return;
            var land = GameAccess.CurrentLand;
            if (land != _paidLand)
            {
                Paid.Clear();
                _paidLand = land;
            }
            if (!ignoreGrace && Time.timeSinceLevelLoad < RestoreGraceSeconds)
            {
                RogueLog.Info($"[draft] ignored {go.name} ({via}): {Time.timeSinceLevelLoad:F1}s after level load (restoring a destroyed portal)");
                return;
            }
            // One payout per cliff structure: the portal object and its cave share a root.
            var key = (go.transform.root != null ? go.transform.root.gameObject : go).GetInstanceID();
            var cliffState = go.GetComponent<CliffPortalState>();
            long id = cliffState != null ? cliffState.GetInstanceID() : key;
            // 没有悬崖状态机时 id 和 key 是同一个数。不能加两次，否则第一次也会被当成已经发过。
            if (Paid.Contains(id) || (key != id && Paid.Contains(key)))
            {
                RogueLog.Info($"[draft] already paid for {go.name} ({via})");
                return;
            }
            Paid.Add(id);
            if (key != id)
                Paid.Add(key);
            RogueLog.Info($"[draft] cliff structure destroyed: {go.name} via {via}");
            RunManager.OnSpecialPortalDestroyed(what);
            CalmAfterCave(go);
        }

        /// <summary>巢穴自己的紧张曲子在 <see cref="CliffPortalState.playingMusic"/>。炸掉后淡出它，改播玩家平时的曲子。</summary>
        private static void CalmAfterCave(GameObject go)
        {
            try
            {
                var cliff = go != null ? go.GetComponent<CliffPortalState>() : null;
                var cave = cliff != null ? cliff.playerMusicEmitter : null;
                var playing = cliff != null ? cliff.playingMusic : null;
                var audio = GameAccess.Mgr?.audioManager;
                var current = audio != null ? audio._currentEmitter : null;
                var queued = audio != null ? audio._queuedTrack : null;
                RogueLog.Info($"[music] before cave={TrackName(cave)} playing={TrackName(playing)} current={TrackName(current)} queued={TrackName(queued)}");
                FadeIfPlaying(playing, "playing");
                FadeIfPlaying(cave, "cave");
                try { audio?.FadeCurrentTrack(); }
                catch (Exception ex) { RogueLog.Warn("[music] fade current: " + ex.Message); }
                var calm = queued != null && queued != cave && queued != playing ? queued : DayTrack(cave, playing);
                if (calm != null && audio != null)
                {
                    try { audio.PlayTrack(calm, 1.5f); }
                    catch (Exception ex) { RogueLog.Warn("[music] play calm: " + ex.Message); }
                }
                var after = audio != null ? audio._currentEmitter : null;
                RogueLog.Info($"[music] after current={TrackName(after)} calm={TrackName(calm)}");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[music] after cave failed: " + ex.Message);
            }
        }

        private static string TrackName(AudioEmitter emitter)
        {
            if (emitter == null)
                return "none";
            return emitter.gameObject.name;
        }

        private static bool IsPlaying(AudioEmitter emitter)
        {
            try { return emitter != null && emitter.IsPlaying; }
            catch { return false; }
        }

        /// <summary>对已经炸掉的悬崖再走一次换曲，不再炸第二次。</summary>
        public static void DebugDestroyCave()
        {
            CliffPortalState best = null;
            foreach (var cliff in GameAccess.FindAll<CliffPortalState>(true))
            {
                if (cliff != null)
                    best = cliff;
            }
            if (best == null)
            {
                RogueLog.Info("[music] no cliff portal");
                return;
            }
            var audio = GameAccess.Mgr?.audioManager;
            if (best.playerMusicEmitter != null && audio != null)
            {
                try { audio.PlayTrack(best.playerMusicEmitter, 0.1f); }
                catch (Exception ex) { RogueLog.Warn("[music] play cave: " + ex.Message); }
            }
            CalmAfterCave(best.gameObject);
        }

        private static void FadeIfPlaying(AudioEmitter emitter, string label)
        {
            try
            {
                if (!IsPlaying(emitter))
                {
                    RogueLog.Info("[music] skip fade " + label);
                    return;
                }
                emitter.FadeOut(1.5f);
                RogueLog.Info("[music] faded " + label);
            }
            catch (Exception ex) { RogueLog.Warn("[music] fade " + label + ": " + ex.Message); }
        }

        private static AudioEmitter DayTrack(AudioEmitter cave, AudioEmitter playing)
        {
            Holder holder = null;
            foreach (var candidate in GameAccess.FindAll<Holder>(true))
            {
                if (candidate != null)
                {
                    holder = candidate;
                    break;
                }
            }
            if (holder?.music == null)
            {
                RogueLog.Info("[music] no music catalog");
                return null;
            }
            AudioEmitter calm = null;
            var names = "";
            var listed = 0;
            foreach (var emitter in holder.music)
            {
                if (emitter == null || emitter == cave || emitter == playing)
                    continue;
                var name = emitter.gameObject.name;
                if (listed < 24)
                {
                    names += name + " ";
                    listed++;
                }
                if (name.IndexOf("Cave", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Battle", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (calm == null)
                    calm = emitter;
                if (name.IndexOf("Day", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Peace", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Explore", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    calm = emitter;
                    break;
                }
            }
            RogueLog.Info($"[music] catalog {names.Trim()} pick={TrackName(calm)}");
            return calm;
        }

        public static void Reset()
        {
            Paid.Clear();
            _paidLand = int.MinValue;
        }
    }
}
