using System;
using System.Collections.Generic;
using System.Linq;
using KingdomRogue.Core;
using KingdomRogue.Data;
using Il2CppInterop.Runtime.Attributes;
using KingdomRogue.Run;
using UnityEngine;

namespace KingdomRogue.Systems
{
    internal enum StructureKind { Mint, Banner, Brazier, Barracks }

    [RegisterTypeInIl2Cpp]
    public class RogueStructure : MonoBehaviour
    {
        public int Kind;
        internal StructureRecord Record;
        private SpriteRenderer _renderer;
        private float _animTimer;
        private int _frame;
        private float _nextBurn;

        public RogueStructure(IntPtr ptr) : base(ptr) { }

        internal StructureKind StructureKind
        {
            [HideFromIl2Cpp]
            get => (StructureKind)Kind;
        }

        [HideFromIl2Cpp]
        internal void Setup(StructureKind kind, StructureRecord record)
        {
            Kind = (int)kind;
            Record = record;
            _renderer = gameObject.AddComponent<SpriteRenderer>();
            _renderer.material = PixelArt.SpriteMaterial;
            _renderer.sprite = PixelArt.Structure(kind, 0);

            // Anything sorted below the characters ends up under the game's fog overlay, so share the
            // monarch's sorting order and rely on a deeper Z to stay behind units.
            var reference = GameAccess.MainPlayer()?.GetComponentInChildren<SpriteRenderer>();
            if (reference != null)
            {
                _renderer.sortingLayerID = reference.sortingLayerID;
                _renderer.sortingOrder = reference.sortingOrder + Plugin.StructureSortingOffset.Value;
            }
            var scale = Plugin.StructureScale.Value;
            transform.localScale = new Vector3(scale, scale, 1f);
        }

        private void Update()
        {
            try
            {
                var kind = StructureKind;
                if (kind == StructureKind.Banner || kind == StructureKind.Brazier)
                {
                    _animTimer += Time.deltaTime;
                    if (_animTimer > (kind == StructureKind.Brazier ? 0.18f : 0.5f))
                    {
                        _animTimer = 0f;
                        _frame++;
                        _renderer.sprite = PixelArt.Structure(kind, _frame);
                    }
                }

                if (kind == StructureKind.Brazier && Time.time >= _nextBurn)
                {
                    _nextBurn = Time.time + 3f;
                    Burn();
                }
            }
            catch (Exception ex)
            {
                RogueLog.Debug("RogueStructure.Update: " + ex.Message);
            }
        }

        private void Burn()
        {
            if (!GameAccess.HasAuthority || !RunManager.HasRun)
                return;
            var director = GameAccess.Director;
            if (director == null || !director.IsNight)
                return;

            var power = RunManager.Stats.StructurePowerMult;
            var radius = 7f * Mathf.Sqrt(power);
            var damage = Mathf.Max(1, Mathf.RoundToInt(power));
            var x = transform.position.x;
            foreach (var enemy in GameAccess.FindAll<Enemy>())
            {
                if (enemy == null)
                    continue;
                var dmg = enemy.damageable;
                if (dmg == null || dmg.isDead)
                    continue;
                if (Mathf.Abs(enemy.transform.position.x - x) > radius)
                    continue;
                dmg.ReceiveDamage(damage, gameObject, DamageSource.Fire);
            }
        }
    }

    internal static class StructureManager
    {
        private static readonly List<RogueStructure> Live = new();
        private static int _spawnedLand = int.MinValue;

        public static IEnumerable<RogueStructure> Banners =>
            Live.Where(s => s != null && s.StructureKind == StructureKind.Banner);

        public static float BannerRadius => 8f * RunManager.Stats.BannerRadiusMult * Mathf.Sqrt(RunManager.Stats.StructurePowerMult);

        public static bool InBannerAura(float x)
        {
            var r = BannerRadius;
            foreach (var b in Banners)
                if (Mathf.Abs(b.transform.position.x - x) <= r)
                    return true;
            return false;
        }

        public static IEnumerable<StructureRecord> RecordsHere()
        {
            var run = RunManager.Run;
            if (run == null)
                return Enumerable.Empty<StructureRecord>();
            var land = GameAccess.CurrentLand;
            return run.Structures.Where(r => r.Land == land);
        }

