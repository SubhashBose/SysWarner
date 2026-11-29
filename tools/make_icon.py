"""Generates src/SysWarner/SysWarner.ico: a thermometer on a dark blue tile, with an amber warning badge.

Each size is drawn separately (supersampled, then downscaled) so small sizes stay crisp:
16 and 24 px leave out the badge, which would just be a smudge there.

Usage: python3 tools/make_icon.py   (needs Pillow)
"""
from pathlib import Path

from PIL import Image, ImageDraw

SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
OUT = Path(__file__).resolve().parent.parent / "src" / "SysWarner" / "SysWarner.ico"

TILE_TOP = (38, 70, 115)
TILE_BOTTOM = (16, 32, 58)
GLASS = (245, 247, 250)
MERCURY = (229, 57, 53)
BADGE = (255, 179, 0)
BADGE_EDGE = (16, 32, 58)
MARK = (30, 30, 30)


def draw(size: int) -> Image.Image:
    ss = 8 if size <= 48 else 4  # supersampling factor
    n = size * ss
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    def px(v: float) -> int:  # coordinates are given on a 0..100 grid
        return round(v * n / 100)

    # Tile: rounded square with a vertical gradient.
    radius = px(18)
    mask = Image.new("L", (n, n), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, n - 1, n - 1], radius, fill=255)
    gradient = Image.new("RGBA", (n, n))
    gd = ImageDraw.Draw(gradient)
    for y in range(n):
        t = y / (n - 1)
        gd.line([(0, y), (n, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(TILE_TOP, TILE_BOTTOM)))
    img.paste(gradient, (0, 0), mask)

    small = size <= 24
    # Thermometer: centered when there's no badge, shifted left to make room for it otherwise.
    cx = 50 if small else 40
    tube_w = 28 if small else 18
    bulb_r = 24 if small else 16
    top, bulb_cy = (6, 70) if small else (10, 70)

    # Glass: tube + bulb.
    d.rounded_rectangle([px(cx - tube_w / 2), px(top), px(cx + tube_w / 2), px(bulb_cy)], px(tube_w / 2), fill=GLASS)
    d.ellipse([px(cx - bulb_r), px(bulb_cy - bulb_r), px(cx + bulb_r), px(bulb_cy + bulb_r)], fill=GLASS)

    # Mercury: inner column filled high (it's a warning, after all) + inner bulb.
    inset = 6.5 if small else 4.5
    in_w = tube_w - 2 * inset
    d.rounded_rectangle([px(cx - in_w / 2), px(top + 14), px(cx + in_w / 2), px(bulb_cy)], px(in_w / 2), fill=MERCURY)
    d.ellipse([px(cx - bulb_r + inset), px(bulb_cy - bulb_r + inset),
               px(cx + bulb_r - inset), px(bulb_cy + bulb_r - inset)], fill=MERCURY)

    # Scale ticks on the tube (only where there's room for them).
    if size >= 48:
        for y in (24, 34, 44, 54):
            d.line([px(cx + tube_w / 2 + 2), px(y), px(cx + tube_w / 2 + 8), px(y)], fill=GLASS, width=max(ss, px(2.2)))

    # Warning badge: amber triangle with "!" in the bottom-right corner.
    if not small:
        edge = 3.5
        tri = [(px(74), px(48)), (px(93), px(89)), (px(55), px(89))]
        outline = [(px(74), px(48 - edge * 2)), (px(93 + edge * 1.7), px(89 + edge)), (px(55 - edge * 1.7), px(89 + edge))]
        d.polygon(outline, fill=BADGE_EDGE)
        d.polygon(tri, fill=BADGE)
        d.rounded_rectangle([px(71.5), px(61), px(76.5), px(77)], px(2.5), fill=MARK)
        d.ellipse([px(71.5), px(80), px(76.5), px(85)], fill=MARK)

    img.putalpha(mask)  # keep the badge outline inside the rounded tile
    return img.resize((size, size), Image.LANCZOS)


def main() -> None:
    images = [draw(s) for s in SIZES]
    images[-1].save(OUT, format="ICO", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    print(f"wrote {OUT} ({OUT.stat().st_size} bytes)")


if __name__ == "__main__":
    main()
