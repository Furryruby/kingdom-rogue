using System.Collections.Generic;
using UnityEngine;

namespace KingdomRogue.Systems
{
    /// <summary>Procedural pixel-art sprites, drawn from ASCII maps so the mod ships without image assets.</summary>
    internal static class PixelArt
    {
        private static Material _material;
        private static readonly Dictionary<string, Sprite> Cache = new();

        public static Material SpriteMaterial
        {
            get
            {
                if (_material == null)
                    _material = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
                return _material;
            }
        }

        private static Color32 Palette(char c) => c switch
        {
            'k' => new Color32(38, 28, 28, 255),
            'd' => new Color32(70, 56, 50, 255),
            'w' => new Color32(118, 82, 55, 255),
            'W' => new Color32(160, 116, 74, 255),
            's' => new Color32(112, 112, 124, 255),
            'S' => new Color32(158, 158, 170, 255),
            'g' => new Color32(214, 168, 52, 255),
            'G' => new Color32(255, 228, 120, 255),
            'r' => new Color32(170, 36, 40, 255),
            'R' => new Color32(225, 74, 62, 255),
            'b' => new Color32(44, 70, 150, 255),
            'B' => new Color32(88, 128, 214, 255),
            'o' => new Color32(255, 140, 30, 255),
            'y' => new Color32(255, 226, 90, 255),
            'c' => new Color32(214, 196, 156, 255),
            'C' => new Color32(240, 228, 196, 255),
            'x' => new Color32(255, 255, 255, 255),
            _ => new Color32(0, 0, 0, 0),
        };

        public static Sprite FromAscii(string key, string[] rows, float pixelsPerUnit, Color32? tintOverride = null)
        {
            if (Cache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var width = 0;
            foreach (var r in rows)
                width = Mathf.Max(width, r.Length);
            var height = rows.Length;

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                var row = rows[height - 1 - y];
                for (var x = 0; x < width; x++)
                {
                    var ch = x < row.Length ? row[x] : '.';
                    var col = ch == '*' && tintOverride.HasValue ? tintOverride.Value : Palette(ch);
                    pixels[y * width + x] = col;
                }
            }
            tex.SetPixels32(pixels);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;

            var sprite = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0f), pixelsPerUnit);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            Cache[key] = sprite;
            return sprite;
        }

        public static Sprite EliteRing()
        {
            return FromAscii("elite_ring", new[]
            {
                "..yyyyyy..",
                ".yGGGGGGy.",
                "yGG....GGy",
                ".yGGGGGGy.",
                "..yyyyyy..",
            }, 14f);
        }

        public static Sprite Star(Color32 color)
        {
            return FromAscii($"star_{color.r}_{color.g}_{color.b}", new[]
            {
                "...k...",
                "..k*k..",
                "kkk*kkk",
                "k*****k",
                ".k***k.",
                ".k*k*k.",
                "kk.k.kk",
            }, 16f, color);
        }

        public static Sprite Structure(StructureKind kind, int frame)
        {
            switch (kind)
            {
                case StructureKind.Mint:
                    return FromAscii("mint", Mint, 10f);
                case StructureKind.Banner:
                    return FromAscii("banner" + frame % 2, frame % 2 == 0 ? BannerA : BannerB, 10f);
                case StructureKind.Brazier:
                    return FromAscii("brazier" + frame % 2, frame % 2 == 0 ? BrazierA : BrazierB, 10f);
                case StructureKind.Barracks:
                    return FromAscii("barracks", Barracks, 10f);
                default:
                    return FromAscii("missing", new[] { "kk", "kk" }, 10f);
            }
        }

        private static readonly string[] Mint =
        {
            "..........kk..........",
            ".........kSSk.........",
            "........kSSSSk........",
            ".......kSSSSSSk.......",
            "......kSSSSSSSSk......",
            ".....kSSSSSSSSSSk.....",
            "....kkkkkkkkkkkkkk....",
            "....kssssssssssssk....",
            "....ksskkkkkkkksk.....",
            "....kssk.kGGk.ksk.....",
            "....kssk.kGgGk.ksk....",
            "....ksskkGgggGkksk....",
            "....kssk.kGgGk.ksk....",
            "....kssk..kGk..ksk....",
            "....ksskkkkkkkkksk....",
            "....ksssssssssssssk...",
            "....kssskkkkkkssssk...",
            "....ksssk.wWk.ssssk...",
            "....ksssk.wWk.sggsk...",
            "....ksssk.wWk.sggsk...",
            "....ksssk.wWk.ssssk...",
            "...kkkkkkkkkkkkkkkkk..",
        };

        private static readonly string[] BannerA =
        {
            "...kk..........",
            "..kGGk.........",
            "...kk..........",
            "...wkkkkkkkkkk.",
            "...wkrRRRRRRRrk",
            "...wkrRGGGGGRrk",
            "...wkrRGRRRGRrk",
            "...wkrRGGGGGRrk",
            "...wkrRRGRGRRrk",
            "...wkrRRRRRRRrk",
            "...wkrrrrrrrrrk",
            "...wkrr.rrr.rrk",
            "...wk.r..r..r..",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "..kwWk.........",
            ".kkkkkk........",
        };

        private static readonly string[] BannerB =
        {
            "...kk..........",
            "..kGGk.........",
            "...kk..........",
            "...wkkkkkkkkk..",
            "...wkrRRRRRRrk.",
            "...wkrRGGGGGRrk",
            "...wkrRGRRRGRrk",
            "...wkrRGGGGGRrk",
            "...wkrRRGRGRRrk",
            "...wkrRRRRRRrk.",
            "...wkrrrrrrrrk.",
            "...wkr.rrr.rrk.",
            "...wk.r..r.r...",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "...wk..........",
            "..kwWk.........",
            ".kkkkkk........",
        };

        private static readonly string[] BrazierA =
        {
            ".....y.....",
            "....yoy....",
            "...yooy.y..",
            "..yoooooy..",
            "..yoRoooy..",
            ".yoRRRooy..",
            ".kkkkkkkkk.",
            ".kdsssssdk.",
            "..kdsssdk..",
            "...ksssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "..kkSsskk..",
            ".kSSSsssSk.",
            "kkkkkkkkkkk",
        };

        private static readonly string[] BrazierB =
        {
            "...........",
            "......y....",
            "..y..yoy...",
            "...yooooy..",
            "..yooRooy..",
            ".yooRRRoy..",
            ".kkkkkkkkk.",
            ".kdsssssdk.",
            "..kdsssdk..",
            "...ksssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "...kSssk...",
            "..kkSsskk..",
            ".kSSSsssSk.",
            "kkkkkkkkkkk",
        };

        private static readonly string[] Barracks =
        {
            "...........kk..............",
            "...........kw..kkkk........",
            "...........kwkkbBBk........",
            "...........kw.kbBBBk.......",
            "...........kw..kkkk........",
            "..........kkwkk............",
            ".........kcccCck...........",
            "........kccccCCck..........",
            ".......kcccccCCCck.........",
            "......kccccccCCCCck........",
            ".....kcccccccCCCCCck.......",
            "....kccccccckCCCCCCck......",
            "...kcccccccckkCCCCCCck.....",
            "..kcccccccckddkCCCCCCck....",
            ".kcccccccckddddkCCCCCCck...",
            "kccccccccckddddkCCCCCCCck..",
            "kccccccccckddddkCCCCCCCck..",
            "kccccccccckddddkCCCCCCCck..",
            "kkkkkkkkkkkkkkkkkkkkkkkkk..",
        };
    }
}
