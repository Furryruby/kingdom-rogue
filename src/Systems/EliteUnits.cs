using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Attributes;
using KingdomRogue.Core;
using UnityEngine;

namespace KingdomRogue.Systems
{
    internal enum EliteKind { None = 0, Marksman = 1, Paladin = 2, SquadBerserker = 3, SquadArcher = 4 }

    /// <summary>Marks a vanilla unit as one of the mod's special units and shows a star above its head.</summary>
    [RegisterTypeInIl2Cpp]
    public class RogueUnitTag : MonoBehaviour
    {
        public int Kind;
        /// <summary>1 = a knight-squad special (H4): never promoted/demoted by <see cref="EliteUnits.Balance{T}"/>.</summary>
        public int Pinned;
        private GameObject _marker;
        private SpriteRenderer _unitRenderer;
        private float _bob;

        public RogueUnitTag(IntPtr ptr) : base(ptr) { }

        [HideFromIl2Cpp]
        internal void Setup(EliteKind kind)
        {
            Kind = (int)kind;
            _unitRenderer = GetComponentInChildren<SpriteRenderer>();
            if (_marker == null)
            {
                _marker = new GameObject("RogueEliteMarker");
                _marker.transform.SetParent(transform, false);
                var sr = _marker.AddComponent<SpriteRenderer>();
                sr.sprite = PixelArt.Star(kind == EliteKind.Marksman ? new Color32(255, 214, 64, 255)
                    : kind == EliteKind.SquadBerserker ? new Color32(255, 140, 40, 255)
                    : kind == EliteKind.SquadArcher ? new Color32(90, 200, 255, 255) : new Color32(235, 245, 255, 255));
                sr.material = PixelArt.SpriteMaterial;
                if (_unitRenderer != null)
                {
                    sr.sortingLayerID = _unitRenderer.sortingLayerID;
                    sr.sortingOrder = _unitRenderer.sortingOrder + 5;
                }
            }
            PlaceMarker();
        }

        internal void Teardown()
        {
            if (_marker != null)
                Destroy(_marker);
            Destroy(this);
        }

        private void PlaceMarker()
        {
            if (_marker == null)
                return;
            var top = 2.2f;
            if (_unitRenderer != null && _unitRenderer.sprite != null)
                top = _unitRenderer.bounds.max.y - transform.position.y + 0.25f;
            var scale = transform.lossyScale;
            var sx = Mathf.Abs(scale.x) > 0.001f ? 1f / Mathf.Abs(scale.x) : 1f;
            var sy = Mathf.Abs(scale.y) > 0.001f ? 1f / Mathf.Abs(scale.y) : 1f;
            _marker.transform.localScale = new Vector3(sx, sy, 1f);
            _marker.transform.localPosition = new Vector3(0f, (top + Mathf.Sin(_bob) * 0.06f) * sy, 0f);
        }

        private void Update()
        {
            _bob += Time.deltaTime * 3f;
            PlaceMarker();
        }
    }

    internal static class EliteUnits
    {
        private static readonly System.Random Rng = new();

        public static bool Is(GameObject go, EliteKind kind)
        {
            if (go == null)
                return false;
            var tag = go.GetComponent<RogueUnitTag>();
            return tag != null && tag.Kind == (int)kind;
        }

        /// <summary>True for the extra unit a knight squad carries because of the knight bond.</summary>
        public static bool IsSquadSpecial(GameObject go)
        {
            if (go == null)
                return false;
            var tag = go.GetComponent<RogueUnitTag>();
            return tag != null && tag.Pinned != 0;
        }

        /// <summary>Tags a unit as a squad special (pinned, so the marksman balancing leaves it alone).</summary>
        public static bool TagSquadSpecial(GameObject go, EliteKind kind)
        {
            if (go == null)
                return false;
            try
            {
                var tag = go.GetComponent<RogueUnitTag>() ?? go.AddComponent<RogueUnitTag>();
                tag.Pinned = 1;
                tag.Setup(kind);
                return true;
            }
            catch (Exception ex)
            {
                RogueLog.Debug("TagSquadSpecial: " + ex.Message);
                return false;
            }
        }

        public static EliteKind KindOf(GameObject go)
        {
            if (go == null)
                return EliteKind.None;
            var tag = go.GetComponent<RogueUnitTag>();
            return tag != null ? (EliteKind)tag.Kind : EliteKind.None;
        }

        /// <summary>Promotes or demotes units so exactly <paramref name="desired"/> carry the tag.</summary>
        public static void Balance<T>(T[] units, EliteKind kind, int desired) where T : Component
        {
            var tagged = new List<RogueUnitTag>();
            var untagged = new List<T>();
            foreach (var u in units)
            {
                if (u == null)
                    continue;
                var tag = u.GetComponent<RogueUnitTag>();
                if (tag != null && tag.Pinned != 0)
                    continue;
                if (tag != null && tag.Kind == (int)kind)
                    tagged.Add(tag);
                else if (tag == null)
                    untagged.Add(u);
            }

            while (tagged.Count > desired)
            {
                tagged[tagged.Count - 1].Teardown();
                tagged.RemoveAt(tagged.Count - 1);
            }

            while (tagged.Count < desired && untagged.Count > 0)
            {
                var idx = Rng.Next(untagged.Count);
                var unit = untagged[idx];
                untagged.RemoveAt(idx);
                try
                {
                    var tag = unit.gameObject.AddComponent<RogueUnitTag>();
                    tag.Setup(kind);
                    tagged.Add(tag);
                }
                catch (Exception ex)
                {
                    RogueLog.Debug("Elite tag failed: " + ex.Message);
                    break;
                }
            }
        }
    }
}
