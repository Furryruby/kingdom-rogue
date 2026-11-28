"""
Build src/Assets/kingdomrogue_font.bundle: a Unity 6 AssetBundle holding one dynamic Font whose font data is NotoSansSC-Rogue.ttf.

IL2CPP builds strip Font(string path), so the font ships as an asset instead. No Unity editor is needed: any Unity 6000.0.x
AssetBundle that contains a dynamic Font (with type trees) is used as a structural template; everything except the
AssetBundle object, that Font, its material and its (empty) texture is removed, and the Font's data and metrics are replaced.

Usage: py tools/font/MakeFontBundle.py <template.bundle> [ttf] [out]
"""
import os
import sys

import UnityPy
from fontTools.ttLib import TTFont

ASSET_PATH = "assets/kingdomrogue/notosanssc-rogue.ttf"
BUNDLE_NAME = "kingdomrogue_font"
FONT_NAME = "NotoSansSC-Rogue"
FONT_SIZE = 18.0
# Glyphs outside the subset (e.g. rare characters in save names) fall back to these OS fonts.
OS_FALLBACKS = ["Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC", "SimHei", "Arial Unicode MS"]

here = os.path.dirname(os.path.abspath(__file__))
src_assets = os.path.join(here, "..", "..", "src", "Assets")
template = sys.argv[1]
ttf_path = sys.argv[2] if len(sys.argv) > 2 else os.path.join(src_assets, "NotoSansSC-Rogue.ttf")
out_path = sys.argv[3] if len(sys.argv) > 3 else os.path.join(src_assets, BUNDLE_NAME + ".bundle")

ttf = open(ttf_path, "rb").read()
tt = TTFont(ttf_path)
upm = tt["head"].unitsPerEm
hhea = tt["hhea"]
family = tt["name"].getDebugName(1)
ascent = hhea.ascent * FONT_SIZE / upm
descent = hhea.descent * FONT_SIZE / upm
line_spacing = (hhea.ascent - hhea.descent + hhea.lineGap) * FONT_SIZE / upm

env = UnityPy.load(template)
bundle = next(iter(env.files.values()))
cab = next(iter(env.objects)).assets_file

ab = next(o for o in cab.objects.values() if o.type.name == "AssetBundle")
font = next(o for o in cab.objects.values() if o.type.name == "Font" and o.read_typetree()["m_ConvertCase"] == -2)
ft = font.read_typetree()
mat_id = ft["m_DefaultMaterial"]["m_PathID"]
tex_id = ft["m_Texture"]["m_PathID"]
mat = cab.objects[mat_id]
mt = mat.read_typetree()

default_res = [i for i, e in enumerate(cab.externals) if e.path.lower().endswith("unity default resources")]
if not default_res or mt["m_Shader"]["m_FileID"] != default_res[0] + 1:
    sys.exit(f"template font material does not use a built-in shader: {mt['m_Shader']}")

keep = {ab.path_id, font.path_id, mat_id, tex_id}
for pid in [p for p in cab.objects if p not in keep]:
    del cab.objects[pid]
cab.externals[:] = [cab.externals[default_res[0]]]

mt["m_Shader"]["m_FileID"] = 1
mat.save_typetree(mt)

ft.update(
    m_Name=FONT_NAME,
    m_FontSize=FONT_SIZE,
    m_LineSpacing=line_spacing,
    m_Ascent=ascent,
    m_Descent=descent,
    m_FontData=list(ttf),
    m_FontNames=OS_FALLBACKS,
    m_FallbackFonts=[],
    m_CharacterRects=[],
    m_KerningValues=[],
)
font.save_typetree(ft)

at = ab.read_typetree()
preload = [{"m_FileID": 0, "m_PathID": p} for p in (font.path_id, mat_id, tex_id)]
at.update(
    m_Name=BUNDLE_NAME,
    m_AssetBundleName=BUNDLE_NAME,
    m_PreloadTable=preload,
    m_Container=[(ASSET_PATH, {"preloadIndex": 0, "preloadSize": len(preload), "asset": {"m_FileID": 0, "m_PathID": font.path_id}})],
    m_MainAsset={"preloadIndex": 0, "preloadSize": 0, "asset": {"m_FileID": 0, "m_PathID": 0}},
    m_Dependencies=[],
)
ab.save_typetree(at)

data = bundle.save(packer="lz4")
with open(out_path, "wb") as f:
    f.write(data)
print(f"{out_path}: {len(data)} bytes, font '{family}' {len(ttf)} bytes, ascent {ascent:.2f} descent {descent:.2f} line {line_spacing:.2f}")

check = UnityPy.load(out_path)
for o in check.objects:
    t = o.read_typetree()
    print("  ", o.type.name, o.path_id, t.get("m_Name"), f"<{len(t['m_FontData'])} font bytes>" if "m_FontData" in t else "")
