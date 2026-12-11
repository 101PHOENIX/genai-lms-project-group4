"""Bake a "victim on the floor" sprite for every character, for the crime-scene photo of the autopsy report.

    python tools/make_victim_sprites.py      # -> unity/Assets/Resources/Characters/<id>_victim.png

Each sprite is the character's own art (sad expression), lying on their side, a bit pale, with the cut edge of the
waist-up art faded out, in a pool of blood spreading from the head. The game places it on the crime room
background (CrimeScenePhoto.cs). Needs Pillow and numpy.
"""
from __future__ import annotations

import json
import random
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageEnhance, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
CHARS = ROOT / "unity" / "Assets" / "Resources" / "Characters"
CTX = ROOT / "unity" / "Assets" / "Resources" / "Data" / "game_context.json"
OUT_W, OUT_H = 1100, 620


def body(cid: str) -> Image.Image:
    src = CHARS / f"{cid}_sad.png"
    if not src.exists():
        src = CHARS / f"{cid}_neutral.png"
    im = Image.open(src).convert("RGBA")
    im = im.crop(im.getbbox())
    # Fade the bottom quarter (where the waist-up art is cut) so the body seems to continue off the floor.
    a = np.asarray(im, dtype=np.float32)
    h = a.shape[0]
    ramp = np.clip((h - np.arange(h)) / (h * 0.28), 0, 1)[:, None]
    a[..., 3] *= ramp
    im = Image.fromarray(a.astype(np.uint8), "RGBA")
    # pale, slightly desaturated
    rgb = ImageEnhance.Color(im.convert("RGB")).enhance(0.75)
    rgb = ImageEnhance.Brightness(rgb).enhance(0.9)
    im = Image.merge("RGBA", (*rgb.split(), im.getchannel("A")))
    im = im.resize((round(im.width * 560 / im.height), 560), Image.LANCZOS)
    return im.rotate(84, expand=True, resample=Image.BICUBIC)  # head to the left, lying on the floor


def blood(seed: int, head_xy: tuple[int, int]) -> Image.Image:
    layer = Image.new("RGBA", (OUT_W, OUT_H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    rng = random.Random(seed)
    hx, hy = head_xy
    red, dark = (112, 4, 10, 240), (70, 0, 6, 245)
    # main pool from the head, flattened (floor perspective), irregular outline from overlapping blobs
    for _ in range(26):
        r = rng.uniform(40, 120)
        x = hx + rng.gauss(60, 110)
        y = hy + rng.gauss(30, 34)
        d.ellipse([x - r * 1.7, y - r * 0.5, x + r * 1.7, y + r * 0.5], fill=red)
    for _ in range(10):
        r = rng.uniform(25, 60)
        x = hx + rng.gauss(30, 60)
        y = hy + rng.gauss(20, 18)
        d.ellipse([x - r * 1.6, y - r * 0.45, x + r * 1.6, y + r * 0.45], fill=dark)
    for _ in range(14):  # drops
        r = rng.uniform(4, 11)
        x = hx + rng.uniform(-260, 520)
        y = hy + rng.uniform(-40, 150)
        d.ellipse([x - r * 1.6, y - r, x + r * 1.6, y + r], fill=red)
    layer = layer.filter(ImageFilter.GaussianBlur(1.2))
    # glossy highlight
    hl = Image.new("RGBA", (OUT_W, OUT_H), (0, 0, 0, 0))
    ImageDraw.Draw(hl).ellipse([hx - 60, hy - 4, hx + 110, hy + 16], fill=(255, 120, 120, 70))
    return Image.alpha_composite(layer, hl.filter(ImageFilter.GaussianBlur(5)))


def main() -> int:
    ids = [c["id"] for c in json.loads(CTX.read_text(encoding="utf-8"))["characters"]]
    for i, cid in enumerate(ids):
        b = body(cid)
        x0 = (OUT_W - b.width) // 2 + 40
        y0 = OUT_H - b.height - 40
        out = blood(1000 + i, (x0 + 150, y0 + b.height // 2 + 70))
        shadow = Image.new("RGBA", b.size, (0, 0, 0, 0))
        shadow.putalpha(b.getchannel("A").point(lambda v: int(v * 0.5)))
        out.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(8)), (x0 + 10, y0 + 14))
        out.alpha_composite(b, (x0, y0))
        out = out.crop(out.getbbox())
        dest = CHARS / f"{cid}_victim.png"
        out.save(dest, optimize=True)
        print(f"{dest.relative_to(ROOT)} {out.size}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
