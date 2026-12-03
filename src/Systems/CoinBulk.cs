using System;
using Il2CppInterop.Runtime.Attributes;
using KingdomRogue.Core;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>
    /// 每吃一枚特殊金币，外观变大 10%。不缩放带碰撞体的根。
    /// 已经有精英金身时，把那张精灵再乘上这个比例。
    /// </summary>
    internal static class CoinScale
    {
        public static void Apply(Knight knight, int coins)
        {
            if (knight == null || coins <= 0)
                return;
            var mark = knight.GetComponent<CoinBulk>() ?? knight.gameObject.AddComponent<CoinBulk>();
            mark.SetCoins(coins);
        }
    }

    [RegisterTypeInIl2Cpp]
    public class CoinBulk : MonoBehaviour
    {
        private int _coins;
        private SpriteRenderer _source;
        private SpriteRenderer _body;
        private bool _elite;
        private Sprite _sprite;
        private bool _flipX;
        private bool _flipY;

        public CoinBulk(IntPtr ptr) : base(ptr) { }

        [HideFromIl2Cpp]
        public void SetCoins(int coins)
        {
            _coins = coins;
            Ensure();
            ApplyScale();
        }

        private float Mul => 1f + 0.1f * Mathf.Max(0, _coins);

        private void Ensure()
        {
            if (_body != null)
                return;
            var renderers = GetComponentsInChildren<SpriteRenderer>();
            SpriteRenderer source = null;
            SpriteRenderer elite = null;
            if (renderers != null)
            {
                foreach (var renderer in renderers)
                {
                    if (renderer == null)
                        continue;
                    if (renderer.gameObject.name == "EliteBody")
                        elite = renderer;
                    else if (renderer.gameObject.name != "CoinBody" && source == null)
                        source = renderer;
                }
            }
            if (elite != null)
            {
                _body = elite;
                _elite = true;
                return;
            }
            if (source == null)
                return;
            _source = source;
            var bodyGo = new GameObject("CoinBody");
            bodyGo.transform.SetParent(source.transform, false);
            _body = bodyGo.AddComponent<SpriteRenderer>();
            _body.sharedMaterial = PixelArt.SpriteMaterial;
            _body.color = source.color;
            source.enabled = false;
        }

        private void ApplyScale()
        {
            if (_body == null)
                return;
            var mul = _elite ? 1.4f * Mul : Mul;
            _body.transform.localScale = new Vector3(mul, mul, 1f);
        }

        private void LateUpdate()
        {
            if (_coins <= 0)
                return;
            if (_body == null)
                Ensure();
            ApplyScale();
            if (_source == null || _body == null || _elite)
                return;
            var sprite = _source.sprite;
            var flipX = _source.flipX;
            var flipY = _source.flipY;
            if (sprite == _sprite && flipX == _flipX && flipY == _flipY)
                return;
            _sprite = sprite;
            _flipX = flipX;
            _flipY = flipY;
            _body.sprite = sprite;
            _body.flipX = flipX;
            _body.flipY = flipY;
            _body.sortingOrder = _source.sortingOrder;
            _body.sortingLayerID = _source.sortingLayerID;
        }
    }
}
