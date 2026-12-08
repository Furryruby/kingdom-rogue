using System;
using Il2CppInterop.Runtime.Attributes;
using KingdomRogue.Core;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 精英外观：不缩放单位根。只多画一张精灵，放大到 1.4 倍，并染成偏淡的金黄。
    /// 原精灵关掉。动画仍写在原组件上，这里只在换图或转向时抄一次。
    /// 不用描边，避免每个精英再挂多张精灵。
    /// </summary>
    [RegisterTypeInIl2Cpp]
    public class PromotionGlow : MonoBehaviour
    {
        private const float BodyScale = 1.4f;
        private static readonly Color Mark = new(1f, 0.78f, 0.22f, 1f);
        private static readonly Color MarkRed = new(1f, 0.28f, 0.16f, 1f);

        internal void ApplyVeteran(int stacks)
        {
            Show();
            if (_body == null)
                return;
            var t = VeteranLook.Blend(stacks);
            _body.color = Color.Lerp(Mark, MarkRed, t);
            var scale = BodyScale * (1f + 0.05f * Mathf.Max(0, stacks));
            _body.transform.localScale = new Vector3(scale, scale, 1f);
        }

        private SpriteRenderer _source;
        private SpriteRenderer _body;
        private Sprite _sprite;
        private bool _flipX;
        private bool _flipY;
        private int _order = int.MinValue;
        private int _layer = int.MinValue;

        public PromotionGlow(IntPtr ptr) : base(ptr) { }

        [HideFromIl2Cpp]
        internal void Show()
        {
            if (_body != null)
                return;
            var source = GetComponentInChildren<SpriteRenderer>();
            if (source == null || source.gameObject.name == "EliteBody")
                return;
            _source = source;
            var bodyGo = new GameObject("EliteBody");
            bodyGo.transform.SetParent(source.transform, false);
            bodyGo.transform.localScale = new Vector3(BodyScale, BodyScale, 1f);
            _body = bodyGo.AddComponent<SpriteRenderer>();
            _body.sharedMaterial = PixelArt.SpriteMaterial;
            _body.color = Mark;
            _sprite = null;
            source.enabled = false;
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (_source == null || _body == null)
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
    }
}
