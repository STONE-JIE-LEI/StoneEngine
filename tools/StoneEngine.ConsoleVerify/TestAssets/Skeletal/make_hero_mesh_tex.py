"""Generate the P2-A hero_mesh page textures.

Provenance: ORIGINAL procedural assets authored for this repository; not derived
from any Spine sample or third-party asset. Only dependency: Pillow (bundled with
the harness Python). Deterministic: rerunning rewrites identical PNG bytes.

Pages (x right, y down, matching StoneEngine coordinates):
  hero_mesh_tex.png        64x32 RGBA  -> page 0 "Characters/hero_mesh_tex"
      region cloak   (0,0,32,32): 2x2 quadrants 16x16
          TL (64,64,255,255)  TR (64,255,64,255)
          BL (255,180,64,255) BR (255,64,200,255)
      region badge   (32,0,16,16): solid yellow (255,255,0,255)
      region tag     (48,0,8,8)  : solid cyan   (0,255,255,255)
      all other pixels transparent (0,0,0,0)
  hero_mesh_extra_tex.png  32x32 RGBA  -> page 1 "Characters/hero_mesh_extra_tex"
      region cloak_alt (0,0,32,32): 2x2 quadrants 16x16
          TL (255,128,0,255)  TR (0,128,255,255)
          BL (128,255,0,255)  BR (255,0,128,255)
"""
from pathlib import Path

from PIL import Image


def fill_quadrants(img: Image.Image, x0: int, y0: int, size: int, colors) -> None:
    half = size // 2
    px = img.load()
    for qy in range(2):
        for qx in range(2):
            color = colors[qy * 2 + qx]
            for y in range(y0 + qy * half, y0 + (qy + 1) * half):
                for x in range(x0 + qx * half, x0 + (qx + 1) * half):
                    px[x, y] = color


def main() -> None:
    here = Path(__file__).resolve().parent

    page0 = Image.new("RGBA", (64, 32), (0, 0, 0, 0))
    fill_quadrants(page0, 0, 0, 32, [(64, 64, 255, 255), (64, 255, 64, 255),
                                       (255, 180, 64, 255), (255, 64, 200, 255)])
    p0 = page0.load()
    for y in range(16):  # badge region at (32,0) 16x16
        for x in range(32, 48):
            p0[x, y] = (255, 255, 0, 255)
    for y in range(8):  # tag region at (48,0) 8x8
        for x in range(48, 56):
            p0[x, y] = (0, 255, 255, 255)
    out0 = here / "hero_mesh_tex.png"
    page0.save(out0, format="PNG", optimize=False)

    page1 = Image.new("RGBA", (32, 32), (0, 0, 0, 0))
    fill_quadrants(page1, 0, 0, 32, [(255, 128, 0, 255), (0, 128, 255, 255),
                                       (128, 255, 0, 255), (255, 0, 128, 255)])
    out1 = here / "hero_mesh_extra_tex.png"
    page1.save(out1, format="PNG", optimize=False)

    print(f"wrote {out0} ({out0.stat().st_size} bytes)")
    print(f"wrote {out1} ({out1.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
