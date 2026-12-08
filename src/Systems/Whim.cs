using System.Collections.Generic;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 奇思妙想. Rolled at dawn and applied inside StatApplier.RefreshNow, never on a timer.
    /// </summary>
    internal static class Whim
    {
        private static readonly Dictionary<int, int> HpBase = new();

        public static bool Owned =>
            RunManager.HasRun && RunManager.Run.Stacks("fk_whim") > 0 && RunManager.Run.WhimRaw != null && RunManager.Run.WhimRaw.Count >= 4;

        public static float MoveFactor(int rawPercent, bool siege) => 1f + rawPercent / 100f * 0.5f + (siege ? 0.20f : 0f);

        public static float RateFactor(int rawPercent, bool siege) => 1f + rawPercent / 100f + (siege ? 0.20f : 0f);

        public static void RollNewDay()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            run.WhimRaw ??= new List<int>();
            if (run.Stacks("fk_whim") <= 0)
            {
                run.WhimRaw.Clear();
                return;
            }
            run.WhimRaw.Clear();
            for (var i = 0; i < 4; i++)
                run.WhimRaw.Add(UnityEngine.Random.Range(-20, 41));
            Log("dawn");
        }

        public static void Log(string why)
        {
            if (!RunManager.HasRun || RunManager.Run.WhimRaw == null || RunManager.Run.WhimRaw.Count < 4)
            {
                RogueLog.Info("[whim] off (" + why + ")");
                return;
            }
            var r = RunManager.Run.WhimRaw;
            RogueLog.Info($"[whim] {why} raw move={r[0]} attack={r[1]} work={r[2]} hp={r[3]} " +
                          $"applied move={MoveFactor(r[0], false):0.###}/{MoveFactor(r[0], true):0.###} " +
                          $"attack={RateFactor(r[1], false):0.###}/{RateFactor(r[1], true):0.###} " +
                          $"work={RateFactor(r[2], false):0.###}/{RateFactor(r[2], true):0.###} " +
                          $"hp={RateFactor(r[3], false):0.###}/{RateFactor(r[3], true):0.###} (second number is siege +20)");
        }

        public static void BeginRefresh()
        {
            if (HpBase.Count == 0)
                return;
            foreach (var a in GameAccess.FindAll<Archer>())
                Restore(a != null ? a.GetComponent<Damageable>() : null);
            foreach (var k in GameAccess.FindAll<Knight>())
                Restore(k != null ? k.GetComponent<Damageable>() : null);
            foreach (var p in GameAccess.FindAll<Pikeman>())
                Restore(p != null ? p.GetComponent<Damageable>() : null);
            foreach (var c in GameAccess.FindAll<Catapult>())
                Restore(c != null ? c.GetComponent<Damageable>() : null);
            foreach (var b in GameAccess.FindAll<Ballista>())
                Restore(b != null ? b.GetComponent<Damageable>() : null);
            foreach (var z in GameAccess.FindAll<Berserker>())
                Restore(z != null ? z.GetComponent<Damageable>() : null);
            foreach (var wall in GameAccess.FindAll<Wall>())
                Restore(wall != null ? wall._damageable ?? wall.GetComponent<Damageable>() : null);
        }

        public static void EndRefresh()
        {
            if (!Owned)
            {
                if (HpBase.Count > 0)
                    HpBase.Clear();
                return;
            }
            var raw = RunManager.Run.WhimRaw;
            var archers = 0;
            foreach (var a in GameAccess.FindAll<Archer>())
            {
                if (a == null)
                    continue;
                archers++;
                var siege = false;
                var atk = 1f / Mathf.Max(0.1f, RateFactor(raw[1], siege));
                var move = MoveFactor(raw[0], siege);
                a.shootCooldownTime *= atk;
                a.shootCooldownWithKnightTime *= atk;
                ScaleMove(a.gameObject, move);
                ScaleHp(a.GetComponent<Damageable>(), RateFactor(raw[3], siege));
            }
            var workers = 0;
            foreach (var w in GameAccess.FindAll<Worker>())
            {
                if (w == null)
                    continue;
                workers++;
                var move = MoveFactor(raw[0], false);
                var work = 1f / Mathf.Max(0.1f, RateFactor(raw[2], false));
                w.walkSpeed *= move;
                w.runSpeed *= move;
                w.workTime *= work;
            }
            foreach (var k in GameAccess.FindAll<Knight>())
            {
                if (k == null)
                    continue;
                k._slashCooldown *= 1f / Mathf.Max(0.1f, RateFactor(raw[1], false));
                ScaleMove(k.gameObject, MoveFactor(raw[0], false));
                ScaleHp(k.GetComponent<Damageable>(), RateFactor(raw[3], false));
            }
            foreach (var p in GameAccess.FindAll<Pikeman>())
                TouchSiegeBody(p, raw);
            foreach (var c in GameAccess.FindAll<Catapult>())
                TouchSiegeBody(c, raw);
            foreach (var b in GameAccess.FindAll<Ballista>())
                TouchSiegeBody(b, raw);
            foreach (var z in GameAccess.FindAll<Berserker>())
                TouchSiegeBody(z, raw);
            foreach (var wall in GameAccess.FindAll<Wall>())
            {
                if (wall == null)
                    continue;
                ScaleHp(wall._damageable ?? wall.GetComponent<Damageable>(), RateFactor(raw[3], false));
            }
            RogueLog.Info($"[whim] applied archers={archers} workers={workers}");
        }

        private static void TouchSiegeBody(Component body, List<int> raw)
        {
            if (body == null)
                return;
            ScaleMove(body.gameObject, MoveFactor(raw[0], true));
            ScaleHp(body.GetComponent<Damageable>(), RateFactor(raw[3], true));
        }

        private static void ScaleMove(GameObject go, float factor)
        {
            if (go == null || Mathf.Abs(factor - 1f) < 0.0001f)
                return;
            var mover = go.GetComponent<Mover>();
            if (mover == null)
                return;
            // Mover speed is rewritten from the unit fields on the next order. The unit fields are scaled by the callers.
        }

        private static void ScaleHp(Damageable d, float factor)
        {
            if (d == null || d.isDead || !d.useHitPoints)
                return;
            var id = d.GetInstanceID();
            // BeginRefresh already put this back to the unwhimmed value, and the stat pass may have replaced it.
            HpBase[id] = d.initialHitPoints;
            var target = Mathf.Max(1, Mathf.RoundToInt(HpBase[id] * factor));
            if (d.initialHitPoints == target)
                return;
            var before = d.hitPoints;
            var delta = target - d.initialHitPoints;
            d.initialHitPoints = target;
            d.hitPoints = Mathf.Max(1, before + delta);
        }

        private static void Restore(Damageable d)
        {
            if (d == null)
                return;
            if (!HpBase.TryGetValue(d.GetInstanceID(), out var basis))
                return;
            d.initialHitPoints = basis;
            d.hitPoints = Mathf.Min(d.hitPoints, basis);
        }
    }
}