        public static void Tick()
        {
            if (!GameAccess.IsPlaying || !RunManager.HasRun)
                return;

            var land = GameAccess.CurrentLand;
            var anyDestroyed = Live.Any(s => s == null);
            if (land == _spawnedLand && !anyDestroyed)
                return;

            foreach (var s in Live)
                if (s != null)
                    UnityEngine.Object.Destroy(s.gameObject);
            Live.Clear();
            _spawnedLand = land;

            foreach (var record in RecordsHere())
                Spawn(record);
        }

        public static void ResetForRunEnd()
        {
            foreach (var s in Live)
                if (s != null)
                    UnityEngine.Object.Destroy(s.gameObject);
            Live.Clear();
            _spawnedLand = int.MinValue;
        }

        public static StructureRecord DebugPlaceBanner(float x)
        {
            var run = RunManager.Run;
            if (run == null)
                return null;
            var record = new StructureRecord
            {
                Land = GameAccess.CurrentLand,
                Kind = StructureKind.Banner.ToString(),
                X = x,
            };
            run.Structures.Add(record);
            Spawn(record);
            return record;
        }

        public static void DebugRemoveStructure(StructureRecord record)
        {
            if (record == null)
                return;
            var run = RunManager.Run;
            if (run?.Structures != null)
                run.Structures.Remove(record);
            for (var i = Live.Count - 1; i >= 0; i--)
            {
                var s = Live[i];
                if (s == null)
                {
                    Live.RemoveAt(i);
                    continue;
                }
                if (s.Record == record)
                {
                    UnityEngine.Object.Destroy(s.gameObject);
                    Live.RemoveAt(i);
                }
            }
        }

        public static void PlaceAtPlayer(StructureKind kind)
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            PlaceAt(kind, player.transform.position.x);
        }

