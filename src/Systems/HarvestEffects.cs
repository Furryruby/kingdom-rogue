using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Harvest school (v4): 流民归心 calls the vagrants to the castle, 伐木 adds tree coins, 勤勉农夫 keeps farmers working.</summary>
    internal static class HarvestEffects
    {
        private const float ScanInterval = 10f;
        /// <summary>Waiting spots are spread over castle x ± this, always inside the innermost walls.</summary>
        private const float SpotSpread = 3f;
        private const float ArriveDistance = 2.5f;
        private const float RecallDistance = 5f;

        private static float _nextScan;
        private static bool _saveGuardPatched;
        private static bool _warnedNoGuard;

        /// <summary>
        /// Stand-in for a bakery at the castle. Vanilla <c>Beggar.ComeToBaker</c> pulls a vagrant off its camp and the
        /// GoToBaker state runs it to <c>Baker.GetBreadPosition</c>. The component sits on an inactive object so
        /// Awake/OnEnable (PayableShop, CallBeggars, network registration) never run; its lists are filled by hand
        /// because OnDisable/hasBread/TryEatBread read them. With no bread, TryEatBread fails on arrival and the
        /// vagrant drops back to Idle with no camp, where it stays as long as <c>_idleStarted</c> is kept fresh.
        /// </summary>
        private static Baker _rallyPoint;

        private sealed class Rallied
        {
            public Beggar Beggar;
            public string Name;
            public float Target;
            public bool Arrived;
        }

        private static readonly Dictionary<IntPtr, Rallied> RalliedBeggars = new();

        public static void Patch(Harmony harmony)
        {
            Try("Baker.GetBreadPosition", () => harmony.Patch(AccessTools.Method(typeof(Baker), nameof(Baker.GetBreadPosition)),
                postfix: new HarmonyMethod(typeof(HarvestEffects), nameof(BreadPosition_Postfix))));
            Try("Beggar.RetrieveData", () =>
            {
                harmony.Patch(AccessTools.Method(typeof(Beggar), nameof(Beggar.Persistent_IBehaviour_RetrieveData)),
                    prefix: new HarmonyMethod(typeof(HarvestEffects), nameof(RetrieveData_Prefix)),
                    postfix: new HarmonyMethod(typeof(HarvestEffects), nameof(RetrieveData_Postfix)));
                _saveGuardPatched = true;
            });
            Try("WorkableTree.OnJobFinish", () => harmony.Patch(AccessTools.Method(typeof(WorkableTree), nameof(WorkableTree.OnJobFinish)),
                postfix: new HarmonyMethod(typeof(HarvestEffects), nameof(TreeJobFinish_Postfix))));
            Try("Farmer behaviour / Kingdom.isSafe", () =>
            {
                var n = PatchFarmerScope(harmony);
                harmony.Patch(AccessTools.PropertyGetter(typeof(Kingdom), nameof(Kingdom.isSafe)), postfix: new HarmonyMethod(typeof(HarvestEffects), nameof(IsSafe_Postfix)));
                RogueLog.Info($"[farmer] 勤勉农夫 hooks: {n} farmer routine method(s) + Kingdom.isSafe");
            });
            Try("Farmer.ShouldFlee", () => harmony.Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.ShouldFlee)),
                postfix: new HarmonyMethod(typeof(HarvestEffects), nameof(ShouldFlee_Postfix))));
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
            try
            {
                if (!RunManager.HasRun || RunManager.Stats.BeggarRallyPerDay <= 0 || !GameAccess.HasAuthority)
                {
                    if (RalliedBeggars.Count > 0)
                        ReleaseAll("card inactive");
                    return;
                }
                var run = RunManager.Run;
                if (run.RallyDawn != run.DawnCount)
                {
                    run.RallyDawn = run.DawnCount;
                    run.RallyCalls = 0;
                }
                var quotaFull = run.RallyCalls >= RunManager.Stats.BeggarRallyPerDay;
                if (quotaFull && RalliedBeggars.Count == 0)
                    return;
                Rally(quotaFull);
            }
            catch (Exception ex) { RogueLog.Debug("HarvestEffects.Rally: " + ex.Message); }
        }

        // ───────────── 流民归心 ─────────────

        private static void Rally(bool quotaFull)
        {
            if (!_saveGuardPatched)
            {
                if (!_warnedNoGuard)
                    RogueLog.Warn("[rally] Beggar.RetrieveData guard not patched; 流民归心 disabled to keep saves safe");
                _warnedNoGuard = true;
                return;
            }
            var castle = GameAccess.Kingdom?.castle;
            if (castle == null)
            {
                ReleaseAll("no castle");
                return;
            }
            var point = EnsureRallyPoint();
            if (point == null)
                return;
            var cx = castle.transform.position.x;
            var pos = point.transform.position;
            if (Mathf.Abs(pos.x - cx) > 0.01f)
                point.transform.position = new Vector3(cx, pos.y, pos.z);

            UpdateRallied(point, cx);
            // The day's calls are used up: keep walking the ones already called, and stop searching the map.
            if (quotaFull || RunManager.IsNight)
                return;
            // Vagrants already standing by the castle (e.g. right after loading a save) are taken back without using the day's calls.
            while (CallOne(point, cx, SpotSpread + ArriveDistance, "re-adopted") != null) { }

            var run = RunManager.Run;
            if (run.RallyDawn != run.DawnCount)
            {
                run.RallyDawn = run.DawnCount;
                run.RallyCalls = 0;
            }
            var perDay = RunManager.Stats.BeggarRallyPerDay;
            // Like Baker.CallBeggars: one vagrant per interval, closest first.
            if (run.RallyCalls < perDay && CallOne(point, cx, float.MaxValue, $"call {run.RallyCalls + 1}/{perDay} today") != null)
            {
                run.RallyCalls++;
                RunManager.MarkDirty();
            }
        }

        private static void UpdateRallied(Baker point, float cx)
        {
            List<IntPtr> gone = null;
            foreach (var kv in RalliedBeggars)
            {
                var r = kv.Value;
                var b = r.Beggar;
                string drop = null;
                if (b == null || !b.isActiveAndEnabled)
                    drop = "hired or despawned";
                else
                {
                    var baker = b._baker;
                    if (baker != null && baker.Pointer != point.Pointer)
                        drop = $"taken by bakery@{baker.transform.position.x:0}";
                }
                if (drop != null)
                {
                    (gone ??= new List<IntPtr>()).Add(kv.Key);
                    RogueLog.Info($"[rally] {r.Name} no longer rallied: {drop} (still waiting {RalliedBeggars.Count - gone.Count})");
                    continue;
                }

                // Keeps Idle from looking for the nearest camp (vanilla does that once timeToCamp has passed with no camp).
                b._idleStarted = Time.time;
                r.Target = SpotFor(b, cx);
                if (b.ShouldPlayerControl() || b.IsInert())
                    continue;
                var x = b.transform.position.x;
                var dist = Mathf.Abs(x - r.Target);
                if (b._baker != null)
                    continue;
                if (b.camp != null || dist > RecallDistance)
                {
                    b.ComeToBaker(point);
                    r.Arrived = false;
                    RogueLog.Info($"[rally] {r.Name} recalled at x={x:0.0} (camp={(b.camp != null ? b.camp.name : "none")}) -> {r.Target:0.0}");
                }
                else if (!r.Arrived && dist <= ArriveDistance)
                {
                    r.Arrived = true;
                    RogueLog.Info($"[rally] {r.Name} arrived at x={x:0.0} (spot {r.Target:0.0}, castle {cx:0.0}), waiting to be hired");
                }
            }
            if (gone != null)
                foreach (var p in gone)
                    RalliedBeggars.Remove(p);
        }

        /// <summary>Calls the free vagrant closest to the castle if it is within maxDist; returns its distance, or null when there is none.</summary>
        private static float? CallOne(Baker point, float cx, float maxDist, string why)
        {
            Beggar best = null;
            var bestDist = float.MaxValue;
            foreach (var b in GameAccess.FindAll<Beggar>())
            {
                if (b == null || !b.isActiveAndEnabled || RalliedBeggars.ContainsKey(b.Pointer))
                    continue;
                // Same filter as Baker.CallBeggars (not already heading to a bakery, not player-controlled), plus vanilla states we leave alone.
                if (b.hasFoundBaker || b.ShouldPlayerControl() || b._isEating || b.IsInert())
                    continue;
                var d = Mathf.Abs(b.transform.position.x - cx);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = b;
                }
            }
            if (best == null || bestDist > maxDist)
                return null;

            var camp = best.camp;
            var campInfo = camp != null ? $"camp {camp.name}@{camp.transform.position.x:0}" : "no camp";
            best.ComeToBaker(point);
            var r = new Rallied { Beggar = best, Name = best.name + "#" + (best.Pointer.ToInt64() & 0xFFFF).ToString("X4"), Target = SpotFor(best, cx) };
            RalliedBeggars[best.Pointer] = r;
            var campLeft = camp != null ? $", camp now {CampCount(camp)}" : "";
            RogueLog.Info($"[rally] {why}: {r.Name} from {campInfo} at x={best.transform.position.x:0.0} -> spot {r.Target:0.0} (castle {cx:0.0}{campLeft}, waiting {RalliedBeggars.Count})");
            return bestDist;
        }

        /// <summary>
        /// Vagrants that really belong to the camp, as "count/max". <c>_beggars</c> was seen at 104 for a camp of 2 (vanilla
        /// adds without a duplicate check); entries that are gone, inactive (pooled), duplicated or now in another camp
        /// are dropped, since the camp only respawns while the list is below maxBeggars.
        /// </summary>
        public static string CampCount(BeggarCamp camp)
        {
            var list = camp?._beggars;
            if (list == null)
                return "?";
            var raw = list.Count;
            var seen = new HashSet<IntPtr>();
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var b = list[i];
                var keep = b != null && b.gameObject.activeInHierarchy && b.camp != null && b.camp.Pointer == camp.Pointer && seen.Add(b.Pointer);
                if (!keep)
                    list.RemoveAt(i);
            }
            if (list.Count != raw)
                RogueLog.Info($"[rally] camp {camp.name}@{camp.transform.position.x:0}: dropped {raw - list.Count} stale entr{(raw - list.Count == 1 ? "y" : "ies")} from its vagrant list ({raw} -> {list.Count})");
            return $"{list.Count}/{camp.maxBeggars}";
        }

        /// <summary>Each vagrant gets its own spot near the castle so they do not stack on one pixel.</summary>
        private static float SpotFor(Beggar b, float cx)
        {
            var h = (int)((b.Pointer.ToInt64() >> 4) % 13);
            return cx + (h - 6) * (SpotSpread / 6f);
        }

        private static Baker EnsureRallyPoint()
        {
            if (_rallyPoint != null)
                return _rallyPoint;
            try
            {
                var go = new GameObject("KingdomRogue_RallyPoint");
                go.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                var baker = go.AddComponent<Baker>();
                baker._beggars = new Il2CppSystem.Collections.Generic.List<Beggar>();
                baker._breads = new Il2CppSystem.Collections.Generic.List<Droppable>();
                _rallyPoint = baker;
                RogueLog.Info("[rally] rally point created (inactive Baker, no shop/bread)");
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[rally] rally point creation failed: " + ex.Message);
            }
            return _rallyPoint;
        }

        /// <summary>Card gone / run over: vagrants still on the way stop; all of them go back to vanilla Idle (and find a camp after timeToCamp).</summary>
        private static void ReleaseAll(string why)
        {
            if (RalliedBeggars.Count == 0)
                return;
            var point = _rallyPoint;
            var cancelled = 0;
            foreach (var r in RalliedBeggars.Values)
            {
                try
                {
                    var b = r.Beggar;
                    if (b == null || point == null)
                        continue;
                    var baker = b._baker;
                    if (baker != null && baker.Pointer == point.Pointer)
                    {
                        b.CancelMoveToBaker();
                        cancelled++;
                    }
                }
                catch { }
            }
            RogueLog.Info($"[rally] released {RalliedBeggars.Count} vagrant(s) ({why}), {cancelled} were still on the way");
            RalliedBeggars.Clear();
        }

        private static void BreadPosition_Postfix(Baker __instance, Beggar beggar, ref float __result)
        {
            try
            {
                if (_rallyPoint == null || __instance == null || __instance.Pointer != _rallyPoint.Pointer || beggar == null)
                    return;
                if (RalliedBeggars.TryGetValue(beggar.Pointer, out var r))
                    __result = r.Target;
            }
            catch { }
        }

        /// <summary>The rally point has no Persistent component, so a save link to it would throw: save the vagrant as bakery-less.</summary>
        private static void RetrieveData_Prefix(Beggar __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (_rallyPoint == null || __instance == null)
                    return;
                var baker = __instance._baker;
                if (baker != null && baker.Pointer == _rallyPoint.Pointer)
                {
                    __instance._baker = null;
                    __state = true;
                }
            }
            catch { }
        }

        private static void RetrieveData_Postfix(Beggar __instance, bool __state)
        {
            if (!__state)
                return;
            try
            {
                if (_rallyPoint != null && __instance != null)
                    __instance._baker = _rallyPoint;
            }
            catch { }
        }

        // ───────────── 伐木: vanilla coin range is left alone; the card drops one extra coin on top ─────────────

        /// <summary>调试：对还没砍倒的树调用完工，让伐木钩子打出 [lumber]。</summary>
        public static int DebugChop(int trees)
        {
            Worker worker = null;
            foreach (var w in GameAccess.FindAll<Worker>())
            {
                if (w != null)
                {
                    worker = w;
                    break;
                }
            }
            if (worker == null)
            {
                foreach (var w in Resources.FindObjectsOfTypeAll<Worker>())
                {
                    if (w == null || w.gameObject.scene.IsValid())
                        continue;
                    var go = UnityEngine.Object.Instantiate(w.gameObject, Vector3.zero, Quaternion.identity);
                    worker = go.GetComponent<Worker>();
                    RogueLog.Info("[lumber] spawned " + go.name);
                    break;
                }
            }
            var n = 0;
            foreach (var t in GameAccess.FindAll<WorkableTree>(true))
            {
                if (t == null || t._chopped || !t.gameObject.activeInHierarchy)
                    continue;
                try
                {
                    t._chopped = true;
                    t.OnJobFinish(worker);
                }
                catch (Exception ex) { RogueLog.Warn("[lumber] finish: " + ex.Message); }
                RogueLog.Info($"[lumber] called finish @{t.transform.position.x:0} chopped={t._chopped}");
                n++;
                if (n >= trees)
                    break;
            }
            if (n == 0)
                RogueLog.Info("[lumber] no standing tree");
            return n;
        }

        private static void TreeJobFinish_Postfix(WorkableTree __instance)
        {
            try
            {
                if (__instance == null || !__instance._chopped)
                    return;
                var stacks = 0;
                if (RunManager.HasRun && RunManager.Run.Picks.TryGetValue("harvest_lumber", out var owned) && owned > 0)
                    stacks = RunManager.Stats.LumberCoins;
                if (stacks <= 0)
                    return;
                var native = __instance.coinYield;
                var roll = UnityEngine.Random.value;
                var extra = stacks >= 2 || roll < 0.5f ? 1 : 0;
                if (extra > 0)
                    GameAccess.DropCoin(__instance.transform.position, extra);
                RogueLog.Info($"[lumber] tree@{__instance.transform.position.x:0} stacks={stacks} roll={roll:0.00} extra={extra} native={native.min}-{native.max}");
            }
            catch (Exception ex) { RogueLog.Debug("TreeJobFinish_Postfix: " + ex.Message); }
        }

        // ───────────── 勤勉农夫: farmers keep farming at night and never flee ─────────────

        private static float _nextFarmerLog;

        private static bool Tireless => RunManager.HasRun && RunManager.Stats.TirelessFarmers;

        /// <summary>Farmer whose behaviour routine (or its interrupt check) is running right now, when 勤勉农夫 applies to it.</summary>
        private static Farmer _farmScope;
        private static readonly Dictionary<Type, PropertyInfo> FarmerOf = new();

        private static int _farmScopeFrame;

        /// <summary>
        /// <c>Farmer.ShouldFarm</c> is only "has a farmland". The farm routine's interrupt check (closure b__0 of
        /// <c>Farmer.Behaviour</c>) reads <c>Kingdom.isSafe</c>, which is false while enemies threaten the kingdom; while that check or the routine
        /// runs for a tireless farmer, isSafe reads true. Both are compiler-generated nested types, found by name.
        /// </summary>
        private static int PatchFarmerScope(Harmony harmony)
        {
            var count = 0;
            foreach (var t in typeof(Farmer).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                MethodInfo m = null;
                if (t.Name.StartsWith("_Behaviour_d__"))
                    m = AccessTools.Method(t, "MoveNext");
                else if (t.Name.StartsWith("__c__DisplayClass"))
                    m = AccessTools.Method(t, "_Behaviour_b__0");
                var owner = m != null ? AccessTools.Property(t, "__4__this") : null;
                if (owner == null || owner.PropertyType != typeof(Farmer))
                    continue;
                FarmerOf[t] = owner;
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(HarvestEffects), nameof(FarmScope_Prefix)),
                    postfix: new HarmonyMethod(typeof(HarvestEffects), nameof(FarmScope_Postfix)));
                count++;
            }
            return count;
        }

        private static void FarmScope_Prefix(object __instance, out Farmer __state)
        {
            __state = _farmScope;
            if (!Tireless || __instance == null)
                return;
            try
            {
                if (!FarmerOf.TryGetValue(__instance.GetType(), out var owner) || owner.GetValue(__instance) is not Farmer f)
                    return;
                _farmScope = f._farmland != null && !KingdomEffects.IsWinter() && !f.IsInert() ? f : null;
                _farmScopeFrame = Time.frameCount;
            }
            catch { }
        }

        private static void FarmScope_Postfix(Farmer __state) => _farmScope = __state;

        private static void IsSafe_Postfix(ref bool __result)
        {
            if (HitchProbe.On)
                HitchProbe.IsSafeCalls++;
            if (__result || _farmScope == null || _farmScopeFrame != Time.frameCount)
                return;
            __result = true;
            if (Time.time < _nextFarmerLog)
                return;
            _nextFarmerLog = Time.time + 30f;
            try { RogueLog.Info($"[farmer] 勤勉农夫: {_farmScope.name} keeps farming at {(RunManager.IsNight ? "night" : "an unsafe time")} (x={_farmScope.transform.position.x:0})"); }
            catch { }
        }

        private static void ShouldFlee_Postfix(ref bool __result)
        {
            if (HitchProbe.On)
                HitchProbe.FleeCalls++;
            if (__result && Tireless)
                __result = false;
        }
    }
}
