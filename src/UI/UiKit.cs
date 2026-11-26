using UnityEngine;

namespace KingdomRogue.UI
{
    /// <summary>
    /// IMGUI styles shared between <see cref="RogueDriver"/> and plain (non-injected) panel classes.
    /// Kept static so the injected MonoBehaviour never needs a field or method of a managed type.
    /// Only GUI.Label(Rect, string, GUIStyle) is used for drawing (the rest of IMGUI is stripped from this IL2CPP build).
    /// </summary>
    internal static class UiKit
    {
        public static GUIStyle Title, Body, Small, CardName, Hud;
        public static GUIStyle FillPanel, FillCard, FillCardHover, FillSolid;
        public static float Scale = 1f;

        public static int Px(float v) => Mathf.RoundToInt(v * Scale);

        public static void Fill(Rect r, GUIStyle fill) => GUI.Label(r, "", fill);

        /// <summary>Solid rectangle in the given colour (the style's texture is white).</summary>
        public static void FillColor(Rect r, Color c)
        {
            GUI.color = c;
            Fill(r, FillSolid);
            GUI.color = Color.white;
        }

        public static bool Contains(Rect r, Vector2 p) => p.x >= r.x && p.x <= r.x + r.width && p.y >= r.y && p.y <= r.y + r.height;

        /// <summary>A left click on <paramref name="r"/> in the current OnGUI event (consumes the event).</summary>
        public static bool Clicked(Rect r)
        {
            var ev = Event.current;
            if (ev == null || ev.type != EventType.MouseDown || ev.button != 0 || !Contains(r, ev.mousePosition))
                return false;
            ev.Use();
            return true;
        }

        public static bool Hover(Rect r)
        {
            var ev = Event.current;
            return ev != null && Contains(r, ev.mousePosition);
        }

        private static bool _calcHeightBroken;

        /// <summary>Height a wrapped label needs at <paramref name="width"/>: GUIStyle.CalcHeight when the IL2CPP build has it, else an estimate from the glyph widths.</summary>
        public static float TextHeight(GUIStyle style, string text, float width)
        {
            if (style == null || string.IsNullOrEmpty(text) || width <= 1f)
                return 0f;
            if (!_calcHeightBroken)
            {
                try
                {
                    var h = style.CalcHeight(new GUIContent(text), width);
                    if (h > 0f)
                        return h;
                }
                catch { _calcHeightBroken = true; }
            }
            return EstimateLines(text, width, style.fontSize) * LineHeight(style);
        }

        public static float LineHeight(GUIStyle style) => Mathf.Ceil((style?.fontSize ?? 14) * 1.35f);

        /// <summary>Wrapped line count: CJK / full-width glyphs count one em, the rest about half; rich-text tags take no room.</summary>
        public static int EstimateLines(string text, float width, int fontSize)
        {
            var em = Mathf.Max(1, fontSize);
            var lines = 0;
            foreach (var para in text.Split('\n'))
            {
                var w = 0f;
                var inTag = false;
                foreach (var ch in para)
                {
                    if (ch == '<') { inTag = true; continue; }
                    if (inTag) { if (ch == '>') inTag = false; continue; }
                    w += ch >= 0x2E80 ? em : ch == ' ' ? em * 0.3f : em * 0.58f;
                }
                lines += Mathf.Max(1, Mathf.CeilToInt(w * 1.04f / width));
            }
            return Mathf.Max(1, lines);
        }

        public static string Hex(Color c)
        {
            static int B(float v) => Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
            return $"{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
        }
    }
}
