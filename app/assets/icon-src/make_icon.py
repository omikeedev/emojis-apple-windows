import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

S = 1024
y, x = np.mgrid[0:S, 0:S].astype(np.float32)


def circle(cx, cy, r):
    return (x - cx) ** 2 + (y - cy) ** 2 <= r ** 2


def ellipse(cx, cy, rx, ry, ang=0.0):
    c, s = np.cos(ang), np.sin(ang)
    u = (x - cx) * c + (y - cy) * s
    v = -(x - cx) * s + (y - cy) * c
    return (u / rx) ** 2 + (v / ry) ** 2 <= 1


def layer(mask, rgb, blur=2):
    a = Image.fromarray((mask * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(blur))
    im = Image.new("RGBA", (S, S), rgb + (0,))
    im.putalpha(a)
    return im


body = (circle(395, 590, 300) | circle(629, 590, 300) | ellipse(512, 700, 330, 250)) & ~ellipse(512, 300, 70, 55)
body &= ~(ellipse(512, 965, 90, 40))

d = np.sqrt((x - 380) ** 2 + (y - 430) ** 2) / 620
d = np.clip(d, 0, 1)[..., None]
light = np.array([196, 240, 112], np.float32)
dark = np.array([58, 140, 32], np.float32)
rgb = light * (1 - d) + dark * d
shade = Image.fromarray(np.dstack([rgb, body * 255]).astype(np.uint8), "RGBA")
shade.putalpha(Image.fromarray((body * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(2)))

out = Image.new("RGBA", (S, S), (0, 0, 0, 0))

stem = Image.new("RGBA", (S, S))
ImageDraw.Draw(stem).line([(505, 380), (528, 250), (560, 165)], fill=(110, 72, 40, 255), width=46, joint="curve")
ImageDraw.Draw(stem).ellipse([537, 142, 583, 188], fill=(110, 72, 40, 255))
out.alpha_composite(stem)

leaf = ellipse(660, 240, 120, 52, -0.45)
lg = np.sqrt((x - 600) ** 2 + (y - 270) ** 2) / 220
lg = np.clip(lg, 0, 1)[..., None]
lrgb = np.array([120, 200, 70], np.float32) * (1 - lg) + np.array([46, 120, 36], np.float32) * lg
leaf_im = Image.fromarray(np.dstack([lrgb, leaf * 255]).astype(np.uint8), "RGBA")
leaf_im.putalpha(Image.fromarray((leaf * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(2)))
ImageDraw.Draw(leaf_im).line([(560, 285), (765, 192)], fill=(40, 105, 30, 200), width=8)
out.alpha_composite(leaf_im)

out.alpha_composite(shade)
hl = layer(ellipse(320, 480, 62, 118, 0.45), (255, 255, 255), 28)
hl.putalpha(hl.getchannel("A").point(lambda v: int(v * 0.55)))
out.alpha_composite(hl)

out = out.crop(out.getbbox())
side = max(out.size) + 40
sq = Image.new("RGBA", (side, side))
sq.alpha_composite(out, ((side - out.width) // 2, (side - out.height) // 2))
sq = sq.resize((256, 256), Image.LANCZOS)
sq.save(sys.argv[1], sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
sq.save(sys.argv[2])
