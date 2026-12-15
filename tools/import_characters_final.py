"""Import the final character art (characters_final.zip, already on a transparent background) into Unity.

    python tools/import_characters_final.py [path/to/characters_final]   # default: _incoming/characters_final

* file names -> game ids/expressions: <name>_normal = neutral, _mad = angry, _crying = sad, _nervous = nervous
  ("cheche" is a typo of "chechu").
* every character is put at the same scale and height: the eyes of the neutral pose land on the same line and
  characters drawn noticeably smaller (eye spacing) are enlarged; one transform per character, so all four
  expressions still line up when the UI swaps them. The waist-up cut stays at the bottom edge.
* output: 900x1200 RGBA -> unity/Assets/Resources/Characters/<id>_<expression>.png, then tools/fix_sprites.py
  (Pablo rebuilt with his arms, transparent margins against edge streaks).
  Marco's big starfish is then shrunk with an image edit (flux-2-klein) and composited back over the head only.
Needs Pillow and numpy.
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SRC = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "_incoming" / "characters_final"
DST = ROOT / "unity" / "Assets" / "Resources" / "Characters"
EXPR = {"normal": "neutral", "mad": "angry", "crying": "sad", "nervous": "nervous"}
ALIAS = {"cheche": "chechu"}
OUT_W, OUT_H = 900, 1200

# Neutral pose, measured on the source art (1760x2357): eye line y and distance between the eye highlights.
EYES = {
    "alba": (583, 202), "andrea": (573, 213), "angela": (582, 193), "borja": (568, 195), "chechu": (574, 196),
    "doruk": (582, 195), "jesus": (579, 199), "marco": (596, 204), "mario": (532, 206), "pablo": (449, 176),
}
TARGET_EYE_Y = 585     # in source pixels
TARGET_EYES = 203      # typical eye spacing


def transform(cid: str) -> tuple[float, float]:
    eye_y, dist = EYES[cid]
    s = TARGET_EYES / dist
    s = 1.0 if s < 1.06 else min(s, 1.2)  # only enlarge the clearly smaller ones (never leave a gap at the bottom)
    return s, eye_y


def place(im: Image.Image, cid: str) -> Image.Image:
    s, eye_y = transform(cid)
    w, h = im.size
    cw = round(h * OUT_W / OUT_H)                      # 3:4 canvas in source pixels
    canvas = Image.new("RGBA", (cw, h), (0, 0, 0, 0))
    big = im.resize((round(w * s), round(h * s)), Image.LANCZOS) if s != 1.0 else im
    x = (cw - big.width) // 2
    y = round(TARGET_EYE_Y - eye_y * s)
    y = max(y, h - big.height)                         # the cut at the waist always reaches the bottom edge
    canvas.paste(big, (x, y), big)
    out = canvas.resize((OUT_W, OUT_H), Image.LANCZOS)
    a = np.asarray(out).copy()
    a[a[..., 3] < 4] = 0                               # no near-invisible dust
    # Fade the side edges and clear the top rows: art cropped at the canvas edge (Pablo's arm and book) would
    # otherwise be smeared by edge sampling in the UI.
    ramp = np.clip(np.arange(OUT_W) / 6.0, 0, 1) * np.clip((OUT_W - 1 - np.arange(OUT_W)) / 6.0, 0, 1)
    a[..., 3] = (a[..., 3] * ramp[None, :]).astype(np.uint8)
    a[:2, :, 3] = 0
    return Image.fromarray(a, "RGBA")


def main() -> None:
    n = 0
    for f in sorted(SRC.glob("*/*.png")):
        name, expr = f.stem.rsplit("_", 1)
        cid = ALIAS.get(name, name)
        if cid not in EYES or expr not in EXPR:
            print("skip", f.name)
            continue
        out = DST / f"{cid}_{EXPR[expr]}.png"
        place(Image.open(f).convert("RGBA"), cid).save(out, optimize=True)
        n += 1
        print(f"{f.parent.name}/{f.name} -> {out.name}  scale={transform(cid)[0]:.2f}")
    print(n, "sprites")
    # Pablo's arms are cut in this set: rebuild him from the full drawings, then give every sprite a
    # transparent margin (the 6-pixel fade above was not enough once Unity's mipmaps blur the edge).
    import fix_sprites
    fix_sprites.main()


if __name__ == "__main__":
    main()
