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

        public static void PlaceAtPlayer(StructureKind kind)
        {
            var player = GameAccess.MainPlayer();
            var run = RunManager.Run;
            if (player == null || run == null)
                return;

            var record = new StructureRecord
            {
                Land = GameAccess.CurrentLand,
                Kind = kind.ToString(),
                X = player.transform.position.x,
            };
            run.Structures.Add(record);
            Spawn(record);
            RunManager.MarkDirty();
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
