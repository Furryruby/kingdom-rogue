using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>融合王卡里需要挂钩的部分。难民营刷人只在拿了卡、并且原版刚生成一个流民时跑一次。
    /// 营地自己决定刷不刷，记在 SlowUpdate 上；没拿登岛民兵立刻返回。</summary>
    internal static class FusionCards
    {
        private const int ReasonFull = 0;
        private const int ReasonTutorial = 1;
        private const int ReasonCalled = 2;

        /// <summary>每种原因每个营地只写一次。键是营地实例和原因。</summary>
        private static readonly HashSet<(int camp, int reason)> CampReasonOnce = new();

        private static PropertyInfo _slowState;
        private static PropertyInfo _slowCamp;
        private static bool _slowFailLogged;

        public static void Patch(Harmony harmony)
        {
            var spawn = AccessTools.Method(typeof(BeggarCamp), "SpawnBeggar");
            if (spawn != null)
                harmony.Patch(spawn, postfix: new HarmonyMethod(typeof(FusionCards), nameof(SpawnBeggar_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue] BeggarCamp.SpawnBeggar not found");

            try { PatchCampSlow(harmony); }
            catch (Exception ex) { RogueLog.Warn("[KingdomRogue] BeggarCamp.SlowUpdate not found: " + ex.Message); }
        }

        /// <summary>
        /// <c>BeggarCamp.SlowUpdate</c> 的状态机。人满就继续等 5 秒，不会去刷。
        /// 人没满才等 <c>spawnInterval</c>，到点再看人数和教程，过了才调用 <c>SpawnBeggar</c>。
        /// </summary>
        private static void PatchCampSlow(Harmony harmony)
        {
            Type machine = null;
            foreach (var t in typeof(BeggarCamp).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (t.Name.IndexOf("SlowUpdate", StringComparison.Ordinal) < 0)
                    continue;
                var self = AccessTools.Property(t, "__4__this");
                var state = AccessTools.Property(t, "__1__state");
                var move = t.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (move == null || state == null || self == null || self.PropertyType != typeof(BeggarCamp))
                    continue;
                machine = t;
                _slowState = state;
                _slowCamp = self;
                harmony.Patch(move,
                    prefix: new HarmonyMethod(typeof(FusionCards), nameof(SlowUpdate_Prefix)),
                    postfix: new HarmonyMethod(typeof(FusionCards), nameof(SlowUpdate_Postfix)));
                break;
            }
            if (machine == null)
                RogueLog.Warn("[KingdomRogue] BeggarCamp.SlowUpdate not found");
        }

        private static bool CampToolsOn()
            => RunManager.HasRun && RunManager.Stats != null && RunManager.Stats.CampTools;

        private static void SlowUpdate_Prefix(object __instance, out int __state)
        {
            __state = -1;
            if (!CampToolsOn() || __instance == null || _slowState == null || _slowCamp == null)
                return;
            try
            {
                __state = (int)_slowState.GetValue(__instance);
                // 状态 2 才是到点后的那次判断。人数在原方法改名单之前读。
                if (__state != 2)
                    return;
                if (_slowCamp.GetValue(__instance) is not BeggarCamp camp)
                    return;
                NoteSpawnGate(camp);
            }
            catch (Exception ex) { NoteSlowFail(ex); }
        }

        private static void SlowUpdate_Postfix(object __instance, int __state)
        {
            // 状态 1 会先把身边的人重新点一遍。人满就回到 5 秒等待，到不了 SpawnBeggar。
            if (__state != 1 || !CampToolsOn() || __instance == null || _slowCamp == null)
                return;
            try
            {
                if (_slowCamp.GetValue(__instance) is not BeggarCamp camp)
                    return;
                var list = camp._beggars;
                var count = list != null ? list.Count : 0;
                if (count >= camp.maxBeggars)
                    WriteOnce(camp, ReasonFull, count, camp.maxBeggars);
            }
            catch (Exception ex) { NoteSlowFail(ex); }
        }

        /// <summary>与状态 2 同一顺序：先人数，再教程，最后才是调用 SpawnBeggar。这里不调用它。</summary>
        private static void NoteSpawnGate(BeggarCamp camp)
        {
            var list = camp._beggars;
            var count = list != null ? list.Count : 0;
            var max = camp.maxBeggars;
            if (count >= max)
            {
                WriteOnce(camp, ReasonFull, count, max);
                return;
            }
            var tutorial = GameAccess.Mgr?.tutorial;
            if (tutorial == null)
                return;
            if (!tutorial.IsBeggarSpawnAllowed)
            {
                WriteOnce(camp, ReasonTutorial, count, max);
                return;
            }
            WriteOnce(camp, ReasonCalled, count, max);
        }

        private static void WriteOnce(BeggarCamp camp, int reason, int count, int max)
        {
            if (camp == null || !CampReasonOnce.Add((camp.GetInstanceID(), reason)))
                return;
            var why = reason == ReasonFull ? "人数已满"
                : reason == ReasonTutorial ? "教程不允许"
                : "真的调用了 SpawnBeggar";
            RogueLog.Info($"[KingdomRogue] camp slow {camp.name}@{camp.transform.position.x:0} {why} {count}/{max}");
        }

        private static void NoteSlowFail(Exception ex)
        {
            if (_slowFailLogged)
                return;
            _slowFailLogged = true;
            RogueLog.Debug("camp slow: " + ex.Message);
        }

        private static int _campNoneLogs;

        private static void SpawnBeggar_Postfix(BeggarCamp __instance)
        {
            if (!RunManager.HasRun || RunManager.Stats == null || !RunManager.Stats.CampTools || __instance == null)
                return;
            try
            {
                var list = __instance._beggars;
                var beggar = list != null && list.Count > 0 ? list[list.Count - 1] : null;
                if (beggar == null)
                {
                    if (_campNoneLogs < 4)
                    {
                        _campNoneLogs++;
                        RogueLog.Info("[KingdomRogue] camp beggar -> none");
                    }
                    return;
                }
                var tag = RollTag();
                if (tag == null)
                {
                    RogueLog.Info("[KingdomRogue] camp beggar -> beggar");
                    return;
                }
                var character = beggar.GetComponent<Character>();
                var promoted = character != null ? character.Promote(tag, null) : null;
                RogueLog.Info(promoted != null
                    ? $"[KingdomRogue] camp beggar -> {tag} {promoted.name}"
                    : $"[KingdomRogue] camp beggar -> {tag} failed, left as beggar");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue] camp beggar roll failed: " + ex.Message);
            }
        }

        /// <summary>10/10/10/5/10，其余流民。没有长矛兵也没有狂战士时，那 10% 分给前四类。</summary>
        private static string RollTag()
        {
            var roll = UnityEngine.Random.value;
            var pike = MapUnits.Biome != MapUnits.Norselands && MapUnits.Biome >= 0;
            var zerk = MapUnits.Biome == MapUnits.Norselands;
            var defense = pike || zerk;
            if (!defense)
            {
                if (roll < 0.125f) return "Archer";
                if (roll < 0.25f) return "Worker";
                if (roll < 0.375f) return "Farmer";
                if (roll < 0.45f) return "Squire";
                return null;
            }
            if (roll < 0.10f) return "Archer";
            if (roll < 0.20f) return "Worker";
            if (roll < 0.30f) return "Farmer";
            if (roll < 0.35f) return "Squire";
            if (roll < 0.45f) return zerk ? "Berserker" : "Pikeman";
            return null;
        }
    }
}
