"""Fix two problems in the character and Host sprites.

    python tools/fix_sprites.py

1. Pablo's arms. The sprites in unity/Assets/Resources/Characters came from a cropped copy of
   his art, which cuts both arms at the image edge. They are rebuilt from the full drawings in
   data/visuals/characters/librarian_character, scaled so the figure keeps the height it had
   before (top of the head to the bottom edge) and aligned on the head, so the four
   expressions still line up. The canvas grows sideways instead; the UI sizes portraits by
   height (TextureFit.RefAspect), so Pablo is as tall on screen as before.

2. The stray line. Portraits and the Host are drawn "contain" with Clamp wrapping, so where
   the picture is smaller than its box the GPU repeats the outermost pixel column or row.
   Art that touches the left, right or top edge (Pablo, Mario, Chechu, the Host's wings)
   was smeared into a thin streak. Every sprite gets a transparent margin on those three
   sides (the bottom edge stays: figures are cut by the bottom of the frame on purpose).

Running it again is safe: a sprite that already has its margin is left alone, and Pablo is
always rebuilt from the source drawings at the height recorded in PABLO_HEIGHT.
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))
import import_art  # noqa: E402  (cut_out: white background -> transparent)

RES = ROOT / "unity" / "Assets" / "Resources"
PABLO_SRC = ROOT / "data" / "visuals" / "characters" / "librarian_character"
PABLO_FILES = {
    "neutral": "pablo_anime.jpeg_c17f6b8e.jpg",
    "angry": "Mad_63492562.jpg",
    "sad": "Crying_3c5f4b9d.jpg",
    "nervous": "Nervous_and_Sweating_34ade51f.jpg",
}
# Figure height in pixels on the 1200-pixel-tall canvas, measured on the previous sprites
# (first row with alpha > 120 to the bottom edge). Keeps Pablo as tall as he was.
PABLO_HEIGHT = 1147
CANVAS_H = 1200
SPRITE_W = 900  # width of the other characters' canvases before the margin
MARGIN = 24  # transparent pixels kept free on the left, right and top
SOLID = 120
EDGE = 3  # pixels of soft edge measured from the removed background
SPECK_REACH = 4  # a white speck this close to the background is background too
HOLE_MIN = 0.001  # enclosed white area, as a share of the image, that counts as background


def cut_out_with_holes(img: Image.Image) -> Image.Image:
    """import_art.cut_out, plus the white background enclosed by the figure (between an arm and the
    body). cut_out only removes white connected to the border, so those gaps stayed white.
    Small white areas (teeth, eye highlights, shirt) are kept: a hole must cover at least
    HOLE_MIN of the image."""
    rgb = np.asarray(img.convert("RGB")).astype(np.float32)
    lo = rgb.min(axis=2)
    spread = rgb.max(axis=2) - lo
    near_white = (lo >= 232) & (spread <= 24)
    labels, n = ndimage.label(near_white)
    border = set(np.unique(np.concatenate([labels[0], labels[:, 0], labels[:, -1]]))) - {0}
    sizes = ndimage.sum(near_white, labels, range(1, n + 1))
    holes = [i + 1 for i, s in enumerate(sizes) if s >= HOLE_MIN * lo.size and (i + 1) not in border]
    bg = np.isin(labels, list(border | set(holes)))
    # Specks: paper trapped in a notch between strands of hair, too small to count as a hole.
    # Pure white and right next to the background; teeth and highlights sit inside the ink.
    near_bg = ndimage.binary_dilation(bg, iterations=SPECK_REACH)
    for i in range(1, n + 1):
        if i in border or i in holes:
            continue
        part = labels == i
        if (near_bg & part).any() and lo[part].mean() >= 245:
            bg |= part
    # Drop stray single background pixels inside the figure, but keep the thin slivers of paper in
    # the notches between hair strands and pages: they touch the open background.
    opened = ndimage.binary_opening(bg, iterations=1)
    bg = opened | (bg & ndimage.binary_dilation(opened, iterations=2))
    # Soft edge without a light halo. The art is outlined in black ink, so an edge pixel is ink
    # blended with the white paper: it takes the colour of the nearest solid pixel inside the
    # figure, and its opacity is how far it is from white relative to that colour. (cut_out kept
    # the pixel's own colour, which left a pale one-pixel line from the white and JPEG ringing.)
    band = ndimage.binary_dilation(bg, iterations=EDGE) & ~bg
    core = ~bg & ~band
    lum = rgb @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    _, (iy, ix) = ndimage.distance_transform_edt(~core, return_indices=True)
    inner = rgb[iy, ix]
    inner_lum = lum[iy, ix]
    soft = np.clip((255.0 - lum) / np.maximum(255.0 - inner_lum, 40.0), 0.0, 1.0)
    alpha = np.where(bg, 0.0, np.where(band, soft, 1.0))
    rgb = np.where(band[..., None], inner, rgb)
    # Last pass: a light pixel touching the background and surrounded by ink is a speck of paper
    # left at the tip of a notch (JPEG noise kept it out of the masks above).
    out_lum = rgb @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    clear = ndimage.binary_dilation(alpha < 0.05, iterations=2)
    inky = ndimage.uniform_filter(((out_lum < 90) | (alpha < 0.05)).astype(np.float32), size=5) > 0.75
    alpha = np.where(clear & inky & (out_lum > 150) & (alpha > 0), 0.0, alpha)
    return Image.fromarray(np.dstack([rgb, alpha * 255.0]).round().astype(np.uint8), "RGBA")


def solid_box(a: np.ndarray) -> tuple[int, int, int, int]:
    ys, xs = np.where(a > SOLID)
    return int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())


def head_x(a: np.ndarray) -> float:
    """Centre of the top 12% of the figure: the head, which does not move between expressions."""
    x0, y0, x1, y1 = solid_box(a)
    band = a[y0:y0 + max(1, (y1 - y0) * 12 // 100)] > SOLID
    xs = np.where(band.any(axis=0))[0]
    return (xs.min() + xs.max()) / 2


def rebuild_pablo() -> None:
    figures = {}
    for expr, name in PABLO_FILES.items():
        img = cut_out_with_holes(Image.open(PABLO_SRC / name))
        a = np.asarray(img)[:, :, 3]
        x0, y0, x1, y1 = solid_box(a)
        img = img.crop((0, y0, img.width, y1 + 1))  # top of the head to the bottom edge
        scale = PABLO_HEIGHT / img.height
        img = img.resize((round(img.width * scale), PABLO_HEIGHT), Image.LANCZOS)
        a = np.asarray(img)[:, :, 3]
        figures[expr] = (img, head_x(a), solid_box(a))

    # One canvas width for all four, so swapping expressions never shifts the head.
    left = max(hx - box[0] for _, hx, box in figures.values())
    right = max(box[2] - hx for _, hx, box in figures.values())
    half = int(np.ceil(max(left, right))) + MARGIN + 1
    width = 2 * half
    for expr, (img, hx, _) in figures.items():
        canvas = Image.new("RGBA", (width, CANVAS_H), (0, 0, 0, 0))
        canvas.alpha_composite(img, (round(half - hx), CANVAS_H - img.height))
        clear_edges(canvas).save(RES / "Characters" / f"pablo_{expr}.png", optimize=True)
        print(f"  pablo_{expr}.png  {width}x{CANVAS_H}")


def clear_edges(img: Image.Image) -> Image.Image:
    """Zero the alpha of the outermost row/columns (left, right, top) left by resampling."""
    a = np.asarray(img).copy()
    a[:MARGIN // 2, :, 3] = 0
    a[:, :MARGIN // 2, 3] = 0
    a[:, -(MARGIN // 2):, 3] = 0
    return Image.fromarray(a, "RGBA")


def add_margin(path: Path, top: bool) -> None:
    img = Image.open(path).convert("RGBA")
    dy = MARGIN if top else 0
    canvas = Image.new("RGBA", (img.width + 2 * MARGIN, img.height + dy), (0, 0, 0, 0))
    canvas.paste(img, (MARGIN, dy))
    canvas.save(path, optimize=True)
    print(f"  {path.relative_to(RES)}  {img.width}x{img.height} -> {canvas.width}x{canvas.height}")


def main() -> int:
    print("Pablo, rebuilt from the full drawings:")
    rebuild_pablo()
    print("Transparent margins:")
    for path in sorted((RES / "Characters").glob("*.png")):
        # Victim cut-outs sit inside the crime-scene photo; Pablo already has his margin.
        if path.stem.endswith("_victim") or path.stem.startswith("pablo_"):
            continue
        # Every expression gets the same margin, so they still line up. Sides only: character
        # canvases keep their height (the UI sizes portraits by it). Width 900 = not done yet.
        if Image.open(path).width == SPRITE_W:
            add_margin(path, top=False)
    for path in sorted((RES / "Host").glob("*.png")):
        a = np.asarray(Image.open(path).convert("RGBA"))[:, :, 3]
        if a[0].max() > 0 or a[:, 0].max() > 0 or a[:, -1].max() > 0:  # art touches an edge
            add_margin(path, top=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
