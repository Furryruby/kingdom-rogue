using System;
using System.Collections.Generic;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 敲钟登船时改原版代价。原版分数越小越先上，所以特殊金币、铁剑、老兵从代价里减。
    /// 老兵是具体的人，写在模组本局存档里。神射手的星标不记是哪一个弓手，每次按卡重算，这里不照搬。
    /// 只在游戏自己算登船代价时跑，平时不搜索全图。读档后对每种人搜一次，把存档里的人认回来。
    /// </summary>
    internal static class BoardingPriority
    {
        private static readonly HashSet<IntPtr> Veterans = new();
        private static readonly Dictionary<IntPtr, VeteranPerson> Bound = new();
        private static int _logs;
        private static bool _restored;
        private static int _restoreWait;
        private static string _runId;
        private static int _land = int.MinValue;

        public static void MarkVeteran(Knight knight, bool veteran)
        {
            if (knight == null)
                return;
            if (!veteran)
            {
                Veterans.Remove(knight.Pointer);
                Bound.Remove(knight.Pointer);
                return;
            }
            Veterans.Add(knight.Pointer);
            Bound[knight.Pointer] = Remember(knight);
        }

        /// <summary>关卡载入后指针作废。下一轮只搜一次，不在这里搜。</summary>
        public static void OnLevelLoaded()
        {
            _restored = false;
            _restoreWait = 0;
            Veterans.Clear();
            Bound.Clear();
            RogueLog.Info("[boarding] level loaded, will restore once");
        }

        public static bool IsVeteran(Knight knight) => knight != null && Veterans.Contains(knight.Pointer);

        /// <summary>出航时把船上的骑士记成老兵，写进本局存档。</summary>
        public static void MarkEmbarkedKnights()
        {
            if (!RunManager.HasRun)
                return;
            var marked = 0;
            foreach (var emb in GameAccess.FindAll<Embarkable>())
            {
                if (emb == null || emb._slots == null || emb.GetComponent<Boat>() == null)
                    continue;
                foreach (var kv in emb._slots)
                {
                    var list = kv.Value;
                    for (var i = 0; list != null && i < list.Count; i++)
                    {
                        var slot = list[i];
                        if (slot == null || !slot.IsOccupied)
                            continue;
                        var embarkee = slot._embarkee;
                        var go = embarkee != null ? embarkee.gameObject : null;
                        var knight = go != null ? go.GetComponent<Knight>() : null;
                        if (knight == null)
                            continue;
                        MarkVeteran(knight, true);
                        marked++;
                    }
                }
            }
            if (marked > 0)
                RogueLog.Info($"[boarding] marked {marked} embarked knight(s) as veterans");
        }

        /// <summary>换局 / 换岛时清掉内存标记，等 Tick 再从存档认人。</summary>
        public static void ResetMemory()
        {
            Veterans.Clear();
            _restored = false;
            _restoreWait = 0;
            _logs = 0;
            _runId = RunManager.Run?.RunId;
            _land = GameAccess.CurrentLand;
        }

        public static void Patch(Harmony harmony)
        {
            var score = AccessTools.Method(typeof(EmbarkableRegistrar), "CalculateEmbarkeeScore");
            if (score != null)
                harmony.Patch(score, postfix: new HarmonyMethod(typeof(BoardingPriority), nameof(Score_Postfix)));
            else
                RogueLog.Warn("[boarding] CalculateEmbarkeeScore not found");
        }

        /// <summary>读档后认人。每种单位只搜一次；换局或换岛会重新认。</summary>
        public static void Tick()
        {
            if (!RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            var runId = RunManager.Run?.RunId;
            var land = GameAccess.CurrentLand;
            if (runId != _runId || land != _land)
                ResetMemory();
            if (_restored)
                return;
            if (++_restoreWait < 180)
                return;
            _restored = true;
            Restore();
        }

        public static void SaveMarkedKnights()
        {
            WriteVeteranPositions(dropMissing: true);
            var run = RunManager.Run;
            if (run != null)
                RunStore.SaveRun(run);
        }

        /// <summary>游戏原版存档时调用。只在这一次搜骑士，把已标记的人的当前 x 写回去。</summary>
        public static void OnGameSave() => WriteVeteranPositions(dropMissing: false);

        private static VeteranPerson Remember(Knight knight)
        {
            var land = GameAccess.CurrentLand;
            var x = knight.transform.position.x;
            var run = RunManager.Run;
            if (run == null)
                return new VeteranPerson { Land = land, Kind = "Knight", X = x };
            run.VeteranPeople ??= new List<VeteranPerson>();
            foreach (var person in run.VeteranPeople)
            {
                if (person != null && person.Kind == "Knight" && person.Land == land && Mathf.Abs(person.X - x) < 0.5f)
                    return person;
            }
            var created = new VeteranPerson { Land = land, Kind = "Knight", X = x };
            run.VeteranPeople.Add(created);
            RunStore.SaveRun(run);
            RogueLog.Info($"[boarding] saved veteran {knight.name} land={land} x={x:F1}");
            return created;
        }

        private static void WriteVeteranPositions(bool dropMissing)
        {
            var run = RunManager.Run;
            if (run == null || Veterans.Count == 0)
                return;
            Knight[] knights;
            try { knights = GameAccess.FindAll<Knight>(true); }
            catch (Exception ex)
            {
                RogueLog.Warn("[boarding] veteran snapshot failed: " + ex.Message);
                return;
            }
            if (knights == null || knights.Length == 0)
                return;
            run.VeteranPeople ??= new List<VeteranPerson>();
            var land = GameAccess.CurrentLand;
            var live = new List<VeteranPerson>();
            foreach (var knight in knights)
            {
                if (knight == null || !Veterans.Contains(knight.Pointer))
                    continue;
                var x = knight.transform.position.x;
                if (!Bound.TryGetValue(knight.Pointer, out var person) || person == null)
                {
                    person = ClosestUnbound(run, land, x);
                    if (person == null)
                    {
                        person = new VeteranPerson { Land = land, Kind = "Knight", X = x };
                        run.VeteranPeople.Add(person);
                    }
                    Bound[knight.Pointer] = person;
                }
                var moved = person.Land != land || Mathf.Abs(person.X - x) >= 0.5f;
                person.Land = land;
                person.Kind = "Knight";
                person.X = x;
                live.Add(person);
                if (moved)
                    RogueLog.Info($"[boarding] saved veteran {knight.name} land={land} x={x:F1}");
            }
            if (live.Count == 0)
                return;
            if (dropMissing)
                run.VeteranPeople.RemoveAll(p => p != null && p.Kind == "Knight" && p.Land == land && !live.Contains(p));
            RogueLog.Info($"[boarding] save snapshot knights={live.Count}");
        }

        private static VeteranPerson ClosestUnbound(RunState run, int land, float x)
        {
            VeteranPerson best = null;
            var bestDist = float.MaxValue;
            foreach (var person in run.VeteranPeople)
            {
                if (person == null || person.Kind != "Knight" || person.Land != land || BoundContains(person))
                    continue;
                var dist = Mathf.Abs(person.X - x);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = person;
                }
            }
            return best;
        }

        private static bool BoundContains(VeteranPerson person)
        {
            foreach (var pair in Bound)
                if (pair.Value == person)
                    return true;
            return false;
        }

        private static void Restore()
        {
            var run = RunManager.Run;
            var people = run?.VeteranPeople;
            if (people == null || people.Count == 0)
            {
                RogueLog.Info("[boarding] restore none");
                return;
            }
            var land = GameAccess.CurrentLand;
            var knights = GameAccess.FindAll<Knight>();
            var used = new HashSet<IntPtr>();
            var restored = 0;
            foreach (var person in people)
            {
                if (person == null || person.Kind != "Knight" || person.Land != land)
                    continue;
                Knight best = null;
                var bestDist = 15f;
                if (knights != null)
                {
                    foreach (var knight in knights)
                    {
                        if (knight == null || used.Contains(knight.Pointer))
                            continue;
                        var dist = Mathf.Abs(knight.transform.position.x - person.X);
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            best = knight;
                        }
                    }
                }
                if (best == null)
                {
                    RogueLog.Info($"[boarding] restore missed land={person.Land} x={person.X:F1}");
                    continue;
                }
                used.Add(best.Pointer);
                Veterans.Add(best.Pointer);
                Bound[best.Pointer] = person;
                restored++;
                RogueLog.Info($"[boarding] restored {best.name} land={person.Land} savedX={person.X:F1} nowX={best.transform.position.x:F1}");
            }
            RogueLog.Info($"[boarding] restore count={restored}");
        }

        private static void Score_Postfix(EmbarkableRegistrar __instance, int embarkeeIndex, ref int __result)
        {
            if (!RunManager.HasRun || __instance == null)
                return;
            try
            {
                var list = __instance._tempUnitCache;
                if (list == null || embarkeeIndex < 0 || embarkeeIndex >= list.Count)
                    return;
                var embarkee = list[embarkeeIndex];
                var go = embarkee != null ? embarkee.gameObject : null;
                var knight = go != null ? go.GetComponent<Knight>() : null;
                if (knight == null && (go == null || !Promotions.IsPromoted(go)))
                    return;
                var coins = HarvestBond.SpecialCoinCount(knight);
                var iron = HarvestBond.HasIronSword(knight);
                var veteran = IsVeteran(knight);
                var elite = Promotions.IsPromoted(go) ? 50000 : 0;
                var bonus = coins * 1000000 + (iron ? 100000 : 0) + elite + (veteran ? 10000 : 0);
                if (bonus == 0)
                    return;
                __result -= bonus;
                if (_logs < 16)
                {
                    _logs++;
                    RogueLog.Info($"[boarding] {go.name} coins={coins} iron={iron} veteran={veteran} cost={__result}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[boarding] score failed: " + ex.Message);
            }
        }
    }
}
