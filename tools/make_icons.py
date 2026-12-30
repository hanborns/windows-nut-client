"""Draws the app icon and the tray icons. Run from the repository root: python tools/make_icons.py"""
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path("src/NutClient.App/Assets")
SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
BIG = 1024
GREEN, ORANGE, RED, GRAY = "#2FA84F", "#F7A30A", "#E5484D", "#8A8A8A"


def bolt(d, x, y, s, fill):
    points = [(0.60, 0.00), (0.12, 0.56), (0.46, 0.56), (0.36, 1.00), (0.88, 0.40), (0.53, 0.40)]
    d.polygon([(x + px * s, y + py * s) for px, py in points], fill=fill)


def tray(ink, level, color, symbol):
    """Upright battery that fills the canvas, readable at 16 px."""
    im = Image.new("RGBA", (BIG, BIG))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((384, 20, 640, 170), 40, fill=ink)
    d.rounded_rectangle((180, 120, 844, 1004), 130, outline=ink, width=84)
    top, bottom = 250, 874
    if level:
        d.rounded_rectangle((310, bottom - (bottom - top) * level, 714, bottom), 40, fill=color)
    if symbol == "bolt":
        bolt(d, 330, 330, 380, ink if level == 0 else "white")
    if symbol == "alert":
        d.rounded_rectangle((460, 300, 564, 640), 40, fill=color)
        d.ellipse((450, 710, 574, 834), fill=color)
    if symbol == "off":
        d.line((60, 60, 964, 964), fill=(0, 0, 0, 0), width=190)
        d.line((90, 90, 934, 934), fill=color, width=90)
    return im


def app():
    im = Image.new("RGBA", (BIG, BIG))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((32, 32, 992, 992), 220, fill="#0F6CBD")
    d.rounded_rectangle((424, 150, 600, 260), 34, fill="white")
    d.rounded_rectangle((276, 224, 748, 874), 110, fill="white")
    bolt(d, 322, 360, 380, "#0F6CBD")
    return im


def save(im, name):
    frames = [im.resize((s, s), Image.LANCZOS) for s in SIZES]
    frames[-1].save(OUT / f"{name}.ico", sizes=[(s, s) for s in SIZES], append_images=frames[:-1])


OUT.mkdir(parents=True, exist_ok=True)
icon = app()
save(icon, "app")
icon.resize((256, 256), Image.LANCZOS).save(OUT / "app.png")
for theme, ink in (("dark", "#FFFFFF"), ("light", "#1B1B1B")):
    save(tray(ink, 1.0, GREEN, "bolt"), f"online-{theme}")
    save(tray(ink, 0.6, ORANGE, None), f"battery-{theme}")
    save(tray(ink, 0.0, RED, "alert"), f"low-{theme}")
    save(tray(ink, 0.0, GRAY, "off"), f"offline-{theme}")
