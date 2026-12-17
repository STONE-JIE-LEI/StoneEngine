"""OTF(CFF) → TTF(glyf) 转换：把思源黑体 Regular 转成 TrueType 轮廓。

为什么需要：ImGui 的字体图集走 stb_truetype，只认 glyf（TrueType）
轮廓；CFF/OTTO 会"登记成功但 build 静默失败"，编辑器 UI 变方块。
引擎侧（FontStashSharp）两种都能用，但为了让编辑器与运行时**引用同一个内置字体文件**，
统一转成 TTF。

用法：
  python otf2ttf.py <input.otf> <output.ttf> [max_err]
"""
import sys
from fontTools.ttLib import TTFont, newTable
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.ttGlyphPen import TTGlyphPen


def glyphs_to_quadratic(glyphs, max_err=1.0, reverse_direction=True):
    quadGlyphs = {}
    for gname in glyphs.keys():
        glyph = glyphs[gname]
        ttPen = TTGlyphPen(glyphs)
        cu2quPen = Cu2QuPen(ttPen, max_err, reverse_direction=reverse_direction)
        glyph.draw(cu2quPen)
        quadGlyphs[gname] = ttPen.glyph()
    return quadGlyphs


def convert(input_path, output_path, max_err=1.0):
    font = TTFont(input_path, recalcBBoxes=True, recalcTimestamp=False)
    if "CFF " not in font and "CFF2" not in font:
        raise SystemExit(f"not a CFF font: {input_path}")

    glyphOrder = font.getGlyphOrder()
    glyphSet = font.getGlyphSet()

    print(f"[otf2ttf] glyphs={len(glyphOrder)} max_err={max_err}", flush=True)
    glyphs = glyphs_to_quadratic(glyphSet, max_err=max_err)
    print("[otf2ttf] quadratic conversion done", flush=True)

    glyf = newTable("glyf")
    glyf.glyphs = glyphs
    glyf.glyphOrder = glyphOrder
    font["glyf"] = glyf

    # loca: 由 glyf 重新计算
    loca = newTable("loca")
    font["loca"] = loca

    # maxp 换成 TrueType 版本
    maxp = font["maxp"]
    maxp.tableVersion = 0x00010000
    maxp.maxZones = 1
    maxp.maxTwilightPoints = 0
    maxp.maxStorage = 0
    maxp.maxFunctionDefs = 0
    maxp.maxInstructionDefs = 0
    maxp.maxStackElements = 0
    maxp.maxSizeOfInstructions = 0
    maxp.maxComponentElements = max(
        (len(g.components) if hasattr(g, "components") else 0) for g in glyphs.values()
    ) if glyphs else 0

    # post 用 3.0（不存 glyph 名）：2.0 的名字索引是 uint16，CJK 大字体字形数 > 65535 会溢出。
    # stb_truetype / FontStashSharp 都不需要 glyph 名。
    post = font["post"]
    post.formatType = 3.0

    font["head"].indexToLocFormat = 0  # 写盘时由 fontTools 按实际需要重算

    # sfnt 版本必须从 "OTTO" 改成 TrueType 的 0x00010000，否则 FreeType/stb 报 "SFNT font table missing"。
    font.sfntVersion = "\000\001\000\000"

    for tag in ("CFF ", "CFF2", "VORG", "DSIG"):
        if tag in font:
            del font[tag]

    font.save(output_path)
    print(f"[otf2ttf] saved {output_path}", flush=True)


if __name__ == "__main__":
    src = sys.argv[1]
    dst = sys.argv[2]
    err = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0
    convert(src, dst, err)
