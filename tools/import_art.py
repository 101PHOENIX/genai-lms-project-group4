"""Import the team's static art from data/visuals into the Unity project.

    python tools/import_art.py            # writes unity/Assets/Resources/{Characters,Backgrounds}
    python tools/import_art.py --check    # only reports what it would do

Characters (data/visuals/characters/<folder>/*.jpg, white background):
  * folder -> character id (FOLDER_TO_ID), file name -> expression:
      "<name>_anime" = neutral, Mad/Angry = angry, Crying = sad, Nervous = nervous
  * the white background is removed locally (flood fill from the border, so white clothes
    inside the black ink outlines are kept), edges are anti-aliased and de-fringed
  * every sprite is padded to the same 3:4 canvas (bottom-centred) and resized to 900x1200,
    so all expressions of a character line up exactly when the UI swaps them
  -> Characters/<id>_<expression>.png

Locations (data/visuals/locations/*.jpeg) -> Backgrounds/<location id>.jpg (16:9, max 1920 wide).
Extra generated art (dorm, host, map) is copied if present in data/visuals/generated/.

Needs Pillow, numpy and scipy.
"""
from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "data" / "visuals"
DST = ROOT / "unity" / "Assets" / "Resources"

# data folder -> game character id (narrative/game_context.json)
FOLDER_TO_ID = {
    "swimmer_character": "alba",
    "chapel_character": "marco",
    "dancer": "chechu",
    "gym_character": "mario",
    "chef_character": "angela",
    "greenhouse_character": "andrea",
    "it_character": "doruk",
    "alchemist_character": "borja",
    "librarian_character": "pablo",
    "nurse_character": "jesus",
}

# data file stem -> game location id (narrative/game_context.json "locations")
LOCATION_FILES = {
    "lunch": "cafeteria",
    "gym": "gym",
    "pool": "swimming_pool",
    "nursery": "infirmary",
    "studyroom": "library",
    "laboratory": "laboratory",
    "dancing": "dance_room",
    "it": "computer_lab",
    "apothecary": "greenhouse",
    "church": "chapel",
}

SPRITE_W, SPRITE_H = 900, 1200
BG_MAX_W = 1920


def expression_of(filename: str) -> str | None:
    n = filename.lower()
    if "_anime" in n:
        return "neutral"
    if n.startswith(("mad", "angry")):
        return "angry"
    if "crying" in n:
        return "sad"
    if "nervous" in n:
        return "nervous"
    return None


