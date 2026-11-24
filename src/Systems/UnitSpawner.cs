using System;
using System.Collections.Generic;
using KingdomRogue.Core;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// Spawns vanilla units by creating a peasant and promoting it through <c>Character.Promote</c>,
    /// the same path the game uses when a peasant picks up a tool.
    /// </summary>
    internal static class UnitSpawner
    {
        private sealed class PendingPromotion
        {
            public GameObject Go;
            public string Tag;
            public float At;
            public Action<Character> OnPromoted;
        }

        private static readonly List<PendingPromotion> Pending = new();
        private static GameObject _peasantPrefab;

        private static GameObject PeasantPrefab
        {
            get
            {
                if (_peasantPrefab == null)
                {
                    try { _peasantPrefab = GameAccess.Mgr?.holder?.GetCharacterByTag("Peasant")?.gameObject; }
                    catch (Exception ex) { RogueLog.Warn("Holder.GetCharacterByTag(Peasant) failed: " + ex.Message); }
                }
                if (_peasantPrefab == null)
                {
                    try { _peasantPrefab = Resources.Load<Peasant>("Prefabs/Characters/Peasant")?.gameObject; }
                    catch (Exception ex) { RogueLog.Warn("Load peasant prefab failed: " + ex.Message); }
                }
                return _peasantPrefab;
            }
        }

        public static void SpawnNearPlayer(string tag, int count)
        {
            var player = GameAccess.MainPlayer();
            if (player == null)
                return;
            SpawnAt(tag, player.transform.position.x, count);
        }

        /// <param name="onPromoted">Called (0.6s+ later) with the promoted character, e.g. to attach the unit to a knight squad.</param>
        public static void SpawnAt(string tag, float x, int count, Action<Character> onPromoted = null)
        {
            var prefab = PeasantPrefab;
            if (prefab == null)
                return;
            var parent = GameAccess.GameLayer();
            for (var i = 0; i < count; i++)
            {
                try
                {
                    var pos = new Vector3(x + UnityEngine.Random.Range(-1.5f, 1.5f), GameAccess.GroundY() + 0.5f, 0.01f);
                    var go = Pool.SpawnOrInstantiateGO(prefab, pos, Quaternion.identity, null);
                    if (go == null)
                        continue;
                    if (parent != null)
                        go.transform.SetParent(parent, true);
                    if (tag != "Peasant")
                        Pending.Add(new PendingPromotion { Go = go, Tag = tag, At = Time.time + 0.6f + i * 0.2f, OnPromoted = onPromoted });
                }
                catch (Exception ex)
                {
                    RogueLog.Warn($"Spawn {tag} failed: {ex.Message}");
                }
            }
        }

        public static void Tick()
        {
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var p = Pending[i];
                if (Time.time < p.At)
                    continue;
                Pending.RemoveAt(i);
                if (p.Go == null)
                    continue;
                try
                {
                    var character = p.Go.GetComponent<Character>();
                    var promoted = character != null ? character.Promote(p.Tag, null) : null;
                    if (promoted == null)
                        RogueLog.Warn($"Promote to {p.Tag} returned null");
                    else
                        p.OnPromoted?.Invoke(promoted);
                }
                catch (Exception ex)
                {
                    RogueLog.Warn($"Promote to {p.Tag} failed: {ex.Message}");
                }
            }
        }
    }
}
