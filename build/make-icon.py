"""Draws src/Dysk.App/Assets/dysk.ico (and docs/images/icon.png). Run: python build/make-icon.py

Blue tile (the app accent, #4CA3F5) with a white activity pulse, like the dashboard chart.
Each size is drawn on its own at 8x and downsampled, with a thicker line at small sizes.
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
TOP, BOTTOM = (0x5F, 0xB0, 0xF8), (0x2B, 0x78, 0xD0)
SS = 8


def draw(size: int) -> Image.Image:
    n = size * SS
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))

    # vertical gradient, clipped to a rounded square
    grad = Image.new("RGBA", (n, n))
    gd = ImageDraw.Draw(grad)
    for y in range(n):
        t = y / (n - 1)
        gd.line([(0, y), (n, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,))
    pad = round(n * (0.03 if size >= 32 else 0.0))
    mask = Image.new("L", (n, n), 0)
    ImageDraw.Draw(mask).rounded_rectangle([pad, pad, n - 1 - pad, n - 1 - pad], radius=round(n * 0.22), fill=255)
    img.paste(grad, (0, 0), mask)

    # pulse: flat, spike up, deep dip, back to flat
    d = ImageDraw.Draw(img)
    pts = [(0.16, 0.56), (0.36, 0.56), (0.46, 0.26), (0.58, 0.76), (0.66, 0.56), (0.84, 0.56)]
    if size < 24:  # simpler, bolder at tiny sizes
        pts = [(0.12, 0.56), (0.34, 0.56), (0.46, 0.22), (0.60, 0.80), (0.70, 0.56), (0.88, 0.56)]
    width = round(n * (0.13 if size <= 20 else 0.10 if size <= 32 else 0.075))
    xy = [(x * n, y * n) for x, y in pts]
    d.line(xy, fill="white", width=width, joint="curve")
    r = width / 2
    for x, y in (xy[0], xy[-1]):
        d.ellipse([x - r, y - r, x + r, y + r], fill="white")

    return img.resize((size, size), Image.LANCZOS)


def main() -> None:
    images = [draw(s) for s in SIZES]
    ico = ROOT / "src" / "Dysk.App" / "Assets" / "dysk.ico"
    ico.parent.mkdir(parents=True, exist_ok=True)
    images[-1].save(ico, format="ICO", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    images[-1].save(ROOT / "docs" / "images" / "icon.png")
    print(f"wrote {ico}")


if __name__ == "__main__":
    main()
