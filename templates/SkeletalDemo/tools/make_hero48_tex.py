from PIL import Image, ImageDraw
import math, os
W = H = 32
img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
px = img.load()
for y in range(16):
    for x in range(16):
        # diamond ribbon centred in the 16x16 region, with soft edges + highlight
        dx = abs(x - 7.5) / 7.5
        dy = abs(y - 7.5) / 7.5
        d = dx ** 2.2 + dy ** 2.2
        if d <= 1.0:
            a = 255 if d <= 0.72 else int(255 * (1.0 - (d - 0.72) / 0.28))
            shade = 190 + int(65 * (1.0 - ((x + y) / 30.0)))
            px[x, y] = (shade, shade, shade, max(0, min(255, a)))
img.save(r"templates/SkeletalDemo/Data/Content/SkeletalDemo/hero48_tex.png")
print("png", img.size)
