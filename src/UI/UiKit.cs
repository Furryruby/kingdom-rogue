using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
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
            if (string.IsNullOrWhiteSpace(preferred))
            {
                var bundled = LoadBundledFont();
                if (bundled != null)
                    return bundled;
            }
            return LoadOsFont(preferred);
        }

        public const string BundledFontFile = "kingdomrogue_font.bundle";
        private const string BundledFontAsset = "assets/kingdomrogue/notosanssc-rogue.ttf";

        /// <summary>
        /// The Noto Sans SC subset shipped next to the dll as an AssetBundle (tools/font/MakeFontBundle.py): the same glyphs on every machine,
        /// whatever fonts the OS has. A Font cannot be created from a ttf path in this IL2CPP build (Font(string) is stripped and the
        /// native path loader yields an empty font), so the font data travels inside a serialized Font asset.
        /// </summary>
        private static Font LoadBundledFont()
        {
            var path = Path.Combine(Path.GetDirectoryName(typeof(UiKit).Assembly.Location) ?? "", BundledFontFile);
            if (!File.Exists(path))
            {
                RogueLog.Warn($"[font] bundled font missing ({path}), falling back to OS fonts");
                return null;
            }
            try
            {
                var bundle = LoadAssetBundle(path);
                if (bundle == IntPtr.Zero)
                {
                    RogueLog.Warn($"[font] bundled font: AssetBundle failed to load ({path}), falling back to OS fonts");
                    return null;
                }
                var font = LoadFontAsset(bundle, BundledFontAsset);
                if (font == null)
                {
                    RogueLog.Warn($"[font] bundled font: no Font '{BundledFontAsset}' in {path}, falling back to OS fonts");
                    return null;
                }
                var requested = RequestCharacters(font, "王国肉鸽", 18);
                if (font.HasCharacter('王'))
                {
                    RogueLog.Info($"[font] UI font: bundled {font.name}, line height {font.lineHeight}");
                    return font;
                }
                RogueLog.Warn($"[font] bundled font loaded without Chinese glyphs: name '{font.name}', dynamic {font.dynamic}, line height {font.lineHeight}, "
                    + $"request {requested}; falling back to OS fonts");
            }
            catch (Exception ex) { RogueLog.Warn($"[font] bundled font failed ({path}): {ex}; falling back to OS fonts"); }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct ManagedSpanWrapper
        {
            public void* Begin;
            public int Length;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr LoadFromFileInjected(ref ManagedSpanWrapper path, uint crc, ulong offset);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr LoadAssetInjected(IntPtr unitySelf, ref ManagedSpanWrapper name, IntPtr type);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void RequestCharactersInjected(IntPtr unitySelf, ref ManagedSpanWrapper characters, int size, int style);

        /// <summary>Dynamic fonts only report glyphs that were rasterized; the interop wrapper of RequestCharactersInTexture has the same span problem as above.</summary>
        private static unsafe bool RequestCharacters(Font font, string characters, int size)
        {
            var icall = IL2CPP.il2cpp_resolve_icall("UnityEngine.Font::RequestCharactersInTexture_Injected");
            var self = font.GetCachedPtr();
            if (icall == IntPtr.Zero || self == IntPtr.Zero)
                return false;
            var call = Marshal.GetDelegateForFunctionPointer<RequestCharactersInjected>(icall);
            fixed (char* p = characters)
            {
                var span = new ManagedSpanWrapper { Begin = p, Length = characters.Length };
                call(self, ref span, size, (int)FontStyle.Normal);
            }
            return true;
        }

        /// <summary>
        /// The string/array interop wrappers of AssetBundle need ReadOnlySpan.GetPinnableReference, which this interop lacks, so the icalls are
        /// called directly. Unity 6 icalls return UnityEngine.Object results as GC handles. Returns the loaded bundle's il2cpp object, kept loaded.
        /// </summary>
        private static unsafe IntPtr LoadAssetBundle(string path)
        {
            var icall = IL2CPP.il2cpp_resolve_icall("UnityEngine.AssetBundle::LoadFromFile_Internal_Injected");
            if (icall == IntPtr.Zero)
                throw new MissingMethodException("UnityEngine.AssetBundle::LoadFromFile_Internal_Injected icall not found");
            var call = Marshal.GetDelegateForFunctionPointer<LoadFromFileInjected>(icall);
            IntPtr handle;
            fixed (char* p = path)
            {
                var span = new ManagedSpanWrapper { Begin = p, Length = path.Length };
                handle = call(ref span, 0, 0);
            }
            return handle == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_gchandle_get_target(handle);
        }

        private static unsafe Font LoadFontAsset(IntPtr bundle, string name)
        {
            var icall = IL2CPP.il2cpp_resolve_icall("UnityEngine.AssetBundle::LoadAsset_Internal_Injected");
            if (icall == IntPtr.Zero)
                throw new MissingMethodException("UnityEngine.AssetBundle::LoadAsset_Internal_Injected icall not found");
            var self = new UnityEngine.Object(bundle).GetCachedPtr();
            var call = Marshal.GetDelegateForFunctionPointer<LoadAssetInjected>(icall);
            IntPtr handle;
            fixed (char* p = name)
            {
                var span = new ManagedSpanWrapper { Begin = p, Length = name.Length };
                handle = call(self, ref span, Il2CppType.Of<Font>().Pointer);
            }
            if (handle == IntPtr.Zero)
                return null;
            var obj = IL2CPP.il2cpp_gchandle_get_target(handle);
            return obj == IntPtr.Zero ? null : new Font(obj);
        }

        private static Font LoadOsFont(string preferred)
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
        public static float EstimateWidth(string text, int fontSize)
        {
            var em = Mathf.Max(1, fontSize);
            var w = 0f;
            var inTag = false;
            if (string.IsNullOrEmpty(text))
                return 0f;
            foreach (var ch in text)
            {
                if (ch == '<') { inTag = true; continue; }
                if (inTag) { if (ch == '>') inTag = false; continue; }
                w += ch >= 0x2E80 ? em : ch == ' ' ? em * 0.3f : em * 0.58f;
            }
            return w * 1.08f;
        }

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
