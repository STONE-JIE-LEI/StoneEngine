"""Generate hero_tex.png for the StoneEngine.Skeletal v1 fixture.

Provenance: ORIGINAL procedural asset authored for this repository; it is not
derived from any Spine sample or third-party asset. The only dependency is
Pillow (bundled with the harness Python used by the build/test tooling).
Deterministic: running this script always rewrites the same 32x32 RGBA PNG.

Layout (x right, y down, matches StoneEngine coordinates):
  rows  0..15: red   (255, 0, 0, 255)   -> atlas region 'body', size 32x16
  rows 16..31: x 0..15  green (0, 255, 0, 255) -> atlas region 'tip', size 16x16
               x 16..31 transparent (0, 0, 0, 0)
"""
from pathlib import Path

from PIL import Image


def main() -> None:
    out = Path(__file__).with_name("hero_tex.png")
    img = Image.new("RGBA", (32, 32), (0, 0, 0, 0))
    px = img.load()
    for y in range(16):
        for x in range(32):
            px[x, y] = (255, 0, 0, 255)
    for y in range(16, 32):
        for x in range(16):
            px[x, y] = (0, 255, 0, 255)
    img.save(out, format="PNG", optimize=False)
    print(f"wrote {out} ({out.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