        private static void PlaceAt(StructureKind kind, float x)
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            var record = new StructureRecord
            {
                Land = GameAccess.CurrentLand,
                Kind = kind.ToString(),
                X = x,
            };
            run.Structures.Add(record);
            Spawn(record);
            RunManager.MarkDirty();
        }

        // ───────────── Placement helpers ─────────────

        private struct Blocker
        {
            public float X;
            public float Gap;
            public string What;
            public string Name;
        }

        /// <summary>Everything a new structure must keep away from on the current island.</summary>
        private static List<Blocker> CollectBlockers(float gap, float dockGap, float wallGap)
        {
            var list = new List<Blocker>();
            void Add(Component c, float g, string what)
            {
                if (c != null)
                    list.Add(new Blocker { X = c.transform.position.x, Gap = g, What = what, Name = c.gameObject.name });
            }

            try
            {
                var all = GameAccess.Mgr?.payables?.AllPayables;
                if (all != null)
                {
                    for (var i = 0; i < all.Length; i++)
                    {
                        var p = all[i];
                        if (p == null || !p.gameObject.activeInHierarchy || p.GetComponent<Wall>() != null)
                            continue;
                        // 2026-11-24：可砍伐的树/灌木也是 Payable（价格 1），不能算「建筑/商店」，否则树林里和城里几乎无处可放
                        var nm = p.gameObject.name;
                        // v3 验收：君主自己（"Player 1"）和坐骑（"Horse Regular"）也是 Payable（买坐骑/共玩加入），站在哪里就把哪里挡死
                        // 11-27：北欧坐骑叫 "Reindeer_norselands"，按名字过滤漏掉了，君主站哪都被自己的坐骑挡住；改按组件判断
                        if (nm.StartsWith("Player", StringComparison.OrdinalIgnoreCase) || nm.StartsWith("Horse", StringComparison.OrdinalIgnoreCase)
                            || p.GetComponent<Player>() != null || p.TryCast<Steed>() != null || p.TryCast<BoatSailPosition>() != null)
                            continue;
                        if (nm.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 || nm.IndexOf("Bush", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                        var wharf = p.TryCast<Wharf>() != null;
                        Add(p, wharf ? dockGap : gap, wharf ? "码头" : "建筑/商店");
                    }
                }
            }
            catch (Exception ex) { RogueLog.Debug("CollectBlockers payables: " + ex.Message); }

            foreach (var f in GameAccess.FindAll<Farmland>()) Add(f, gap, "农田");
            foreach (var w in GameAccess.FindAll<Wharf>()) Add(w, dockGap, "码头");
            foreach (var b in GameAccess.FindAll<Boat>()) Add(b, dockGap, "船");
            foreach (var d in GameAccess.FindAll<HermesDock>()) Add(d, dockGap, "码头");
            foreach (var p in GameAccess.FindAll<Portal>()) Add(p, dockGap, "传送门");
            foreach (var p in GameAccess.FindAll<BombablePortal>()) Add(p, dockGap, "传送门");
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                var dmg = w != null ? w._damageable : null;
                if (w != null && (dmg == null || !dmg.isDead))
                    Add(w, wallGap, "城墙");
            }
            foreach (var r in RecordsHere())
                list.Add(new Blocker { X = r.X, Gap = gap, What = "特殊建筑" });
            return list;
        }

        private static string BlockedBy(float x, List<Blocker> blockers)
        {
            foreach (var b in blockers)
                if (Mathf.Abs(b.X - x) < b.Gap)
                    return b.What;
            return null;
        }

        /// <summary>Playable land extent from the ground collider (anything outside is water), shrunk by a margin.</summary>
        private static bool TryLandRange(out float min, out float max)
        {
            min = float.NegativeInfinity;
            max = float.PositiveInfinity;
            try
            {
                var col = GameAccess.Mgr?.level?.GroundCollider;
                if (col == null)
                    return false;
                var bounds = col.bounds;
                if (bounds.size.x < 10f)
                    return false;
                min = bounds.min.x + 4f;
                max = bounds.max.x - 4f;
                return true;
            }
            catch { return false; }
        }

        private static string OutOfLand(float x)
        {
            return TryLandRange(out var min, out var max) && (x < min || x > max) ? "水面" : null;
        }

        // ───────────── Backpack (D) ─────────────

        public static readonly StructureKind[] BackpackOrder = { StructureKind.Brazier, StructureKind.Barracks, StructureKind.Banner };
        private static StructureKind _selected = StructureKind.Brazier;
        private const float BackpackGap = 1f;
        private const float BackpackWallGap = 1f;

        public static string KindNameCn(StructureKind kind) => kind switch
        {
            StructureKind.Mint => "铸币所",
            StructureKind.Banner => "战旗",
            StructureKind.Brazier => "烽火台",
            StructureKind.Barracks => "兵营",
            _ => kind.ToString(),
        };

        public static int BackpackCount(StructureKind kind)
        {
            var bp = RunManager.Run?.Backpack;
            return bp != null && bp.TryGetValue(kind.ToString(), out var n) ? n : 0;
        }

        public static int BackpackTotal => BackpackOrder.Sum(BackpackCount);

        /// <summary>Currently selected backpack building (falls back to one that is actually in the pack).</summary>
        public static StructureKind Selected
        {
            get
            {
                if (BackpackCount(_selected) <= 0)
                    foreach (var k in BackpackOrder)
                        if (BackpackCount(k) > 0) { _selected = k; break; }
                return _selected;
            }
        }

        public static void AddToBackpack(StructureKind kind, int amount = 1)
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            run.Backpack ??= new Dictionary<string, int>();
            var key = kind.ToString();
            run.Backpack[key] = (run.Backpack.TryGetValue(key, out var n) ? n : 0) + amount;
            if (BackpackTotal == amount)
                _selected = kind;
            RogueLog.Info($"Backpack +{amount} {kind} (now {run.Backpack[key]})");
            RunManager.Push($"背包 +{amount}：{KindNameCn(kind)}（{UI.GamepadInput.BackpackKeysPlain()}）", RunManager.SchoolColor(School.Siege));
            RunManager.MarkDirty();
        }

        /// <summary>B: select the next building type that is in the backpack.</summary>
        public static void CycleBackpack(int dir = 1)
        {
            if (BackpackTotal <= 0)
                return;
            var start = Array.IndexOf(BackpackOrder, Selected);
            var len = BackpackOrder.Length;
            for (var i = 1; i <= len; i++)
            {
                var k = BackpackOrder[(((start + i * dir) % len) + len) % len];
                if (BackpackCount(k) > 0)
                {
                    _selected = k;
                    break;
                }
            }
            RunManager.Push($"背包选中：{KindNameCn(_selected)} ×{BackpackCount(_selected)}", Color.white, 2.5f);
        }

        /// <summary>
        /// G: puts the selected building down at the monarch (<paramref name="who"/>, default P1: the pad button of K23 passes the pressing
        /// player's monarch). Placed buildings cannot be picked up again.
        /// </summary>
        public static bool TryPlaceFromBackpack(Player who = null)
        {
            var run = RunManager.Run;
            var player = who ?? GameAccess.MainPlayer();
            if (run == null || player == null)
                return false;
            if (BackpackTotal <= 0)
            {
                RunManager.Push("背包是空的", Color.red, 2.5f);
                return false;
            }
            var kind = Selected;
            var x = player.transform.position.x;
            var land = OutOfLand(x);
            var blockers = CollectBlockers(gap: BackpackGap, dockGap: 4f, wallGap: BackpackWallGap);
            var blocked = BlockedBy(x, blockers);
            if (land != null)
            {
                RunManager.Push("无法放下：不能放在水面/码头", Color.red, 3.5f);
                RogueLog.Info($"Backpack place {kind} refused at x={x:F1}: {land}");
                return false;
            }
            if (blocked != null)
            {
                RunManager.Push($"无法放下：这里离{blocked}太近（至少相距 {BackpackGap:0} 格），走开一点再放", Color.red, 3.5f);
                RogueLog.Info($"Backpack place {kind} refused at x={x:F1}: too close to {blocked} [{string.Join(", ", blockers.Where(b => Mathf.Abs(b.X - x) < b.Gap).Select(b => b.Name + "@" + b.X.ToString("0.#")))}]");
                return false;
            }

            run.Backpack[kind.ToString()] = BackpackCount(kind) - 1;
            if (run.Backpack[kind.ToString()] <= 0)
                run.Backpack.Remove(kind.ToString());
            PlaceAt(kind, x);
            RunStore.SaveRun(run);
            RogueLog.Info($"Backpack placed {kind} at x={x:F1} by {player.name} (left {BackpackCount(kind)})");
            RunManager.Push($"放下了{KindNameCn(kind)}（不能收回）", RunManager.SchoolColor(School.Siege));
            return true;
        }

        /// <summary>铸币所: built automatically at the free spot nearest the castle, independent of the monarch.</summary>
        public static void PlaceMintNearCastle()
        {
            var run = RunManager.Run;
            if (run == null)
                return;
            var castle = GameAccess.Kingdom?.castle;
            var player = GameAccess.MainPlayer();
            var castleX = castle != null ? castle.transform.position.x : player != null ? player.transform.position.x : 0f;

            float left = castleX - 15f, right = castleX + 15f;
            float outerLeft = float.PositiveInfinity, outerRight = float.NegativeInfinity;
            foreach (var w in GameAccess.FindAll<Wall>())
            {
                var dmg = w != null ? w._damageable : null;
                if (w == null || (dmg != null && dmg.isDead))
                    continue;
                var wx = w.transform.position.x;
                if (wx < castleX - 3f) outerLeft = Mathf.Min(outerLeft, wx);
                if (wx > castleX + 3f) outerRight = Mathf.Max(outerRight, wx);
            }
            if (!float.IsInfinity(outerLeft)) left = outerLeft;
            if (!float.IsInfinity(outerRight)) right = outerRight;

            var blockers = CollectBlockers(gap: 3f, dockGap: 6f, wallGap: 1.5f);
            var span = Mathf.CeilToInt(Mathf.Max(right - castleX, castleX - left));
            var tested = 0;
            float? chosen = null;
            for (var k = 0; k <= span && chosen == null; k++)
            {
                foreach (var sign in k == 0 ? new[] { 1 } : new[] { 1, -1 })
                {
                    var x = castleX + sign * k;
                    if (x <= left + 1.5f || x >= right - 1.5f)
                        continue;
                    tested++;
                    if (BlockedBy(x, blockers) == null && OutOfLand(x) == null)
                    {
                        chosen = x;
                        break;
                    }
                }
            }

            float placeX;
            if (chosen != null)
            {
                placeX = chosen.Value;
                RogueLog.Info($"Mint placed at x={placeX:F1} (castle x={castleX:F1}, search={tested})");
            }
            else
            {
                // No free spot inside the walls: tuck the mint 2 tiles inside the outermost wall, alternating sides.
                var mints = RecordsHere().Count(r => r.Kind == nameof(StructureKind.Mint));
                var useRight = mints % 2 == 0;
                var extra = (mints / 2) * 1f;
                placeX = useRight ? right - 2f - extra : left + 2f + extra;
                RogueLog.Info($"Mint placed at x={placeX:F1} (castle x={castleX:F1}, search={tested}, fallback inside {(useRight ? "right" : "left")} wall)");
                RunManager.Push("城内空间不足，铸币所建在城墙内侧", Color.yellow, 7f);
            }
            PlaceAt(StructureKind.Mint, placeX);
            RunManager.Push($"铸币所建在城堡附近（x={placeX:F0}）", RunManager.SchoolColor(School.Treasury));
        }

        private static void Spawn(StructureRecord record)
        {
            if (!Enum.TryParse<StructureKind>(record.Kind, out var kind))
                return;
            try
            {
                var go = new GameObject("Rogue_" + kind);
                var parent = GameAccess.GameLayer();
                if (parent != null)
                    go.transform.SetParent(parent, true);
                var playerZ = GameAccess.MainPlayer()?.transform.position.z ?? 1f;
                go.transform.position = new Vector3(record.X, GameAccess.GroundY() + Plugin.StructureYOffset.Value, playerZ + Plugin.StructureZ.Value);
                var structure = go.AddComponent<RogueStructure>();
                structure.Setup(kind, record);
                Live.Add(structure);
                LogPlacement(go);
            }
            catch (Exception ex)
            {
                RogueLog.Warn($"Spawn structure {kind} failed: {ex.Message}");
            }
        }

        private static void LogPlacement(GameObject go)
        {
            try
            {
                var sr = go.GetComponent<SpriteRenderer>();
                var player = GameAccess.MainPlayer();
                var pr = player?.GetComponentInChildren<SpriteRenderer>();
                var castle = GameAccess.Kingdom?.castle;
                RogueLog.Info($"Structure {go.name} pos={go.transform.position} layer={go.layer} " +
                              $"sort={sr?.sortingLayerName}/{sr?.sortingOrder} bounds={sr?.bounds.size} | " +
                              $"player pos={player?.transform.position} layer={player?.gameObject.layer} " +
                              $"renderer={pr?.name} sort={pr?.sortingLayerName}/{pr?.sortingOrder} | castle={(castle != null ? castle.transform.position.ToString() : "none")}");
            }
            catch (Exception ex)
            {
                RogueLog.Info("LogPlacement: " + ex.Message);
            }
        }

        public static void OnDawn()
        {
            var stats = RunManager.Stats;
            var power = stats.StructurePowerMult;
            var mints = 0;
            var trained = 0;
            foreach (var s in Live.ToList())
            {
                if (s == null || s.Record == null)
                    continue;
                s.Record.Counter++;
                switch (s.StructureKind)
                {
                    case StructureKind.Mint:
                        var coins = Mathf.RoundToInt(2 * power) + stats.MintBonusCoins;
                        GameAccess.DropCoin(s.transform.position, coins);
                        mints += coins;
                        break;
                    case StructureKind.Barracks:
                        var every = power >= 1.5f ? 1 : 2;
                        if (s.Record.Counter % every == 0)
                        {
                            UnitSpawner.SpawnAt("Archer", s.transform.position.x, 1);
                            trained++;
                        }
                        break;
                }
            }
            if (mints > 0)
                RunManager.Push($"铸币所产出 {mints} 枚金币", RunManager.SchoolColor(School.Bulwark));
            if (trained > 0)
                RunManager.Push($"兵营训练出 {trained} 名弓手", RunManager.SchoolColor(School.Bulwark));
        }
    }
}
