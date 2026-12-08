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
        private static readonly List<Beggar> Pending = new();
        private const float HomeDistance = 8f;

        /// <summary>把一名流民先放到城堡 30 格外，再放到 4 格内，确认只有靠近才掷职业。</summary>
        public static void DebugHomeDistance()
        {
            if (RunManager.Stats != null)
                RunManager.Stats.CampTools = true;
            var castle = GameAccess.Kingdom?.castle;
            if (castle == null)
            {
                RogueLog.Info("[review] camp no castle");
                return;
            }
            var cx = castle.transform.position.x;
            Beggar beggar = null;
            var camps = GameAccess.FindAll<BeggarCamp>(true);
            if (camps != null)
            {
                foreach (var camp in camps)
                {
                    if (camp == null)
                        continue;
                    var list = camp._beggars;
                    if (list != null)
                        for (var i = list.Count - 1; i >= 0; i--)
                            if (list[i] != null) { beggar = list[i]; break; }
                    if (beggar == null)
                    {
                        try { camp.SpawnBeggar(); }
                        catch (Exception ex) { RogueLog.Warn("[review] camp spawn " + ex.Message); }
                        list = camp._beggars;
                        if (list != null && list.Count > 0)
                            beggar = list[list.Count - 1];
                    }
                    if (beggar != null)
                        break;
                }
            }
            if (beggar == null)
            {
                RogueLog.Info("[review] camp no beggar");
                return;
            }
            var known = false;
            for (var i = 0; i < Pending.Count; i++)
                if (Pending[i] != null && Pending[i].Pointer == beggar.Pointer) known = true;
            if (!known)
                Pending.Add(beggar);
            var y = beggar.transform.position.y;
            var z = beggar.transform.position.z;
            beggar.transform.position = new Vector3(cx + 30f, y, z);
            Tick();
            var waiting = false;
            for (var i = 0; i < Pending.Count; i++)
                if (Pending[i] != null && Pending[i].Pointer == beggar.Pointer) waiting = true;
            RogueLog.Info($"[review] camp far waiting={waiting} x={beggar.transform.position.x:0} castle={cx:0}");
            beggar.transform.position = new Vector3(cx + 4f, y, z);
            Tick();
            var still = false;
            for (var i = 0; i < Pending.Count; i++)
                if (Pending[i] != null && Pending[i].Pointer == beggar.Pointer) still = true;
            RogueLog.Info($"[review] camp near rolled={!still}");
        }

        /// <summary>只看已经记下的流民，不搜全图。人走到城堡旁才掷职业。</summary>
        public static void Tick()
        {
            if (!RunManager.HasRun || RunManager.Stats == null || !RunManager.Stats.CampTools)
            {
                if (Pending.Count > 0)
                    Pending.Clear();
                return;
            }
            if (Pending.Count == 0)
                return;
            var castle = GameAccess.Kingdom?.castle;
            if (castle == null)
                return;
            var cx = castle.transform.position.x;
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var beggar = Pending[i];
                if (beggar == null || !beggar.isActiveAndEnabled)
                {
                    Pending.RemoveAt(i);
                    continue;
                }
                var x = beggar.transform.position.x;
                if (Mathf.Abs(x - cx) > HomeDistance)
                    continue;
                Pending.RemoveAt(i);
                PromoteArrived(beggar, x, cx);
            }
        }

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
                for (var i = 0; i < Pending.Count; i++)
                {
                    if (Pending[i] != null && Pending[i].Pointer == beggar.Pointer)
                        return;
                }
                Pending.Add(beggar);
                RogueLog.Info($"[KingdomRogue] camp beggar waiting x={beggar.transform.position.x:0} until castle");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue] camp beggar roll failed: " + ex.Message);
            }
        }

        private static void PromoteArrived(Beggar beggar, float x, float castleX)
        {
            var tag = RollTag();
            if (tag == null)
            {
                RogueLog.Info($"[KingdomRogue] camp beggar arrived x={x:0} castle={castleX:0} -> beggar");
                return;
            }
            var character = beggar.GetComponent<Character>();
            var promoted = character != null ? character.Promote(tag, null) : null;
            RogueLog.Info(promoted != null
                ? $"[KingdomRogue] camp beggar arrived x={x:0} castle={castleX:0} -> {tag} {promoted.name}"
                : $"[KingdomRogue] camp beggar arrived x={x:0} -> {tag} failed, left as beggar");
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
