using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Attributes;
using KingdomRogue.Core;
using KingdomRogue.Data;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 老兵传承的层数写在单位身上，并另存一份到本局。外观只在层数变化、登岛、读档和刷新时改，不每帧搜全图。
    /// 普通单位从原色慢慢变红。精英沿用金色叠层，再慢慢变成金红。体型每层 +5%。
    /// </summary>
    [RegisterTypeInIl2Cpp]
    public class VeteranLook : MonoBehaviour
    {
        private static readonly Color Red = new(1f, 0.22f, 0.18f, 1f);
        private static int _wait;
        private static int _tries;
        private static int _granted;
        private static int _markedLand = int.MinValue;
        private static List<(GameObject go, int slot)> _broad;
        private static readonly List<GameObject> Arrived = new();

        private SpriteRenderer _source;
        private SpriteRenderer _body;
        private Sprite _sprite;
        private bool _flipX;
        private bool _flipY;
        private int _order = int.MinValue;
        private int _layer = int.MinValue;
        private int _stacks;
        private int _id;

        public VeteranLook(IntPtr ptr) : base(ptr) { }

        public static int BlendSteps(int stacks) => Mathf.Max(0, stacks);

        /// <summary>0 层不变，层数越高越接近目标色，但不会一下变满。</summary>
        public static float Blend(int stacks) => stacks <= 0 ? 0f : stacks / (stacks + 6f);

        public static int StacksOf(GameObject go)
        {
            if (go == null)
                return 0;
            var look = go.GetComponent<VeteranLook>();
            return look != null ? look._stacks : 0;
        }

        public static bool InSquad(GameObject go)
        {
            if (go == null)
                return false;
            try
            {
                var archer = go.GetComponent<Archer>();
                if (archer != null && archer.HasKnight() && archer._knight != null)
                    return true;
                var knight = go.GetComponent<Knight>();
                if (knight != null && BoardingPriority.FollowsMonarch(knight))
                    return true;
            }
            catch { return false; }
            return false;
        }

        public const int MaxStacks = 5;

        public static int Cap()
        {
            var n = RunManager.HasRun ? RunManager.Run.Stacks("voy_veterans") : 0;
            return n <= 0 ? 0 : 15;
        }

        public static void RememberPassengers()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            run.PendingSailors ??= new List<PendingSailor>();
            run.PendingSailors.Clear();
            run.AwaitingSailorLand = true;
            _tries = 0;
            _wait = 0;
            _granted = 0;
            _broad = null;
            Arrived.Clear();
            var land = GameAccess.CurrentLand;
            var snapped = new HashSet<ElitePerson>();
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
                        var person = slot.Occupant;
                        var go = person != null ? person.gameObject : null;
                        if (go == null)
                            continue;
                        var embarkee = go.GetComponent<Embarkee>();
                        var look = go.GetComponent<VeteranLook>();
                        run.PendingSailors.Add(new PendingSailor
                        {
                            Kind = KindOf(go),
                            Slot = embarkee != null && embarkee.SlotID >= 0 ? embarkee.SlotID : i,
                            Stacks = look != null ? look._stacks : 0,
                            VeteranId = look != null ? look._id : 0,
                            InSquad = InSquad(go),
                            School = Promotions.PromotedSchool(go),
                            X = go.transform.position.x,
                            Land = land,
                        });
                        if (!string.IsNullOrEmpty(run.PendingSailors[run.PendingSailors.Count - 1].School))
                            SnapElite(run, run.PendingSailors[run.PendingSailors.Count - 1], snapped);
                    }
                }
            }
            RogueLog.Info($"[veteran] remembered {run.PendingSailors.Count} passengers, waiting for the next land");
        }

        /// <summary>调试模拟登岛：把场上现有单位记成随船人员。只在按下模拟键时搜一次。</summary>
        public static void RememberLiveUnits()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            run.PendingSailors ??= new List<PendingSailor>();
            run.PendingSailors.Clear();
            run.AwaitingSailorLand = true;
            _tries = 0;
            _wait = 0;
            _granted = 0;
            _broad = null;
            Arrived.Clear();
            var land = GameAccess.CurrentLand;
            void Add(GameObject go)
            {
                if (go == null)
                    return;
                var look = go.GetComponent<VeteranLook>();
                run.PendingSailors.Add(new PendingSailor
                {
                    Kind = KindOf(go),
                    Slot = run.PendingSailors.Count,
                    Stacks = look != null ? look._stacks : 0,
                    VeteranId = look != null ? look._id : 0,
                    InSquad = InSquad(go),
                    School = Promotions.PromotedSchool(go),
                    X = go.transform.position.x,
                    Land = land,
                });
            }
            foreach (var u in GameAccess.FindAll<Archer>())
                Add(u != null ? u.gameObject : null);
            foreach (var u in GameAccess.FindAll<Knight>())
                Add(u != null ? u.gameObject : null);
            foreach (var u in GameAccess.FindAll<Worker>())
                Add(u != null ? u.gameObject : null);
            foreach (var u in GameAccess.FindAll<Farmer>())
                Add(u != null ? u.gameObject : null);
            foreach (var u in GameAccess.FindAll<Pikeman>())
                Add(u != null ? u.gameObject : null);
            RogueLog.Info($"[veteran] debug remembered {run.PendingSailors.Count} live units");
        }

        /// <summary>登岛后把出航记录套到新生成的乘客身上。旧岛也加层，每人最多 <see cref="MaxStacks"/> 层。</summary>
        public static void OnLanded(bool newLand)
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            run.AwaitingSailorLand = false;
            var list = run.PendingSailors;
            if (list == null || list.Count == 0)
            {
                var emptyCap = Cap();
                var emptyLand = GameAccess.CurrentLand;
                run.VeteranLands ??= new HashSet<int>();
                // 没拿老兵传承时 Cap=0，不记岛，后选卡再登这座旧岛仍可触发。
                // 已经拿了这张卡时，没有随船单位也要把这座岛记成已触发。
                if (emptyCap > 0 && run.VeteranLands.Contains(emptyLand))
                    RogueLog.Info($"[veteran] land {emptyLand} already triggered, no new stacks");
                else if (emptyCap > 0)
                {
                    run.VeteranLands.Add(emptyLand);
                    RunManager.MarkDirty();
                    RogueLog.Info($"[veteran] land {emptyLand} first trigger, cap={emptyCap}");
                    RogueLog.Info($"[veteran] plan grant=0 cap={emptyCap} eligible=0");
                }
                return;
            }
            foreach (var sailor in list)
                if (sailor != null)
                    sailor.Grant = false;
            _ = newLand;
            var cap = Cap();
            var land = GameAccess.CurrentLand;
            run.VeteranLands ??= new HashSet<int>();
            var already = cap > 0 && run.VeteranLands.Contains(land);
            if (cap > 0 && !already)
            {
                run.VeteranLands.Add(land);
                _markedLand = land;
            }
            else
                _markedLand = int.MinValue;
            if (already)
                RogueLog.Info($"[veteran] land {land} already triggered, no new stacks");
            else if (cap > 0)
                RogueLog.Info($"[veteran] land {land} first trigger, cap={cap}");
            if (cap > 0 && !already)
            {
                var eligible = new List<PendingSailor>();
                foreach (var sailor in list)
                    if (sailor != null && !sailor.InSquad && sailor.Stacks < MaxStacks)
                        eligible.Add(sailor);
                eligible.Sort((a, b) =>
                {
                    var elite = (string.IsNullOrEmpty(b.School) ? 0 : 1) - (string.IsNullOrEmpty(a.School) ? 0 : 1);
                    if (elite != 0)
                        return elite;
                    return b.Stacks - a.Stacks;
                });
                var give = Math.Min(cap, eligible.Count);
                for (var i = 0; i < give; i++)
                    eligible[i].Grant = true;
                RogueLog.Info($"[veteran] plan grant={give} cap={cap} eligible={eligible.Count}");
            }
            _tries = 0;
            _wait = 20;
            if (TryApply(false))
                Finish(run);
        }

        /// <summary>乘客刚生成时先记住这些人。还没登岛就先不套外观。</summary>
        public static void Poke()
        {
            NoteArrived();
            _wait = 20;
            Tick();
        }

        public static void Tick()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            if (run.AwaitingSailorLand)
                return;
            var list = run.PendingSailors;
            if (list == null || list.Count == 0)
                return;
            if (++_wait < 20)
                return;
            _wait = 0;
            if (TryApply(_tries >= 12))
                Finish(run);
            else if (++_tries >= 40)
            {
                RogueLog.Info("[veteran] arrival gave up sailors=" + list.Count);
                if (_granted == 0 && _markedLand != int.MinValue)
                {
                    run.VeteranLands?.Remove(_markedLand);
                    RogueLog.Info($"[veteran] land {_markedLand} unmarked because no passenger received a stack");
                    RunManager.MarkDirty();
                }
                _markedLand = int.MinValue;
                list.Clear();
                Arrived.Clear();
                _broad = null;
                _tries = 0;
            }
        }

        public static void AddStack(GameObject go)
        {
            if (go == null)
                return;
            var look = go.GetComponent<VeteranLook>();
            SetStacks(go, StacksOf(go) + 1, look != null ? look._id : 0);
        }

        public static void SetStacks(GameObject go, int stacks, int id)
        {
            if (go == null || stacks <= 0 || !RunManager.HasRun)
                return;
            var look = go.GetComponent<VeteranLook>() ?? go.AddComponent<VeteranLook>();
            look._stacks = Mathf.Min(MaxStacks, stacks);
            if (look._id == 0)
            {
                if (id > 0)
                    look._id = id;
                else
                {
                    RunManager.Run.VeteranNextId++;
                    look._id = RunManager.Run.VeteranNextId;
                }
            }
            look.Show();
            Upsert(look, go);
            RogueLog.Info($"[veteran] stack {go.name} id={look._id} stacks={look._stacks} elite={Promotions.IsPromoted(go)} scale={1f + 0.05f * look._stacks:0.00} blend={Blend(look._stacks):0.00}");
        }

        private static void SnapElite(RunState run, PendingSailor sailor, HashSet<ElitePerson> used)
        {
            if (run?.ElitePeople == null || sailor == null || string.IsNullOrEmpty(sailor.School))
                return;
            ElitePerson best = null;
            var bestDist = 200f;
            foreach (var person in run.ElitePeople)
            {
                if (person == null || used.Contains(person) || person.Land != sailor.Land || person.School != sailor.School)
                    continue;
                var dist = Mathf.Abs(person.X - sailor.X);
                if (dist >= bestDist)
                    continue;
                bestDist = dist;
                best = person;
            }
            if (best == null)
                return;
            best.X = sailor.X;
            used.Add(best);
        }

        private static void NoteArrived()
        {
            var found = new List<GameObject>();
            foreach (var embarkee in GameAccess.FindAll<Embarkee>())
            {
                if (embarkee == null || !embarkee.IsEmbarked || embarkee.gameObject == null)
                    continue;
                found.Add(embarkee.gameObject);
            }
            if (found.Count == 0)
                return;
            Arrived.Clear();
            Arrived.AddRange(found);
            RogueLog.Info($"[veteran] noted {found.Count} passengers on the boat");
        }

        private static List<(GameObject go, int slot)> Candidates(bool broad)
        {
            var list = new List<(GameObject go, int slot)>();
            var seen = new HashSet<GameObject>();
            void Add(GameObject go, int slot)
            {
                if (go == null || !seen.Add(go))
                    return;
                list.Add((go, slot));
            }
            foreach (var go in Arrived)
            {
                if (go == null)
                    continue;
                var embarkee = go.GetComponent<Embarkee>();
                Add(go, embarkee != null ? embarkee.SlotID : -1);
            }
            foreach (var embarkee in GameAccess.FindAll<Embarkee>())
            {
                if (embarkee == null || !embarkee.IsEmbarked || embarkee.gameObject == null)
                    continue;
                Add(embarkee.gameObject, embarkee.SlotID);
            }
            if (!broad)
                return list;
            if (_broad == null)
                _broad = NearBoat();
            foreach (var item in _broad)
                Add(item.go, item.slot);
            return list;
        }

        /// <summary>登岛生成的人往往已经不是 IsEmbarked。松匹配时按离船远近补一次，只搜这一次。</summary>
        private static List<(GameObject go, int slot)> NearBoat()
        {
            var list = new List<(GameObject go, int slot, float dist)>();
            var boatX = float.NaN;
            var boat = GameAccess.FindAll<Boat>();
            if (boat != null)
                foreach (var b in boat)
                    if (b != null)
                    {
                        boatX = b.transform.position.x;
                        break;
                    }
            // 登岛后船可能还没出现。没有船时用出航点或君主位置，避免按 x=0 去找人。
            if (float.IsNaN(boatX))
            {
                foreach (var sail in GameAccess.FindAll<BoatSailPosition>())
                {
                    if (sail == null)
                        continue;
                    boatX = sail.transform.position.x;
                    break;
                }
            }
            if (float.IsNaN(boatX))
            {
                var player = GameAccess.MainPlayer();
                boatX = player != null ? player.transform.position.x : 0f;
            }
            void AddNear<T>() where T : Component
            {
                foreach (var u in GameAccess.FindAll<T>())
                {
                    if (u == null)
                        continue;
                    var dist = Mathf.Abs(u.transform.position.x - boatX);
                    if (dist > 18f)
                        continue;
                    list.Add((u.gameObject, -1, dist));
                }
            }
            AddNear<Archer>();
            AddNear<Knight>();
            AddNear<Worker>();
            AddNear<Farmer>();
            AddNear<Pikeman>();
            list.Sort((a, b) => a.dist.CompareTo(b.dist));
            var plain = new List<(GameObject go, int slot)>();
            foreach (var item in list)
                plain.Add((item.go, item.slot));
            RogueLog.Info($"[veteran] broad candidates={plain.Count} near boat x={boatX:0}");
            return plain;
        }

        private static bool TryApply(bool loose)
        {
            var run = RunManager.Run;
            var sailors = run.PendingSailors;
            if (sailors == null || sailors.Count == 0)
                return true;
            var pool = new Dictionary<string, List<GameObject>>();
            foreach (var (go, slot) in Candidates(loose))
            {
                var key = loose ? KindOf(go) : KindOf(go) + "#" + slot;
                if (!pool.TryGetValue(key, out var found))
                {
                    found = new List<GameObject>();
                    pool[key] = found;
                }
                found.Add(go);
            }
            var plan = new List<(PendingSailor sailor, GameObject go)>();
            var taken = new HashSet<GameObject>();
            var missed = 0;
            foreach (var sailor in sailors)
            {
                if (sailor == null)
                    continue;
                var key = loose ? sailor.Kind : sailor.Kind + "#" + sailor.Slot;
                if (!pool.TryGetValue(key, out var found))
                {
                    if (!loose)
                        return false;
                    missed++;
                    continue;
                }
                GameObject pick = null;
                foreach (var go in found)
                {
                    if (go == null || taken.Contains(go))
                        continue;
                    pick = go;
                    break;
                }
                if (pick == null)
                {
                    if (!loose)
                        return false;
                    missed++;
                    continue;
                }
                taken.Add(pick);
                plan.Add((sailor, pick));
            }
            if (plan.Count == 0)
                return false;
            if (missed > 0)
                RogueLog.Info($"[veteran] partial match applied={plan.Count} missed={missed}");
            var usedElite = new HashSet<ElitePerson>();
            foreach (var (sailor, go) in plan)
            {
                if (!string.IsNullOrEmpty(sailor.School))
                    Promotions.CarryElite(go, sailor.School, sailor.Land, sailor.X, usedElite);
                var stacks = Mathf.Min(MaxStacks, sailor.Stacks + (sailor.Grant ? 1 : 0));
                if (stacks > 0)
                    SetStacks(go, stacks, sailor.VeteranId);
                if (sailor.Grant)
                    _granted++;
                RogueLog.Info($"[veteran] arrive {go.name} kind={sailor.Kind} slot={sailor.Slot} stacks={stacks} school={sailor.School} grant={sailor.Grant} loose={loose}");
            }
            return true;
        }

        private static void Finish(RunState run)
        {
            var granted = _granted;
            _granted = 0;
            _tries = 0;
            _markedLand = int.MinValue;
            run.PendingSailors?.Clear();
            Arrived.Clear();
            _broad = null;
            run.AwaitingSailorLand = false;
            RogueLog.Info($"[veteran] arrival done granted={granted}");
            if (granted > 0)
                RunManager.Push($"老兵传承：{granted} 名随船单位各加 1 层老兵", RunManager.SchoolColor(School.Voyage), 8f);
            RunManager.MarkDirty();
        }

        /// <summary>读档或刷新时按存档把层数认回到人身上。同一帧只做这一次搜索。</summary>
        public static void Restore()
        {
            if (!RunManager.HasRun)
                return;
            var run = RunManager.Run;
            run.VeteranBuffs ??= new List<VeteranBuffRecord>();
            if (run.VeteranBuffs.Count == 0)
                return;
            var land = GameAccess.CurrentLand;
            var used = new HashSet<int>();
            RestoreKind<Archer>(run, land, "Archer", used);
            RestoreKind<Knight>(run, land, "Knight", used);
            RestoreKind<Worker>(run, land, "Worker", used);
            RestoreKind<Farmer>(run, land, "Farmer", used);
            RestoreKind<Pikeman>(run, land, "Pikeman", used);
        }

        private static void RestoreKind<T>(RunState run, int land, string kind, HashSet<int> used) where T : Component
        {
            var units = GameAccess.FindAll<T>();
            if (units == null)
                return;
            foreach (var unit in units)
            {
                if (unit == null)
                    continue;
                var go = unit.gameObject;
                var existing = go.GetComponent<VeteranLook>();
                if (existing != null)
                {
                    if (existing._id != 0)
                        used.Add(existing._id);
                    continue;
                }
                VeteranBuffRecord best = null;
                var bestDist = 1.5f;
                foreach (var rec in run.VeteranBuffs)
                {
                    if (rec == null || rec.Kind != kind || rec.Land != land || rec.Stacks <= 0 || used.Contains(rec.Id))
                        continue;
                    var dist = Mathf.Abs(rec.X - go.transform.position.x);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = rec;
                    }
                }
                if (best == null)
                    continue;
                var look = go.AddComponent<VeteranLook>();
                look._id = best.Id;
                look._stacks = best.Stacks;
                used.Add(best.Id);
                look.Show();
            }
        }

        [HideFromIl2Cpp]
        private void Show()
        {
            var elite = GetComponent<PromotionGlow>();
            if (elite != null)
            {
                if (_body != null)
                    _body.gameObject.SetActive(false);
                elite.ApplyVeteran(_stacks);
                return;
            }
            if (_body == null)
            {
                var source = GetComponentInChildren<SpriteRenderer>();
                if (source == null || source.gameObject.name == "VeteranBody" || source.gameObject.name == "EliteBody")
                    return;
                _source = source;
                var bodyGo = new GameObject("VeteranBody");
                bodyGo.transform.SetParent(source.transform, false);
                _body = bodyGo.AddComponent<SpriteRenderer>();
                _body.sharedMaterial = PixelArt.SpriteMaterial;
                source.enabled = false;
            }
            else
                _body.gameObject.SetActive(true);
            var t = Blend(_stacks);
            _body.color = Color.Lerp(Color.white, Red, t);
            var scale = 1f + 0.05f * _stacks;
            _body.transform.localScale = new Vector3(scale, scale, 1f);
        }

        private void LateUpdate()
        {
            if (_source == null || _body == null || !_body.gameObject.activeSelf)
                return;
            var sprite = _source.sprite;
            var flipX = _source.flipX;
            var flipY = _source.flipY;
            if (sprite != _sprite || flipX != _flipX || flipY != _flipY)
            {
                _sprite = sprite;
                _flipX = flipX;
                _flipY = flipY;
                _body.sprite = sprite;
                _body.flipX = flipX;
                _body.flipY = flipY;
            }
            var order = _source.sortingOrder;
            var layer = _source.sortingLayerID;
            if (order == _order && layer == _layer)
                return;
            _order = order;
            _layer = layer;
            _body.sortingOrder = order;
            _body.sortingLayerID = layer;
        }

        private static void Upsert(VeteranLook look, GameObject go)
        {
            var run = RunManager.Run;
            run.VeteranBuffs ??= new List<VeteranBuffRecord>();
            VeteranBuffRecord rec = null;
            foreach (var item in run.VeteranBuffs)
            {
                if (item != null && item.Id == look._id)
                {
                    rec = item;
                    break;
                }
            }
            if (rec == null)
            {
                rec = new VeteranBuffRecord { Id = look._id };
                run.VeteranBuffs.Add(rec);
            }
            rec.Land = GameAccess.CurrentLand;
            rec.Kind = KindOf(go);
            rec.X = go.transform.position.x;
            rec.Stacks = look._stacks;
        }

        private static bool _selfTestStarted;
        private static int _selfTestWait;
        private static int _selfTestTries;

        /// <summary>cfg 里写 veteran_look 时，进图后自动跑一次。不改卡，测完把人和存档记录放回去。</summary>
        public static void MaybeSelfTest()
        {
            if (!Plugin.DebugAllowed || _selfTestStarted || !RunManager.HasRun)
                return;
            var flag = Plugin.SetCardStacks?.Value ?? "";
            if (flag.IndexOf("veteran_look", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            if (GameAccess.MainPlayer() == null)
                return;
            if (++_selfTestWait < 90)
                return;
            _selfTestWait = 0;
            var archers = GameAccess.FindAll<Archer>();
            var count = 0;
            if (archers != null)
            {
                foreach (var archer in archers)
                    if (archer != null && ++count >= 2)
                        break;
            }
            if (count < 2)
            {
                if (++_selfTestTries >= 8)
                {
                    _selfTestStarted = true;
                    RogueLog.Info("[veteran] selftest FAIL need 2 archers");
                }
                return;
            }
            _selfTestStarted = true;
            SelfTest();
        }

        /// <summary>Shift+F11。给一名弓手写 9 层，确认被收成 5，然后按原样放回去。</summary>
        public static void ProbeCapOne()
        {
            if (!RunManager.HasRun)
                return;
            Archer archer = null;
            foreach (var candidate in GameAccess.FindAll<Archer>())
            {
                if (candidate != null)
                {
                    archer = candidate;
                    break;
                }
            }
            if (archer == null)
            {
                RogueLog.Info("[veteran] cap probe no archer");
                return;
            }
            var go = archer.gameObject;
            var snap = SnapOf(go);
            var run = RunManager.Run;
            var buffs = CopyBuffs(run.VeteranBuffs);
            var nextId = run.VeteranNextId;
            try
            {
                SetStacks(go, 9, snap.Id);
                RogueLog.Info($"[veteran] cap probe set 9 -> {StacksOf(go)}");
            }
            finally
            {
                try
                {
                    StripLook(go);
                    run.VeteranBuffs = buffs;
                    run.VeteranNextId = nextId;
                    Promotions.DebugRestorePromotion(go, snap.Promoted, snap.School);
                    if (snap.Stacks > 0)
                        SetStacks(go, snap.Stacks, snap.Id);
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("[veteran] cap probe cleanup " + ex.Message);
                }
            }
        }

        /// <summary>模仿换岛：先拆掉精英和老兵外观，再按出航记录套回。精英走金色变金红，普通人变红。</summary>
        public static void SelfTest()
        {
            if (!RunManager.HasRun)
            {
                RogueLog.Info("[veteran] selftest FAIL no run");
                return;
            }
            var run = RunManager.Run;
            if (run.AwaitingSailorLand || (run.PendingSailors != null && run.PendingSailors.Count > 0))
            {
                RogueLog.Info("[veteran] selftest FAIL voyage in progress");
                return;
            }
            var archers = GameAccess.FindAll<Archer>();
            Archer eliteUnit = null;
            Archer plainUnit = null;
            if (archers != null)
            {
                foreach (var archer in archers)
                {
                    if (archer == null)
                        continue;
                    if (eliteUnit == null)
                        eliteUnit = archer;
                    else if (plainUnit == null)
                    {
                        plainUnit = archer;
                        break;
                    }
                }
            }
            if (eliteUnit == null || plainUnit == null)
            {
                RogueLog.Info("[veteran] selftest FAIL need 2 archers");
                return;
            }
            var snaps = new[] { SnapOf(eliteUnit.gameObject), SnapOf(plainUnit.gameObject) };
            var eliteCopy = CopyElite(run.ElitePeople);
            var buffCopy = CopyBuffs(run.VeteranBuffs);
            var nextId = run.VeteranNextId;
            var reasons = new List<string>();
            try
            {
                var school = string.IsNullOrEmpty(snaps[0].School) ? "Hunt" : snaps[0].School;
                Promotions.CarryElite(eliteUnit.gameObject, school, GameAccess.CurrentLand, eliteUnit.transform.position.x, new HashSet<ElitePerson>());
                SetStacks(eliteUnit.gameObject, 2, snaps[0].Id);
                SetStacks(plainUnit.gameObject, 2, snaps[1].Id);
                StripLook(eliteUnit.gameObject);
                StripLook(plainUnit.gameObject);
                if (eliteUnit.GetComponent<PromotionGlow>() != null || eliteUnit.GetComponent<VeteranLook>() != null)
                    reasons.Add("elite strip left a component");
                if (plainUnit.GetComponent<VeteranLook>() != null)
                    reasons.Add("plain strip left a component");
                var sailors = new List<PendingSailor>
                {
                    SailorOf(eliteUnit.gameObject, school, 2, true),
                    SailorOf(plainUnit.gameObject, "", 2, true),
                };
                if (!DebugReplay(sailors, new List<GameObject> { eliteUnit.gameObject, plainUnit.gameObject }))
                    reasons.Add("replay did not match the new units");
                CheckElite(eliteUnit.gameObject, reasons);
                CheckPlain(plainUnit.gameObject, reasons);
            }
            catch (Exception ex)
            {
                reasons.Add("exception " + ex.Message);
            }
            finally
            {
                try
                {
                    StripLook(eliteUnit.gameObject);
                    StripLook(plainUnit.gameObject);
                    run.ElitePeople = eliteCopy;
                    run.VeteranBuffs = buffCopy;
                    run.VeteranNextId = nextId;
                    run.PendingSailors?.Clear();
                    Arrived.Clear();
                    Promotions.DebugRestorePromotion(eliteUnit.gameObject, snaps[0].Promoted, snaps[0].School);
                    Promotions.DebugRestorePromotion(plainUnit.gameObject, snaps[1].Promoted, snaps[1].School);
                    if (snaps[0].Stacks > 0)
                        SetStacks(eliteUnit.gameObject, snaps[0].Stacks, snaps[0].Id);
                    if (snaps[1].Stacks > 0)
                        SetStacks(plainUnit.gameObject, snaps[1].Stacks, snaps[1].Id);
                }
                catch (Exception ex)
                {
                    RogueLog.Warn("[veteran] selftest cleanup " + ex.Message);
                }
            }
            if (reasons.Count == 0)
                RogueLog.Info("[veteran] selftest PASS elite gold-red and plain red restored after a simulated landing");
            else
                RogueLog.Info("[veteran] selftest FAIL " + string.Join("; ", reasons));
        }

        private struct LookSnap
        {
            public bool Promoted;
            public string School;
            public int Stacks;
            public int Id;
        }

        private static LookSnap SnapOf(GameObject go)
        {
            var look = go.GetComponent<VeteranLook>();
            return new LookSnap
            {
                Promoted = Promotions.IsPromoted(go),
                School = Promotions.PromotedSchool(go),
                Stacks = look != null ? look._stacks : 0,
                Id = look != null ? look._id : 0,
            };
        }

        private static PendingSailor SailorOf(GameObject go, string school, int stacks, bool grant)
        {
            var embarkee = go.GetComponent<Embarkee>();
            return new PendingSailor
            {
                Kind = KindOf(go),
                Slot = embarkee != null ? embarkee.SlotID : -1,
                Stacks = stacks,
                VeteranId = 0,
                InSquad = false,
                Grant = grant,
                School = school ?? "",
                X = go.transform.position.x,
                Land = GameAccess.CurrentLand,
            };
        }

        private static bool DebugReplay(List<PendingSailor> sailors, List<GameObject> units)
        {
            var run = RunManager.Run;
            run.PendingSailors = sailors;
            run.AwaitingSailorLand = false;
            Arrived.Clear();
            Arrived.AddRange(units);
            return TryApply(false);
        }

        private static void StripLook(GameObject go)
        {
            var glow = go.GetComponent<PromotionGlow>();
            if (glow != null)
                UnityEngine.Object.DestroyImmediate(glow);
            var look = go.GetComponent<VeteranLook>();
            if (look != null)
                UnityEngine.Object.DestroyImmediate(look);
            var renderers = go.GetComponentsInChildren<SpriteRenderer>(true);
            if (renderers == null)
                return;
            foreach (var renderer in renderers)
            {
                if (renderer == null)
                    continue;
                if (renderer.gameObject.name == "EliteBody" || renderer.gameObject.name == "VeteranBody")
                    UnityEngine.Object.DestroyImmediate(renderer.gameObject);
                else
                    renderer.enabled = true;
            }
        }

        private static void CheckElite(GameObject go, List<string> reasons)
        {
            var body = NamedBody(go, "EliteBody");
            var color = body != null ? body.color : Color.clear;
            var scale = body != null ? body.transform.localScale.x : 0f;
            RogueLog.Info($"[veteran] selftest elite stacks={StacksOf(go)} glow={go.GetComponent<PromotionGlow>() != null} color=({color.r:0.00},{color.g:0.00},{color.b:0.00}) scale={scale:0.00}");
            if (StacksOf(go) != 3)
                reasons.Add("elite stacks=" + StacksOf(go));
            if (go.GetComponent<PromotionGlow>() == null || body == null)
                reasons.Add("elite glow missing");
            else
            {
                if (color.g >= 0.75f)
                    reasons.Add("elite still gold g=" + color.g.ToString("0.00"));
                if (scale < 1.5f)
                    reasons.Add("elite scale=" + scale.ToString("0.00"));
            }
        }

        private static void CheckPlain(GameObject go, List<string> reasons)
        {
            var body = NamedBody(go, "VeteranBody");
            var color = body != null ? body.color : Color.clear;
            var scale = body != null ? body.transform.localScale.x : 0f;
            RogueLog.Info($"[veteran] selftest plain stacks={StacksOf(go)} glow={go.GetComponent<PromotionGlow>() != null} color=({color.r:0.00},{color.g:0.00},{color.b:0.00}) scale={scale:0.00}");
            if (StacksOf(go) != 3)
                reasons.Add("plain stacks=" + StacksOf(go));
            if (go.GetComponent<PromotionGlow>() != null)
                reasons.Add("plain unit received an elite glow");
            if (body == null)
                reasons.Add("plain red body missing");
            else
            {
                if (color.g >= 0.9f)
                    reasons.Add("plain not red g=" + color.g.ToString("0.00"));
                if (scale < 1.1f)
                    reasons.Add("plain scale=" + scale.ToString("0.00"));
            }
        }

        private static SpriteRenderer NamedBody(GameObject go, string name)
        {
            var renderers = go.GetComponentsInChildren<SpriteRenderer>(true);
            if (renderers == null)
                return null;
            foreach (var renderer in renderers)
                if (renderer != null && renderer.gameObject.name == name)
                    return renderer;
            return null;
        }

        private static List<ElitePerson> CopyElite(List<ElitePerson> src)
        {
            var list = new List<ElitePerson>();
            if (src == null)
                return list;
            foreach (var person in src)
                if (person != null)
                    list.Add(new ElitePerson { Land = person.Land, School = person.School, X = person.X });
            return list;
        }

        private static List<VeteranBuffRecord> CopyBuffs(List<VeteranBuffRecord> src)
        {
            var list = new List<VeteranBuffRecord>();
            if (src == null)
                return list;
            foreach (var rec in src)
                if (rec != null)
                    list.Add(new VeteranBuffRecord { Id = rec.Id, Land = rec.Land, Kind = rec.Kind, X = rec.X, Stacks = rec.Stacks });
            return list;
        }

        private static string KindOf(GameObject go)
        {
            if (go.GetComponent<Archer>() != null) return "Archer";
            if (go.GetComponent<Knight>() != null) return "Knight";
            if (go.GetComponent<Worker>() != null) return "Worker";
            if (go.GetComponent<Farmer>() != null) return "Farmer";
            if (go.GetComponent<Pikeman>() != null) return "Pikeman";
            return "Other";
        }
    }
}
