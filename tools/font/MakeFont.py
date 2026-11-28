"""Builds src/Assets/NotoSansSC-Rogue.ttf: Noto Sans SC (SIL OFL) at Regular weight, cut down to GB2312 + ASCII
+ every non-ASCII character used in the mod source, so the UI font is the same on every machine.

Usage: py tools/font/MakeFont.py <NotoSansSC[wght].ttf>
"""
import glob, io, os, sys
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset

repo = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
src_font = sys.argv[1]
out = os.path.join(repo, "src", "Assets", "NotoSansSC-Rogue.ttf")

chars = set(chr(c) for c in range(0x20, 0x7F))
for hi in range(0xB0, 0xF8):
    for lo in range(0xA1, 0xFF):
        try:
            chars.add(bytes([hi, lo]).decode("gb2312"))
        except UnicodeDecodeError:
            pass
for hi in range(0xA1, 0xB0):  # GB2312 symbols / full-width punctuation
    for lo in range(0xA1, 0xFF):
        try:
            chars.add(bytes([hi, lo]).decode("gb2312"))
        except UnicodeDecodeError:
            pass
for path in glob.glob(os.path.join(repo, "src", "**", "*.cs"), recursive=True):
    with io.open(path, encoding="utf-8-sig") as f:
        chars.update(ch for ch in f.read() if ord(ch) > 0x7F)
chars.update("ⅠⅡⅢⅣⅤⅥⅦⅧⅨⅩ·—…「」『』【】《》〈〉、，。：；！？（）％＋－×÷→←↑↓★☆●○■□◆◇▲△▼▽✓✗")

font = TTFont(src_font)
if "fvar" in font:
    font = instancer.instantiateVariableFont(font, {"wght": 400})
opts = subset.Options()
opts.layout_features = ["*"]
opts.name_IDs = ["*"]
opts.name_legacy = True
opts.name_languages = ["*"]
opts.notdef_outline = True
opts.hinting = False
sub = subset.Subsetter(opts)
sub.populate(text="".join(chars))
sub.subset(font)
os.makedirs(os.path.dirname(out), exist_ok=True)
font.save(out)
print(f"{len(chars)} chars -> {out} ({os.path.getsize(out) / 1024 / 1024:.2f} MB)")
