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

        public static string Hex(Color c)
        {
            static int B(float v) => Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
            return $"{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
        }
    }
}
