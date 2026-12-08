using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KingdomRogue.Core;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 可行性探针。两个开关默认关：关着的时候挂钩只读一个布尔就返回，不搜索、不分配。
    /// 额外箭走现成的 <see cref="ArrowAttack.FireArrow"/>，不再次进入 <see cref="Archer.PlayerShoot"/>。
    /// 登船加分只在原版 <c>CalculateEmbarkeeScore</c> 里加，那是摇铃时才跑的。
    /// </summary>
    internal static class FeasibilityProbe
    {
        private static int _extraDepth;
        private static int _extraLogs;
        private static int _embarkLogs;
        private static bool _refused;
        private static bool _loggedCampaign;
        private static int _bellWait;
        private static int _embarkPhase;
        private static float _embarkAt;
        private static float _embarkFollow;
        private static readonly HashSet<IntPtr> _probeVeterans = new(); // 只给探针日志用。真正减分看 BoardingPriority。
        private static bool _implantStarted;
        private static int _implantWait;
        private static readonly List<ImplantWatch> _watch = new();

        private sealed class ImplantWatch
        {
            public GameObject Go;
            public int Id;
            public string Label;
            public float Until;
            public float StartX;
        }

        /// <summary>只在测试槽位 3（基础战役 ch0_c2）里做事。其他存档，包括继续上次的局，直接返回。</summary>
        private static bool OnTestSlot()
        {
            if (GameAccess.CampaignKey == "ch0_c2")
                return true;
            if (!_refused && (ProbeArrowOn() || ProbeEmbarkOn() || ProbeImplantOn()))
            {
                _refused = true;
                RogueLog.Info($"[KingdomRogue][probe] refused on {GameAccess.CampaignKey ?? "?"} (only ch0_c2)");
            }
            return false;
        }

        private static bool ProbeArrowOn() => Plugin.ProbeExtraArrow != null && Plugin.ProbeExtraArrow.Value;
        private static bool ProbeEmbarkOn() => Plugin.ProbeEmbarkRank != null && Plugin.ProbeEmbarkRank.Value;
        private static bool ProbeImplantOn() => Plugin.ProbeImplant != null && Plugin.ProbeImplant.Value;

        /// <summary>Alt+Shift+F3：把离君主最近的工匠晋升成狂战士、最近的农民晋升成长枪兵，并记下是不是同一个对象。</summary>
        public static void PromoteNearest()
        {
            if (!OnTestSlot())
            {
                RogueLog.Info("[KingdomRogue][probe] promote skipped: not slot 3");
                RunManager.Push("探针只在槽位 3 里运行", Color.cyan);
                return;
            }
            var player = GameAccess.MainPlayer();
            var x = player != null ? player.transform.position.x : 0f;
            TryPromote<Worker>("Berserker", x);
            TryPromote<Farmer>("Pikeman", x);
        }

        private static void TryPromote<T>(string tag, float x) where T : Component
        {
            T best = null;
            var bestDist = float.MaxValue;
            foreach (var unit in GameAccess.FindAll<T>())
            {
                if (unit == null)
                    continue;
                var dist = Mathf.Abs(unit.transform.position.x - x);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = unit;
                }
            }
            if (best == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] no {typeof(T).Name} near the monarch");
                RunManager.Push($"探针：附近没有{typeof(T).Name}", Color.cyan);
                return;
            }
            var before = best.gameObject;
            var beforeId = before.GetInstanceID();
            var character = best.GetComponent<Character>();
            Character promoted = null;
            try
            {
                promoted = character != null ? character.Promote(tag, null) : null;
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"[KingdomRogue][probe] Promote {typeof(T).Name} -> {tag} threw: {ex.Message}");
                return;
            }
            if (promoted == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] Promote {before.name}#{beforeId} -> {tag} returned null");
                RunManager.Push($"探针：{typeof(T).Name} 晋升 {tag} 失败", Color.cyan);
                return;
            }
            var same = promoted.gameObject.GetInstanceID() == beforeId;
            RogueLog.Info($"[KingdomRogue][probe] Promote {typeof(T).Name} -> {tag}: {before.name}#{beforeId} -> {promoted.name}#{promoted.gameObject.GetInstanceID()} sameObject={same}");
            RunManager.Push($"探针：{typeof(T).Name}→{tag}，{(same ? "仍是同一个对象" : "换成了新对象")}", Color.cyan);
        }

        /// <summary>继续游戏读的不是我们写进 currentCampaign 的值。测试开关打开时，让这次读取直接返回槽位 3。</summary>
        private static void CampaignIndex_Postfix(ref int __result)
        {
            if (Plugin.LoadTestSlot == null || !Plugin.LoadTestSlot.Value || __result == 2)
                return;
            if (!_loggedCampaign)
            {
                _loggedCampaign = true;
                RogueLog.Info($"[KingdomRogue][probe] currentCampaign read {__result} -> 2");
            }
            __result = 2;
        }

        public static void Tick()
        {
            BoardingPriority.Tick();
            Promotions.Tick();
            ImplantTick();
            if (!ProbeEmbarkOn() || _embarkPhase >= 3 || !RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            if (GameAccess.CampaignKey != "ch0_c2")
                return;
            if (_embarkPhase == 0)
            {
                if (++_bellWait < 180)
                    return;
                _embarkPhase = 1;
                var boats = GameAccess.FindAll<Boat>(true);
                var lights = GameAccess.FindAll<Lighthouse>(true);
                var sails = GameAccess.FindAll<BoatSailPosition>(true);
                var wharfs = GameAccess.FindAll<Wharf>(true);
                RogueLog.Info($"[KingdomRogue][probe] boats={boats.Length} lighthouses={lights.Length} sailPositions={sails.Length} wharfs={wharfs.Length}");
                if (boats.Length == 0)
                    TrySpawnBoat(lights, sails);
                boats = GameAccess.FindAll<Boat>(true);
                var x = boats.Length > 0 && boats[0] != null ? boats[0].transform.position.x : 0f;
                RogueLog.Info($"[KingdomRogue][probe] boats after spawn={boats.Length} x={x:F0}");
                UnitSpawner.SpawnAt("Squire", x, 4);
                _embarkAt = Time.time + 2.8f;
                return;
            }
            if (_embarkPhase == 1)
            {
                if (Time.time < _embarkAt)
                    return;
                _embarkPhase = 2;
                if (!string.IsNullOrWhiteSpace(Plugin.SetCardStacks?.Value))
                {
                    RunManager.DebugSetCardStacks(Plugin.SetCardStacks.Value);
                    RunManager.DebugDumpStats();
                }
                Promotions.Exercise();
                MarkBoarders();
                LimitKnightSlots(3);
                foreach (var boat in GameAccess.FindAll<Boat>(true))
                {
                    if (boat == null)
                        continue;
                    try
                    {
                        boat.state = Boat.State.WaitingForPassengers;
                        RogueLog.Info($"[KingdomRogue][probe] boat state={boat.state} summoned={boat.HasSummonedPassengers}");
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[KingdomRogue][probe] boat state failed: " + ex.Message);
                    }
                }
                VoyageEffects.DebugSummon();
                var regs = GameAccess.FindAll<EmbarkableRegistrar>(true);
                if (regs != null)
                {
                    foreach (var reg in regs)
                    {
                        if (reg == null)
                            continue;
                        try { reg.DistributeEmbarkees(); }
                        catch (Exception ex) { RogueLog.Warn("[KingdomRogue][probe] distribute failed: " + ex.Message); }
                    }
                }
                LogBoarded();
                _embarkFollow = Time.time + 8f;
            }
            if (_embarkPhase == 2)
            {
                if (Time.time < _embarkFollow)
                    return;
                _embarkPhase = 3;
                RogueLog.Info("[KingdomRogue][probe] boarding after walk");
                LogBoarded();
            }
        }

        /// <summary>三名骑士分别记上特殊金币、铁剑、老兵，用来看坑位不够时谁先上。</summary>
        private static void MarkBoarders()
        {
            _probeVeterans.Clear();
            foreach (var knight in GameAccess.FindAll<Knight>())
                BoardingPriority.MarkVeteran(knight, false);
            var knights = GameAccess.FindAll<Knight>();
            var list = new List<Knight>();
            if (knights != null)
            {
                foreach (var k in knights)
                    if (k != null)
                        list.Add(k);
            }
            list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));
            foreach (var k in list)
                HarvestBond.MarkForProbe(k, 0, false);
            if (list.Count > 0)
                HarvestBond.MarkForProbe(list[0], 3, false);
            if (list.Count > 1)
                HarvestBond.MarkForProbe(list[1], 0, true);
            if (list.Count > 2)
            {
                HarvestBond.MarkForProbe(list[2], 0, false);
                _probeVeterans.Add(list[2].Pointer);
                BoardingPriority.MarkVeteran(list[2], true);
            }
            BoardingPriority.SaveMarkedKnights();
            RogueLog.Info($"[KingdomRogue][probe] marked knights={list.Count} coin={NameOf(list, 0)} iron={NameOf(list, 1)} veteran={NameOf(list, 2)}");
        }

        private static string NameOf(List<Knight> list, int index) => index < list.Count && list[index] != null ? list[index].name : "none";

        /// <summary>把骑士坑收成 keep 个，坑位不够才能看出谁被留下。</summary>
        private static void LimitKnightSlots(int keep)
        {
            var boats = GameAccess.FindAll<Boat>(true);
            if (boats == null)
                return;
            foreach (var boat in boats)
            {
                var emb = boat != null ? boat.GetComponent<Embarkable>() : null;
                if (emb == null || emb._slots == null)
                    continue;
                foreach (var kv in emb._slots)
                {
                    if (kv.Key == null || kv.Key.Name != "Knight" || kv.Value == null)
                        continue;
                    var list = kv.Value;
                    while (list.Count > keep)
                        list.RemoveAt(list.Count - 1);
                    RogueLog.Info($"[KingdomRogue][probe] knight slots={list.Count}");
                }
            }
        }

        private static void LogKnightSlots()
        {
            var boats = GameAccess.FindAll<Boat>(true);
            if (boats == null)
                return;
            foreach (var boat in boats)
            {
                var emb = boat != null ? boat.GetComponent<Embarkable>() : null;
                if (emb == null || emb._slots == null)
                    continue;
                foreach (var kv in emb._slots)
                {
                    if (kv.Key == null || kv.Key.Name != "Knight" || kv.Value == null)
                        continue;
                    var list = kv.Value;
                    for (var i = 0; i < list.Count; i++)
                    {
                        var slot = list[i];
                        var who = slot != null && slot.Occupant != null ? slot.Occupant.name : "empty";
                        RogueLog.Info($"[KingdomRogue][probe] knight slot {i} occupied={(slot != null && slot.IsOccupied)} unit={who}");
                    }
                }
            }
        }

        private static void LogBoarded()
        {
            var knights = GameAccess.FindAll<Knight>();
            var on = 0;
            var off = 0;
            if (knights == null)
                return;
            foreach (var k in knights)
            {
                if (k == null)
                    continue;
                var embarkee = k.GetComponent<Embarkee>();
                var boarded = embarkee != null && embarkee.IsEmbarked;
                if (boarded) on++; else off++;
                var coins = HarvestBond.SpecialCoinCount(k);
                var iron = HarvestBond.HasIronSword(k);
                var veteran = _probeVeterans.Contains(k.Pointer);
                RogueLog.Info($"[KingdomRogue][probe] boarded={boarded} coins={coins} iron={iron} veteran={veteran} unit={k.name}");
            }
            RogueLog.Info($"[KingdomRogue][probe] knight boarded={on} left={off}");
            LogKnightSlots();
            LogAssigned();
        }

        private static void LogAssigned()
        {
            var boats = GameAccess.FindAll<Boat>(true);
            var regs = GameAccess.FindAll<EmbarkableRegistrar>(true);
            if (boats == null || regs == null)
                return;
            foreach (var boat in boats)
            {
                var emb = boat != null ? boat.GetComponent<Embarkable>() : null;
                if (emb == null)
                    continue;
                foreach (var reg in regs)
                {
                    if (reg == null)
                        continue;
                    try
                    {
                        var assigned = reg.GetAssignedUnits(emb);
                        var n = assigned != null ? assigned.Count : 0;
                        RogueLog.Info($"[KingdomRogue][probe] assigned count={n}");
                        if (assigned == null)
                            continue;
                        foreach (var embarkee in assigned)
                        {
                            if (embarkee == null)
                                continue;
                            var knight = embarkee.GetComponent<Knight>();
                            var coins = knight != null ? HarvestBond.SpecialCoinCount(knight) : 0;
                            var iron = knight != null && HarvestBond.HasIronSword(knight);
                            var veteran = knight != null && _probeVeterans.Contains(knight.Pointer);
                            RogueLog.Info($"[KingdomRogue][probe] assigned unit={embarkee.name} coins={coins} iron={iron} veteran={veteran}");
                        }
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[KingdomRogue][probe] assigned read failed: " + ex.Message);
                    }
                }
            }
        }

        /// <summary>这张岛没有船时，用灯塔或出航点上现成的生成方法造一艘，好让登船排序真的跑起来。</summary>
        private static void TrySpawnBoat(Lighthouse[] lights, BoatSailPosition[] sails)
        {
            if (lights != null)
            {
                foreach (var light in lights)
                {
                    if (light == null)
                        continue;
                    try
                    {
                        var boat = light.SpawnBoat();
                        RogueLog.Info($"[KingdomRogue][probe] lighthouse SpawnBoat={(boat != null ? boat.name : "null")}");
                        if (boat != null)
                            return;
                    }
                    catch (Exception ex)
                    {
                        RogueLog.Warn("[KingdomRogue][probe] lighthouse SpawnBoat failed: " + ex.Message);
                    }
                }
            }
            if (sails == null)
                return;
            foreach (var sail in sails)
            {
                if (sail == null)
                    continue;
                try
                {
                    var boat = sail.SpawnBoat();
                    RogueLog.Info($"[KingdomRogue][probe] sail SpawnBoat={(boat != null ? boat.name : "null")}");
                    if (boat != null)
                        return;
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("[KingdomRogue][probe] sail SpawnBoat failed: " + ex.Message);
                }
            }
            RogueLog.Info("[KingdomRogue][probe] no lighthouse or sail position spawned a boat");
        }

        /// <summary>
        /// 换人失败之后的下一条路：不调用 Promote，把另一兵种的行为组件和它预制体上的子物体装进宿主的副本。
        /// 只在槽位 3 跑一次，副本放在君主侧面，两秒后销毁。
        /// </summary>
        private static void ImplantTick()
        {
            if (!ProbeImplantOn() || !RunManager.HasRun || !GameAccess.IsPlaying)
                return;
            var key = GameAccess.CampaignKey;
            if (key != "ch0_c2")
            {
                if (!_refused && !string.IsNullOrEmpty(key))
                {
                    _refused = true;
                    RogueLog.Info($"[KingdomRogue][probe] implant refused on {key} (only ch0_c2)");
                }
                return;
            }
            if (!_implantStarted)
            {
                if (++_implantWait < 180)
                    return;
                _implantStarted = true;
                BeginImplant();
            }
            if (_watch.Count == 0 || Time.time < _watch[0].Until)
                return;
            FinishWatch();
        }

        private static void BeginImplant()
        {
            var worker = Prefab("Worker");
            var berserker = Prefab("Berserker");
            var farmer = Prefab("Farmer");
            var pikeman = Prefab("Pikeman");
            LogPrefab("Worker", worker);
            LogPrefab("Berserker", berserker);
            LogPrefab("Farmer", farmer);
            LogPrefab("Pikeman", pikeman);
            var player = GameAccess.MainPlayer();
            var x = player != null ? player.transform.position.x + 3f : 0f;
            var until = Time.time + 4f;
            var go = SpawnClone(worker, x, "berserker-with-goal");
            if (go == null)
                return;
            TryImplantOnto(go, "Worker", "Berserker", berserker, until, player != null ? player.gameObject : null);
        }

        private static Character Prefab(string tag)
        {
            try { return GameAccess.Mgr?.holder?.GetCharacterByTag(tag); }
            catch (Exception ex)
            {
                RogueLog.Warn($"[KingdomRogue][probe] prefab {tag}: {ex.Message}");
                return null;
            }
        }

        private static void LogPrefab(string tag, Character character)
        {
            if (character == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] prefab {tag}=missing");
                return;
            }
            RogueLog.Info($"[KingdomRogue][probe] prefab {tag}={character.name} comps={CompList(character.gameObject)} children={ChildNames(character.transform)}");
        }

        private static void TryImplantOnto(GameObject go, string hostTag, string moduleTag, Character modulePrefab, float until, GameObject goal)
        {
            var id = go.GetInstanceID();
            string err = null;
            var copied = 0;
            Component added = null;
            try { go.SetActive(false); }
            catch (Exception ex) { err = Join(err, "deactivate " + ex.Message); }
            try
            {
                added = moduleTag switch
                {
                    "Worker" => go.AddComponent<Worker>(),
                    "Berserker" => go.AddComponent<Berserker>(),
                    "Farmer" => go.AddComponent<Farmer>(),
                    "Pikeman" => go.AddComponent<Pikeman>(),
                    _ => null
                };
            }
            catch (Exception ex) { err = Join(err, "add " + ex.Message); }
            try
            {
                copied = CopyProps(ModuleSource(modulePrefab, moduleTag), added);
            }
            catch (Exception ex) { err = Join(err, "copy " + ex.Message); }
            try
            {
                if (added is Berserker b) WireBerserker(go, b);
                else if (added is Worker w) WireWorker(go, w);
                else if (added is Farmer f) WireFarmer(go, f);
                else if (added is Pikeman p) WirePikeman(go, p);
            }
            catch (Exception ex) { err = Join(err, "wire " + ex.Message); }
            try { DisableKind(go, hostTag); }
            catch (Exception ex) { err = Join(err, "disable " + ex.Message); }
            if (added is Berserker aimed && goal != null)
            {
                aimed.pseudoTarget = goal;
                try
                {
                    var mover = go.GetComponent<Mover>();
                    if (mover != null)
                        mover.SetGoal(goal.transform.position.x, 2f);
                    RogueLog.Info($"[KingdomRogue][probe] goal set x={goal.transform.position.x:F0} mover={(mover != null)}");
                }
                catch (Exception ex) { err = Join(err, "goal " + ex.Message); }
            }
            try { go.SetActive(true); }
            catch (Exception ex) { err = Join(err, "activate " + ex.Message); }
            var same = go != null && go.GetInstanceID() == id;
            RogueLog.Info($"[KingdomRogue][probe] implant {moduleTag} onto {hostTag} #{id} added={(added != null)} copied={copied} sameObject={same} alive={(go != null)} missing={Missing(added)} err={(err ?? "none")}");
            if (go != null)
                _watch.Add(new ImplantWatch { Go = go, Id = id, Label = $"{moduleTag}-on-{hostTag}", Until = until, StartX = go.transform.position.x });
        }

        /// <summary>不添加第二套行为，只把狂战士的攻击数值写进工匠自己已经有的攻击字段。</summary>
        private static void CopyWorkerAttack(Character workerPrefab, Character berserkerPrefab, float x, float until)
        {
            var go = SpawnClone(workerPrefab, x, "worker-own-attack");
            var zerk = berserkerPrefab != null ? berserkerPrefab.GetComponent<Berserker>() : null;
            var worker = go != null ? go.GetComponent<Worker>() : null;
            if (go == null || worker == null || zerk == null)
            {
                RogueLog.Info("[KingdomRogue][probe] worker-own-attack skipped");
                if (go != null)
                    UnityEngine.Object.Destroy(go);
                return;
            }
            var id = go.GetInstanceID();
            try
            {
                worker.canAttack = true;
                worker._forceAttack = true;
                worker.attackDamage = zerk.attackDamage;
                worker.attackCooldown = zerk.attackCooldown;
                if (zerk.enemySightRange > 0f)
                    worker.attackRange = zerk.enemySightRange;
                RogueLog.Info($"[KingdomRogue][probe] worker-own-attack #{id} sameObject={go.GetInstanceID() == id} canAttack={worker.canAttack} force={worker._forceAttack} dmg={worker.attackDamage} cd={worker.attackCooldown} range={worker.attackRange}");
                _watch.Add(new ImplantWatch { Go = go, Id = id, Label = "worker-own-attack", Until = until });
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue][probe] worker-own-attack failed: " + ex.Message);
                UnityEngine.Object.Destroy(go);
            }
        }

        /// <summary>原版药水入口是私有的。在副本上对场上的工具各试一次，看会不会换成新对象。</summary>
        private static void TryPotion(Character workerPrefab, float x)
        {
            var go = SpawnClone(workerPrefab, x, "potion");
            var worker = go != null ? go.GetComponent<Worker>() : null;
            if (worker == null)
            {
                RogueLog.Info("[KingdomRogue][probe] potion skipped, no worker clone");
                if (go != null)
                    UnityEngine.Object.Destroy(go);
                return;
            }
            var method = AccessTools.Method(typeof(Worker), "TryPickupBerserkerTool");
            if (method == null)
            {
                RogueLog.Warn("[KingdomRogue][probe] potion method missing");
                UnityEngine.Object.Destroy(go);
                return;
            }
            var tools = GameAccess.FindAll<DroppableTool>();
            RogueLog.Info($"[KingdomRogue][probe] potion tools={tools.Length}");
            var tried = 0;
            var id = go.GetInstanceID();
            foreach (var tool in tools)
            {
                if (tool == null || tried >= 6)
                    continue;
                tried++;
                try
                {
                    var ok = (bool)method.Invoke(worker, new object[] { tool });
                    var after = worker != null ? worker.gameObject : null;
                    RogueLog.Info($"[KingdomRogue][probe] potion tool={tool.name} ok={ok} sameObject={(after != null && after.GetInstanceID() == id)} after={(after != null ? after.name : "destroyed")}");
                    if (ok)
                        break;
                }
                catch (Exception ex)
                {
                    RogueLog.Warn($"[KingdomRogue][probe] potion tool={tool.name} threw: {ex.Message}");
                    break;
                }
            }
            if (tried == 0)
                RogueLog.Info("[KingdomRogue][probe] potion not called: no tool on this island");
            if (go != null)
                UnityEngine.Object.Destroy(go);
        }

        /// <summary>把模块预制体的直接子物体复制到宿主副本上，随后关掉上面的行为，只看能不能挂住。</summary>
        private static void CopyChildren(string hostTag, string moduleTag, Character hostPrefab, Character modulePrefab, float x, float until)
        {
            if (modulePrefab == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] children {moduleTag}-> {hostTag} skipped, no module prefab");
                return;
            }
            var go = SpawnClone(hostPrefab, x, $"children-{moduleTag}-on-{hostTag}");
            if (go == null)
                return;
            var id = go.GetInstanceID();
            var copied = new List<string>();
            var n = 0;
            foreach (var child in modulePrefab.transform)
            {
                if (n >= 8)
                    break;
                var src = child as Transform;
                if (src == null)
                    continue;
                n++;
                try
                {
                    var copy = UnityEngine.Object.Instantiate(src.gameObject, go.transform);
                    copy.name = src.name;
                    foreach (var b in copy.GetComponentsInChildren<Behaviour>(true))
                    {
                        if (b != null)
                            b.enabled = false;
                    }
                    copied.Add(src.name + ":" + CompList(copy));
                }
                catch (Exception ex)
                {
                    copied.Add(src.name + " FAIL " + ex.Message);
                }
            }
            RogueLog.Info($"[KingdomRogue][probe] children {moduleTag} onto {hostTag} #{id} sameObject={go.GetInstanceID() == id} n={copied.Count} [{string.Join(" | ", copied)}]");
            _watch.Add(new ImplantWatch { Go = go, Id = id, Label = $"children-{moduleTag}-on-{hostTag}", Until = until });
        }

        private static GameObject SpawnClone(Character src, float x, string label)
        {
            if (src == null)
            {
                RogueLog.Info($"[KingdomRogue][probe] implant spawn {label} skipped, no prefab");
                return null;
            }
            try
            {
                var pos = new Vector3(x, GameAccess.GroundY() + 0.5f, 0.01f);
                var go = Pool.SpawnOrInstantiateGO(src.gameObject, pos, Quaternion.identity, null);
                if (go == null)
                {
                    RogueLog.Info($"[KingdomRogue][probe] implant spawn {label} returned null");
                    return null;
                }
                var parent = GameAccess.GameLayer();
                if (parent != null)
                    go.transform.SetParent(parent, true);
                return go;
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"[KingdomRogue][probe] implant spawn {label} failed: {ex.Message}");
                return null;
            }
        }

        private static Component ModuleSource(Character prefab, string tag)
        {
            if (prefab == null)
                return null;
            return tag switch
            {
                "Worker" => prefab.GetComponent<Worker>(),
                "Berserker" => prefab.GetComponent<Berserker>(),
                "Farmer" => prefab.GetComponent<Farmer>(),
                "Pikeman" => prefab.GetComponent<Pikeman>(),
                _ => null
            };
        }

        /// <summary>把预制体上已经填好的引用抄到刚加上的组件。身体自己的移动、钱包和生命随后会再写回副本。</summary>
        private static int CopyProps(object src, object dst)
        {
            if (src == null || dst == null)
                return 0;
            var n = 0;
            foreach (var prop in src.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0)
                    continue;
                if (prop.Name is "name" or "tag" or "hideFlags" or "gameObject" or "transform" or "enabled")
                    continue;
                try
                {
                    var value = prop.GetValue(src);
                    if (value == null)
                        continue;
                    prop.SetValue(dst, value);
                    n++;
                }
                catch
                {
                    // 有的属性只是给序列化用，运行时写不进去。
                }
            }
            return n;
        }

        private static void WireBerserker(GameObject go, Berserker b)
        {
            var character = go.GetComponent<Character>();
            var mover = go.GetComponent<Mover>();
            var damageable = go.GetComponent<Damageable>();
            var wallet = go.GetComponent<Wallet>();
            var buffable = go.GetComponent<Buffable>();
            var body = go.GetComponent<Rigidbody2D>();
            var scanner = go.GetComponent<Scanner>();
            if (character != null) b.character = character;
            if (mover != null) b.mover = mover;
            if (damageable != null) b.damageable = damageable;
            if (wallet != null) b.wallet = wallet;
            if (buffable != null) b.buffable = buffable;
            if (body != null) b.rigidbody2d = body;
            if (scanner != null) b.enemyScanner = scanner;
        }

        private static void WireWorker(GameObject go, Worker w)
        {
            var character = go.GetComponent<Character>();
            var mover = go.GetComponent<Mover>();
            var damageable = go.GetComponent<Damageable>();
            var wallet = go.GetComponent<Wallet>();
            var buffable = go.GetComponent<Buffable>();
            var body = go.GetComponent<Rigidbody2D>();
            var scanner = go.GetComponent<Scanner>();
            if (character != null) w._character = character;
            if (mover != null) w._mover = mover;
            if (damageable != null) w._damageable = damageable;
            if (wallet != null) w._wallet = wallet;
            if (buffable != null) w._buffable = buffable;
            if (body != null) w._rigidbody = body;
            if (scanner != null) w._enemyScanner = scanner;
        }

        private static void WireFarmer(GameObject go, Farmer f)
        {
            var character = go.GetComponent<Character>();
            var mover = go.GetComponent<Mover>();
            var damageable = go.GetComponent<Damageable>();
            var wallet = go.GetComponent<Wallet>();
            var buffable = go.GetComponent<Buffable>();
            var body = go.GetComponent<Rigidbody2D>();
            var scanner = go.GetComponent<Scanner>();
            if (character != null) f._character = character;
            if (mover != null) f._mover = mover;
            if (damageable != null) f._damageable = damageable;
            if (wallet != null) f._wallet = wallet;
            if (buffable != null) f._buffable = buffable;
            if (body != null) f._rigidbody = body;
            if (scanner != null) f._enemyScanner = scanner;
        }

        private static void WirePikeman(GameObject go, Pikeman p)
        {
            var character = go.GetComponent<Character>();
            var damageable = go.GetComponent<Damageable>();
            var buffable = go.GetComponent<Buffable>();
            var sprite = go.GetComponent<SpriteRenderer>();
            var scanner = go.GetComponent<Scanner>();
            if (character != null) p._character = character;
            if (damageable != null) p._damageable = damageable;
            if (buffable != null) p._buffable = buffable;
            if (sprite != null) p._spriteRenderer = sprite;
            if (scanner != null) p._enemyScanner = scanner;
        }

        private static string Missing(Component added)
        {
            if (added == null)
                return "no-component";
            if (added is Berserker b)
                return Nulls(("character", b.character), ("mover", b.mover), ("damageable", b.damageable), ("fsm", b.fsm), ("wallet", b.wallet));
            if (added is Worker w)
                return Nulls(("character", w._character), ("mover", w._mover), ("damageable", w._damageable), ("wallet", w._wallet));
            if (added is Farmer f)
                return Nulls(("character", f._character), ("mover", f._mover), ("damageable", f._damageable));
            if (added is Pikeman p)
                return Nulls(("character", p._character), ("damageable", p._damageable), ("pike", p._pikeHead));
            return "unknown";
        }

        private static string Nulls(params (string name, object value)[] fields)
        {
            var missing = new List<string>();
            foreach (var f in fields)
                if (f.value == null)
                    missing.Add(f.name);
            return missing.Count == 0 ? "none" : string.Join(",", missing);
        }

        private static void DisableKind(GameObject go, string tag)
        {
            Behaviour b = tag switch
            {
                "Worker" => go.GetComponent<Worker>(),
                "Berserker" => go.GetComponent<Berserker>(),
                "Farmer" => go.GetComponent<Farmer>(),
                "Pikeman" => go.GetComponent<Pikeman>(),
                _ => null
            };
            if (b != null)
                b.enabled = false;
        }

        private static string CompList(GameObject go)
        {
            if (go == null)
                return "none";
            var names = new List<string>();
            foreach (var c in go.GetComponents<Component>())
                names.Add(c == null ? "null" : c.GetType().Name);
            return names.Count == 0 ? "none" : string.Join("+", names);
        }

        private static string ChildNames(Transform root)
        {
            if (root == null || root.childCount == 0)
                return "none";
            var names = new List<string>();
            foreach (var child in root)
            {
                var t = child as Transform;
                if (t != null)
                    names.Add(t.name);
            }
            return names.Count == 0 ? "none" : string.Join(",", names);
        }

        private static string Join(string left, string right) => string.IsNullOrEmpty(left) ? right : left + " | " + right;

        private static void FinishWatch()
        {
            foreach (var w in _watch)
            {
                var go = w.Go;
                if (go == null)
                {
                    RogueLog.Info($"[KingdomRogue][probe] implant later {w.Label} #{w.Id} destroyed");
                    continue;
                }
                var b = go.GetComponent<Berserker>();
                var worker = go.GetComponent<Worker>();
                var state = "no-berserker";
                if (b != null)
                {
                    try { state = b.enabled + " " + (b.fsm != null ? b.fsm.PrintCurrent() : "no-fsm"); }
                    catch (Exception ex) { state = "err " + ex.Message; }
                }
                var attack = worker != null ? $" workerEnabled={worker.enabled} canAttack={worker.canAttack} state={worker.attackState}" : "";
                RogueLog.Info($"[KingdomRogue][probe] implant later {w.Label} #{w.Id} sameObject={go.GetInstanceID() == w.Id} active={go.activeInHierarchy} x={go.transform.position.x:F0} dx={go.transform.position.x - w.StartX:F1} berserker={state}{attack}");
                UnityEngine.Object.Destroy(go);
            }
            _watch.Clear();
        }

        public static void Patch(Harmony harmony)
        {
            var campaign = AccessTools.PropertyGetter(typeof(GlobalSaveData), "currentCampaign");
            if (campaign != null)
                harmony.Patch(campaign, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(CampaignIndex_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] currentCampaign getter not found");

            var shoot = AccessTools.Method(typeof(Archer), "FireArrow", new[] { typeof(int), typeof(bool) });
            if (shoot != null)
                harmony.Patch(shoot, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(PlayerShoot_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] Archer.FireArrow not found");
            var hunt = AccessTools.Method(typeof(Archer), "Shoot");
            if (hunt != null)
                harmony.Patch(hunt, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(PlayerShoot_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] Archer.Shoot not found");

            var score = AccessTools.Method(typeof(EmbarkableRegistrar), "CalculateEmbarkeeScore");
            if (score != null)
                harmony.Patch(score, postfix: new HarmonyMethod(typeof(FeasibilityProbe), nameof(Score_Postfix)));
            else
                RogueLog.Warn("[KingdomRogue][probe] CalculateEmbarkeeScore not found");
        }

        private static int _shotId, _shotFrame;

        private static GameObject AimOf(Archer archer)
        {
            if (archer._shootingTarget != null)
                return archer._shootingTarget;
            return archer._huntingTarget;
        }

        private static void FireExtra(Archer archer, int count, string why)
        {
            var attack = archer.ActiveArrowAttack;
            var target = AimOf(archer);
            if (attack == null || target == null || count <= 0)
            {
                if (count > 0)
                    RogueLog.Info($"[elite] {archer.name} extra shots={count} skipped (attack={attack != null} target={target != null})");
                return;
            }
            for (var i = 0; i < count; i++)
            {
                _extraDepth++;
                try { attack.FireArrow(archer.gameObject, target, false, false, false); }
                catch (Exception ex) { RogueLog.Warn("[elite] extra shot failed: " + ex.Message); }
                finally { _extraDepth--; }
            }
            RogueLog.Info($"[elite] {archer.name} extra shots={count} ({why})");
        }

        private static void PlayerShoot_Postfix(Archer __instance)
        {
            if (_extraDepth > 0 || __instance == null)
                return;
            var id = __instance.GetInstanceID();
            if (_shotId == id && _shotFrame == Time.frameCount)
                return;
            _shotId = id;
            _shotFrame = Time.frameCount;
            Promotions.OnArrow(__instance);
            var eliteShots = Promotions.EliteExtraShots(__instance);
            if (eliteShots > 0)
                FireExtra(__instance, eliteShots, "elite");
            var stats = RunManager.HasRun ? RunManager.Stats : null;
            if (eliteShots >= 0)
                return;
            var probe = ProbeArrowOn() && OnTestSlot();
            var paidCard = stats != null && stats.PaidExtraArrow;
            var freeCard = stats != null && stats.ExtraArrowChance > 0f && UnityEngine.Random.value < stats.ExtraArrowChance;
            if (!probe && !paidCard && !freeCard)
                return;
            var attack = __instance.ActiveArrowAttack;
            var target = AimOf(__instance);
            if (attack == null || target == null)
                return;
            string pocket = null;
            var mainBefore = 0;
            var mainAfter = 0;
            if (paidCard || (probe && !freeCard))
            {
                var main = GameAccess.MainPlayer();
                mainBefore = GameAccess.Coins(main);
                pocket = TakeShotCoin(__instance);
                mainAfter = GameAccess.Coins(main);
                if (pocket == null && !freeCard)
                {
                    if (_extraLogs < 16)
                    {
                        _extraLogs++;
                        RogueLog.Info($"[probe] no extra arrow, no coin in archer/treasury/spare, main {mainBefore}->{mainAfter}");
                    }
                    return;
                }
            }
            _extraDepth++;
            try
            {
                attack.FireArrow(__instance.gameObject, target, false, false, false);
                if (_extraLogs < 24)
                {
                    _extraLogs++;
                    if (paidCard || pocket != null)
                        RogueLog.Info($"[probe] extra arrow from {__instance.name} -> {target.name} paid={pocket ?? "free"} main {mainBefore}->{mainAfter}");
                    else
                        RogueLog.Info($"[probe] extra arrow from {__instance.name} -> {target.name} paid=free main {mainBefore}->{mainAfter}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[probe] extra arrow failed: " + ex.Message);
            }
            finally
            {
                _extraDepth--;
            }
        }

        /// <summary>弓手钱袋，然后国库，然后备用钱袋。不扣君主主钱袋。</summary>
        private static bool _seededArcher;

        private static string TakeShotCoin(Archer archer)
        {
            var wallet = archer.Wallet;
            // 探针才塞 1 枚方便测扣款；正式金矢卡（PaidExtraArrow）不能自动塞钱，否则 T7「没钱不多射」会测不出来。
            if (ProbeArrowOn() && !_seededArcher && wallet != null && wallet.Coins <= 0)
            {
                wallet.AddCurrency(CurrencyType.Coins, 1);
                _seededArcher = true;
            }
            if (wallet != null && wallet.Coins > 0)
            {
                wallet.RemoveCurrency(CurrencyType.Coins, 1);
                return "archer";
            }
            if (TreasuryBank.TrySpend(1))
                return "treasury";
            var run = RunManager.Run;
            if (run != null && run.SpareCoins > 0)
            {
                run.SpareCoins--;
                if (run.SpareFrom0 > 0)
                    run.SpareFrom0--;
                else if (run.SpareFrom1 > 0)
                    run.SpareFrom1--;
                return "spare";
            }
            return null;
        }

        private static void Score_Postfix(EmbarkableRegistrar __instance, int embarkeeIndex, int slotIndex, ref int __result)
        {
            if (!ProbeEmbarkOn() || !OnTestSlot() || __instance == null)
                return;
            try
            {
                var list = __instance._tempUnitCache;
                if (list == null || embarkeeIndex < 0 || embarkeeIndex >= list.Count)
                    return;
                var embarkee = list[embarkeeIndex];
                var go = embarkee != null ? embarkee.gameObject : null;
                var knight = go != null ? go.GetComponent<Knight>() : null;
                var coins = knight != null ? HarvestBond.SpecialCoinCount(knight) : 0;
                var iron = knight != null && HarvestBond.HasIronSword(knight);
                var veteran = knight != null && BoardingPriority.IsVeteran(knight);
                if (_embarkLogs < 40)
                {
                    _embarkLogs++;
                    RogueLog.Info($"[KingdomRogue][probe] embark idx={embarkeeIndex} slot={slotIndex} score={__result} coins={coins} iron={iron} veteran={veteran} unit={(go != null ? go.name : "?")}");
                }
            }
            catch (Exception ex)
            {
                RogueLog.Warn("[KingdomRogue][probe] embark score failed: " + ex.Message);
            }
        }
    }
}
