"""Generate the crime-scene stills of the intro trailer with Cloudflare Workers AI (FLUX.2 klein 4B).

    python tools/make_intro_crime_shots.py [--only NAME] [--seed N]   # -> data/visuals/intro/crime_<name>.png

The wide shot edits the game's own library background (image-to-image) so it keeps the game's look; the
close-ups are text-to-image in the same style. Blood is always "dark red liquid" (never pink) and there is
exactly one body, as in the game's own crime-scene prompts. Needs CLOUDFLARE_ACCOUNT_ID / CLOUDFLARE_API_TOKEN.
"""
from __future__ import annotations

import argparse
import base64
import io
import json
import os
import urllib.request
import uuid
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "data" / "visuals" / "intro"
BG = ROOT / "unity" / "Assets" / "Resources" / "Backgrounds"
MODEL = "@cf/black-forest-labs/flux-2-klein-4b"
STYLE = ("anime comic illustration, bold black ink outlines, cel shading, halftone texture, dramatic cinematic lighting, "
         "dark night palette with neon pink and cyan accents, high detail")

# Any person in a shot: one complete, anatomically correct body (asked for in the game's image prompts too).
ANATOMY = ("Correct human anatomy: one complete body with exactly two arms, two hands and two legs, no extra or missing "
           "limbs, no fused, merged or tangled limbs.")

SHOTS = {
    "wide": dict(
        base="library.jpg",
        prompt="Edit this image: turn this school library into a murder crime scene at night. The lamps are off; the room is "
               "dark, lit only by cold moonlight from the windows and one harsh flashlight beam. In the middle of the floor lies "
               "exactly one motionless student completely covered by a white sheet, only one limp hand visible, a pool of dark "
               "red liquid spreading on the floor, a white chalk outline, scattered books and a knocked-over chair. "
               "Keep the same room and the same anime comic art style. Exactly one body, nobody else in the room. " + ANATOMY +
               " No tape, no signs, no text anywhere (the trailer adds its own police tape)."),
    "note": dict(
        prompt="Extreme close-up of a torn crumpled paper note lying on a dark wooden floor beside splashes of dark red liquid, "
               "lit by a single flashlight beam. The only writing visible is one large handwritten question mark. "
               "Ominous mystery mood. " + STYLE),
    "watch": dict(
        prompt="Extreme close-up of a cracked student wristwatch lying on a dark tiled school floor, both hands pointing "
               "straight up at 12 (frozen at midnight), small splashes of dark red liquid, shards of glass, lit by a flashlight beam in the dark. "
               "No numbers or text other than the watch face. " + STYLE),
    "killer": dict(
        prompt="A dark hooded silhouette standing at the far end of a long empty school corridor at night, face hidden in "
               "shadow, only two faint glowing pink eyes, flickering ceiling lights, lockers on both sides, long shadow "
               "stretching toward the viewer, menacing horror mood. " + ANATOMY + " " + STYLE),
}


def creds() -> tuple[str, str]:
    acct, tok = os.environ.get("CLOUDFLARE_ACCOUNT_ID"), os.environ.get("CLOUDFLARE_API_TOKEN")
    if (not acct or not tok) and os.name == "nt":   # set as Windows user variables but not in this shell
        import winreg
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, "Environment") as k:
            acct = acct or winreg.QueryValueEx(k, "CLOUDFLARE_ACCOUNT_ID")[0]
            tok = tok or winreg.QueryValueEx(k, "CLOUDFLARE_API_TOKEN")[0]
    return acct, tok


def generate(prompt: str, seed: int, base: Path | None) -> Image.Image:
    acct, tok = creds()
    fields = {"prompt": prompt, "width": "1280", "height": "720", "seed": str(seed)}
    b = uuid.uuid4().hex
    parts = [f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode() for k, v in fields.items()]
    if base is not None:
        im = Image.open(base).convert("RGB").resize((1280, 720), Image.LANCZOS)
        buf = io.BytesIO()
        im.save(buf, "PNG")
        parts.append(f'--{b}\r\nContent-Disposition: form-data; name="input_image_0"; filename="in.png"\r\n'
                     f'Content-Type: image/png\r\n\r\n'.encode() + buf.getvalue() + b"\r\n")
    parts.append(f"--{b}--\r\n".encode())
    req = urllib.request.Request(f"https://api.cloudflare.com/client/v4/accounts/{acct}/ai/run/{MODEL}", b"".join(parts),
                                 {"Authorization": "Bearer " + tok, "Content-Type": "multipart/form-data; boundary=" + b})
    res = json.load(urllib.request.urlopen(req, timeout=120))
    if not res.get("success"):
        raise RuntimeError(res.get("errors"))
    return Image.open(io.BytesIO(base64.b64decode(res["result"]["image"]))).convert("RGB")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--only")
    ap.add_argument("--seed", type=int, default=11)
    a = ap.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    for name, shot in SHOTS.items():
        if a.only and name != a.only:
            continue
        base = BG / shot["base"] if "base" in shot else None
        img = generate(shot["prompt"], a.seed, base)
        if img.size != (1280, 720):
            img = img.resize((1280, 720), Image.LANCZOS)
        path = OUT / f"crime_{name}.png"
        img.save(path)
        print("saved", path)


if __name__ == "__main__":
    main()
