using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 协同施工：原版工人上限是各工地的 GetMaxActors()（常见返回 2），没有单独的「最多几人」字段。
    /// 持卡时把返回 2 的工地改成 3。第 3 人第一次出现在 CurrentActors 里时，施工进度补上剩余工程的 1/3。
    /// GetMaxActors 在找活时会频繁调用，没拿卡时只判断一个布尔值。
    /// </summary>
    internal static class CrewWork
    {
        internal static bool On;

        private static readonly HashSet<IntPtr> Cut = new();
        private static int _logs;

        public static void Refresh(RogueStats s) => On = s != null && s.WorkerCrew;

        public static void OnLevelLoaded()
        {
            Cut.Clear();
        }

        public static void Patch(Harmony harmony)
        {
            // 协同施工已放弃：卡不在池里。这些方法打 Harmony 会让 coreclr 崩溃，保持不挂钩。
            _ = harmony;
            RogueLog.Info("[crew] 协同施工已放弃，不再挂钩");
        }

        /// <summary>
        /// IL2CPP 上继承来的方法有两份。补到包装那份会让 Harmony 警告，并在 coreclr 里访问冲突。
        /// 只补声明该方法的那一份。
        /// </summary>
        private static MethodInfo Implemented(MethodInfo method)
        {
            if (method == null)
                return null;
            if (method.DeclaringType == method.ReflectedType)
                return method;
            var args = method.GetParameters().Select(p => p.ParameterType).ToArray();
            var declared = AccessTools.DeclaredMethod(method.DeclaringType, method.Name, args);
            if (declared == null)
                RogueLog.Warn($"[crew] skip {method.ReflectedType?.Name}.{method.Name}: declared method missing");
            return declared;
        }

        private static void MaxActors(ref int __result)
        {
            if (On && __result == 2)
                __result = 3;
        }

        private static void Start_Postfix(Workable __instance)
        {
            if (!On || __instance == null)
                return;
            var n = Count(__instance);
            if (_logs < 20)
            {
                _logs++;
                RogueLog.Info($"[crew] start {__instance.name} actors={n}");
            }
            TryCut(__instance, n);
        }

        private static void Assign_Postfix(Workable job) => TryCut(job, job == null ? 0 : Count(job));

        private static void TryCut(Workable job, int actors)
        {
            if (!On || job == null || actors < 3)
                return;
            if (!Cut.Add(job.Pointer))
                return;
            ConstructionBuildingComponent comp = null;
            if (job is WorkableBuilding building)
                comp = building._constructionBuilding;
            if (comp == null)
                comp = job.GetComponent<ConstructionBuildingComponent>();
            if (comp == null)
            {
                RogueLog.Info($"[crew] third worker on {job.name}, no build points");
                return;
            }
            var total = comp._buildPoints;
            var done = comp._currentBuildPoints;
            var remain = total - done;
            if (remain <= 0.5f)
                return;
            var next = done + remain / 3f;
            comp._currentBuildPoints = next;
            try { comp.OverrideCurrentBuildPoints(next); }
            catch (Exception ex) { RogueLog.Warn("[crew] override build points: " + ex.Message); }
            RogueLog.Info($"[crew] third worker {job.name} progress {done:0.#} -> {next:0.#} / {total}");
        }

        private static int Count(Workable job)
        {
            try
            {
                var actors = job.CurrentActors;
                return actors == null ? 0 : actors.Count;
            }
            catch (Exception ex)
            {
                if (_logs < 5)
                    RogueLog.Warn("[crew] actor count: " + ex.Message);
                return 0;
            }
        }
    }
}