def cut_out(img: Image.Image) -> Image.Image:
    """White background -> transparent. Only white connected to the border is removed."""
    rgb = np.asarray(img.convert("RGB")).astype(np.float32)
    lo = rgb.min(axis=2)
    spread = rgb.max(axis=2) - lo
    near_white = (lo >= 232) & (spread <= 24)

    labels, _ = ndimage.label(near_white)
    # Seed from top, left and right only: waist-up sprites are cut by the bottom edge, so white
    # clothes (lab coat, chef jacket) touch it and would be flooded from there.
    border = np.unique(np.concatenate([labels[0], labels[:, 0], labels[:, -1]]))
    border = border[border > 0]
    bg = np.isin(labels, border)
    bg = ndimage.binary_opening(bg, iterations=1)  # drop single stray pixels

    # Soft edge: in a thin band next to the background, alpha follows how far from white the pixel is.
    band = ndimage.binary_dilation(bg, iterations=2) & ~bg
    alpha = np.where(bg, 0.0, 1.0)
    soft = np.clip((255.0 - lo) / 70.0, 0.0, 1.0)
    alpha = np.where(band, soft, alpha)

    # De-fringe: remove the white that was blended into semi-transparent edge pixels.
    a = alpha[..., None]
    safe = np.maximum(a, 1e-3)
    rgb = np.where(a > 0, (rgb - (1.0 - a) * 255.0) / safe, 0.0)
    rgb = np.clip(rgb, 0, 255)

    out = np.dstack([rgb, alpha * 255.0]).round().astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def to_canvas(img: Image.Image) -> Image.Image:
    """Pad to 3:4 (bottom-centred, transparent) then resize to SPRITE_W x SPRITE_H."""
    w, h = img.size
    target = SPRITE_W / SPRITE_H
    if w / h > target:
        cw, ch = w, round(w / target)
    else:
        cw, ch = round(h * target), h
    canvas = Image.new("RGBA", (cw, ch), (0, 0, 0, 0))
    canvas.paste(img, ((cw - w) // 2, ch - h))
    return canvas.resize((SPRITE_W, SPRITE_H), Image.LANCZOS)


def import_characters(check: bool) -> list[str]:
    problems = []
    out = DST / "Characters"
    out.mkdir(parents=True, exist_ok=True)
    for folder, cid in FOLDER_TO_ID.items():
        d = SRC / "characters" / folder
        if not d.is_dir():
            problems.append(f"missing folder {d}")
            continue
        seen = {}
        for f in sorted(d.iterdir()):
            if f.suffix.lower() not in (".jpg", ".jpeg", ".png"):
                continue
            expr = expression_of(f.name)
            if expr is None:
                problems.append(f"{f.name}: unknown expression, skipped")
                continue
            if expr in seen:
                problems.append(f"{cid}: two '{expr}' images ({seen[expr]}, {f.name})")
                continue
            seen[expr] = f.name
            dest = out / f"{cid}_{expr}.png"
            print(f"  {folder}/{f.name} -> {dest.relative_to(ROOT)}")
            if not check:
                to_canvas(cut_out(Image.open(f))).save(dest, optimize=True)
        for expr in ("neutral", "angry", "sad", "nervous"):
            if expr not in seen:
                problems.append(f"{cid}: no '{expr}' expression")
    return problems


def import_backgrounds(check: bool) -> list[str]:
    problems = []
    out = DST / "Backgrounds"
    out.mkdir(parents=True, exist_ok=True)
    for stem, loc in LOCATION_FILES.items():
        matches = [p for p in (SRC / "locations").glob(stem + ".*") if p.suffix.lower() in (".jpg", ".jpeg", ".png")]
        if not matches:
            problems.append(f"missing location image '{stem}'")
            continue
        dest = out / f"{loc}.jpg"
        print(f"  locations/{matches[0].name} -> {dest.relative_to(ROOT)}")
        if not check:
            im = Image.open(matches[0]).convert("RGB")
            if im.width > BG_MAX_W:
                im = im.resize((BG_MAX_W, round(im.height * BG_MAX_W / im.width)), Image.LANCZOS)
            im.save(dest, quality=92, optimize=True)
    return problems


def import_generated(check: bool) -> list[str]:
    """Optional AI-generated extras: dorm background, Host sprite, school map."""
    gen = SRC / "generated"
    jobs = [("dorm", DST / "Backgrounds" / "dorm.jpg", False),
            ("map", DST / "Backgrounds" / "map.jpg", False),
            ("host", DST / "Host" / "host.png", True)]
    problems = []
    for stem, dest, sprite in jobs:
        src = next((p for p in gen.glob(stem + ".*")), None) if gen.is_dir() else None
        if src is None:
            problems.append(f"no generated '{stem}' image (optional)")
            continue
        print(f"  generated/{src.name} -> {dest.relative_to(ROOT)}")
        if check:
            continue
        dest.parent.mkdir(parents=True, exist_ok=True)
        im = Image.open(src)
        if sprite:
            to_canvas(cut_out(im)).save(dest, optimize=True)
        else:
            im.convert("RGB").save(dest, quality=92, optimize=True)
    return problems


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true", help="report only, write nothing")
    a = ap.parse_args()
    problems = import_characters(a.check) + import_backgrounds(a.check) + import_generated(a.check)
    for p in problems:
        print("WARN:", p)
    hard = [p for p in problems if "(optional)" not in p]
    print("done" if not hard else f"{len(hard)} problem(s)")
    return 1 if hard else 0


if __name__ == "__main__":
    sys.exit(main())
