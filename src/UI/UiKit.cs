using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomRogue.Core;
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

        private static bool _lineHeightBroken;

        /// <summary>Height of one text line: the font's own line height when the style reports it (fallback fonts are often taller than 1.35 em).</summary>
        public static float LineHeight(GUIStyle style)
        {
            var estimate = Mathf.Ceil((style?.fontSize ?? 14) * 1.35f);
            if (style == null || _lineHeightBroken)
                return estimate;
            try { return Mathf.Max(estimate, Mathf.Ceil(style.lineHeight)); }
            catch
            {
                _lineHeightBroken = true;
                return estimate;
            }
        }

        /// <summary>Common Chinese UI fonts (Windows, macOS, Linux/Proton), tried in order after cfg Visual.FontName.</summary>
        private static readonly string[] CjkFonts =
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "微软雅黑", "DengXian", "等线", "SimHei", "黑体", "Microsoft JhengHei",
            "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC", "WenQuanYi Micro Hei", "SimSun", "宋体", "Arial Unicode MS",
        };

        /// <summary>
        /// Dynamic OS font for the mod UI. CreateDynamicFontFromOSFont never fails for a missing font (Unity silently substitutes one without
        /// Chinese glyphs), so the installed list is checked first when the build exposes it, and every installed candidate is passed as a fallback chain.
        /// </summary>
        public static Font LoadFont(string preferred)
        {
            var wanted = new List<string>();
            if (!string.IsNullOrWhiteSpace(preferred))
                wanted.AddRange(preferred.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            wanted.AddRange(CjkFonts);
            wanted = wanted.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var names = wanted;
            try
            {
                var installed = Font.GetOSInstalledFontNames();
                if (installed != null && installed.Length > 0)
                {
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var n in installed)
                        if (!string.IsNullOrEmpty(n))
                            set.Add(n);
                    var found = wanted.Where(set.Contains).ToList();
                    if (found.Count > 0)
                    {
                        names = found;
                        RogueLog.Info($"[font] {set.Count} OS fonts, Chinese candidates installed: {string.Join(", ", found)}");
                    }
                    else
                        RogueLog.Warn($"[font] none of the Chinese fonts is installed ({set.Count} OS fonts); Chinese text may be missing. Set cfg Visual.FontName to an installed Chinese font");
                }
            }
            catch (Exception ex) { RogueLog.Info("[font] OS font list unavailable, trying the candidates blind: " + ex.Message); }

            string error;
            try
            {
                var font = Font.CreateDynamicFontFromOSFont(new Il2CppStringArray(names.ToArray()), 18);
                if (font != null)
                {
                    RogueLog.Info($"[font] UI font: {names[0]} (+{names.Count - 1} fallbacks), line height {font.lineHeight}");
                    return font;
                }
                error = "returned null";
            }
            catch (Exception ex) { error = ex.Message; }

            // The interop's CreateDynamicFontFromOSFont calls a stripped Font(string[], int) constructor; the native icall it wraps is still there.
            try
            {
                var font = CreateViaIcall(names);
                if (font != null)
                {
                    RogueLog.Info($"[font] UI font (icall): {names[0]} (+{names.Count - 1} fallbacks), line height {font.lineHeight}");
                    return font;
                }
            }
            catch (Exception ex) { error += "; icall: " + (ex.InnerException?.Message ?? ex.Message); }
            RogueLog.Info("[font] OS font unavailable, using default IMGUI font: " + error);
            return null;
        }

        private static Font CreateViaIcall(List<string> names)
        {
            var m = typeof(Font).GetMethod("Internal_CreateDynamicFont",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (m == null)
                return null;
            var ps = m.GetParameters();
            if (ps.Length != 3)
                return null;
            object list = ps[1].ParameterType == typeof(string[]) ? names.ToArray() : new Il2CppStringArray(names.ToArray());
            var font = new Font();
            m.Invoke(null, new[] { font, list, (object)18 });
            return font;
        }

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
