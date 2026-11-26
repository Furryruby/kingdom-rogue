using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Harvest school (v4): 流民归心 gathers the vagrants at the town gate.</summary>
    internal static class HarvestEffects
    {
        /// <summary>Vagrants pulled out of their camps at the same time. The camps refill behind them, so this bounds the total.</summary>
        public const int RallyCap = 12;
        private const float ScanInterval = 2f;
        private const float GateInset = 2f;
        private const float DefaultHalfWidth = 8f;

        private static float _nextScan;
        /// <summary>Mover pointer of a rallied vagrant -> (gate goal x, side: -1 left of the castle, +1 right).</summary>
        private static readonly Dictionary<IntPtr, (float Goal, float Side)> RallyGoals = new();
        /// <summary>Vagrants already taken off their camp's list (the camp then spawns a replacement).</summary>
        private static readonly HashSet<IntPtr> Detached = new();

        public static void Patch(Harmony harmony)
        {
            var redirect = new HarmonyMethod(typeof(HarvestEffects), nameof(SetGoal_Prefix));
            Try("Mover.SetGoal(x)", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) }), prefix: redirect));
            Try("Mover.SetGoalNoHaglet", () => harmony.Patch(AccessTools.Method(typeof(Mover), nameof(Mover.SetGoalNoHaglet)), prefix: redirect));
        }

        private static void Try(string what, Action patch)
        {
            try { patch(); }
            catch (Exception ex) { RogueLog.Warn($"HarvestEffects: patch {what} failed: {ex.Message}"); }
        }

        public static void Tick()
        {
            if (!GameAccess.IsPlaying || Time.time < _nextScan)
                return;
            _nextScan = Time.time + ScanInterval;
            if (!RunManager.HasRun || !RunManager.Stats.BeggarRally || !GameAccess.HasAuthority)
            {
                RallyGoals.Clear();
                Detached.Clear();
                return;
            }
            try { Rally(); }
            catch (Exception ex) { RogueLog.Debug("HarvestEffects.Rally: " + ex.Message); }
        }

        // ───────────── 流民归心 ─────────────

        private static void Rally()
        {
            var castle = GameAccess.Kingdom?.castle;
            if (castle == null)
            {
                RallyGoals.Clear();
                return;
            }
            var cx = castle.transform.position.x;
            float left = cx - DefaultHalfWidth, right = cx + DefaultHalfWidth;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                var d = w != null ? w._damageable : null;
                if (d == null || d.isDead)
                    continue;
                var x = w.transform.position.x;
                left = Mathf.Min(left, x);
                right = Mathf.Max(right, x);
            }

            RallyGoals.Clear();
            var seen = new HashSet<IntPtr>();
            foreach (var b in GameAccess.FindAll<Beggar>())
            {
                if (b == null || b._mover == null)
                    continue;
                bool inert;
                try { inert = b.IsInert(); }
                catch { inert = false; }
                if (inert)
                    continue;
                var ptr = b.Pointer;
                if (!Detached.Contains(ptr))
                {
                    if (Detached.Count >= RallyCap)
                        continue;
                    DetachFromCamp(b);
                    Detached.Add(ptr);
                }
                seen.Add(ptr);

                var bx = b.transform.position.x;
                var side = bx < cx ? -1f : 1f;
                var goal = (side < 0f ? left : right) - side * GateInset;
                var mover = b._mover;
                RallyGoals[mover.Pointer] = (goal, side);
                // Only vagrants still outside the gate are pulled in; the ones already waiting keep their vanilla idling.
                if (side * (bx - goal) > 4f && (!mover.movingToGoal || side * (mover.GetGoal().x - goal) > 1f))
                    mover.SetGoalNoHaglet(goal, b.runSpeed);
            }
            Detached.RemoveWhere(p => !seen.Contains(p));
        }

        private static void DetachFromCamp(Beggar b)
        {
            var camp = b.camp;
            if (camp == null)
                return;
            try { camp.RemoveBeggar(b); }
            catch (Exception ex) { RogueLog.Debug("BeggarCamp.RemoveBeggar: " + ex.Message); }
            // The vagrant's own routine still anchors on its camp; outward goals are redirected in SetGoal_Prefix.
            if (b.camp == null)
                b.camp = camp;
            var left = camp._beggars != null ? camp._beggars.Count : -1;
            RogueLog.Info($"[rally] beggar {b.name} left camp {camp.name}@{camp.transform.position.x:0} (camp now {left}/{camp.maxBeggars}, rallied {Detached.Count + 1}/{RallyCap})");
        }

        /// <summary>A rallied vagrant never walks back out past its gate: such goals are moved just inside the gate.</summary>
        private static void SetGoal_Prefix(Mover __instance, ref float __0)
        {
            if (RallyGoals.Count == 0 || __instance == null)
                return;
            try
            {
                if (!RallyGoals.TryGetValue(__instance.Pointer, out var g))
                    return;
                if (g.Side * (__0 - g.Goal) > 1f)
                    __0 = g.Goal - g.Side * UnityEngine.Random.Range(0f, 3f);
            }
            catch { }
        }
    }
}
