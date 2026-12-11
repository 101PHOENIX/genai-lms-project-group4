"""Build the EPIC intro trailer (about 31 s) for the title screen.

    python tools/make_epic_intro.py            # -> unity/Assets/StreamingAssets/intro.mp4

Shots
  0.0  cold open: black, heartbeat, "MIDNIGHT."
  2.0  the school in a storm, the lights blow out            (AI video, data/visuals/intro/school_storm.mp4)
       "EVERY DOOR." / "LOCKED."
  6.0  the Director awakens on his pedestal                   (AI video, data/visuals/intro/director_awakens.mp4)
 12.0  the ten students slam in, one per beat, name + skill   (the game's own sprites)
 19.5  the crime scene: library wide shot, torn note, stopped watch, the hooded killer  (generated stills,
       data/visuals/intro/crime_*.png):  "ONE OF YOU..." / "IS A KILLER."
 24.0  glitch montage of suspicious faces: "WHO DID IT?"
 25.6  title slam MAGERIT MYSTERY on the climax of the score, tagline, the Director laughs
The two AI clips were made with Veo 3.1 (image-to-video, from the game's art); the score with MiniMax Music v2
(data/visuals/intro/music_epic.mp3). Hits, booms, heartbeat and whooshes are synthesised here.
1280x720, 24 fps, H.264 Baseline + AAC, BT.709 tagged (what Windows Media Foundation plays cleanly).
Needs Pillow, numpy, scipy and imageio-ffmpeg.
"""
from __future__ import annotations

import argparse
import json
import math
import random
import subprocess
import tempfile
import wave
from pathlib import Path

import imageio_ffmpeg
import numpy as np
from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont
from scipy import signal

ROOT = Path(__file__).resolve().parent.parent
RES = ROOT / "unity" / "Assets" / "Resources"
SRC = ROOT / "data" / "visuals" / "intro"
W, H, FPS, SR = 1280, 720, 24, 48000
FF = imageio_ffmpeg.get_ffmpeg_exe()
# the game's own fonts (OFL, unity/Assets/Resources/Fonts): Bebas Neue for titles, Chakra Petch for text
F_TITLE = str(RES / "Fonts" / "BebasNeue-Regular.ttf")
F_TEXT = str(RES / "Fonts" / "ChakraPetch-Bold.ttf")
PINK, CYAN, RED, WHITE = (255, 46, 136), (46, 230, 255), (225, 20, 40), (245, 245, 250)

T_SCHOOL, T_DIRECTOR, T_ROSTER, BEAT = 2.0, 6.0, 12.0, 0.75
T_CRIME, T_MONTAGE, T_TITLE, TOTAL = 19.5, 24.0, 25.6, 31.5
CRIME_CUTS = (2.0, 2.6, 3.2)      # inside the crime section: wide shot -> note -> watch -> the killer
MUSIC_AT = T_TITLE - 10.5
TITLE_DX = -150                    # the logo block sits left of centre, the Director on the right          # the score's climax (10.5 s into it) lands on the title slam

TINTS = [PINK, CYAN, (255, 170, 40), (150, 90, 255), RED]


# ----------------------------------------------------------------------------------------------- helpers
def font(path: str, size: int):
    try:
        return ImageFont.truetype(path, size)
    except OSError:
        return ImageFont.load_default(size)


def cover(img: Image.Image, w: int = W, h: int = H) -> Image.Image:
    s = max(w / img.width, h / img.height)
    img = img.resize((math.ceil(img.width * s), math.ceil(img.height * s)), Image.LANCZOS)
    x, y = (img.width - w) // 2, (img.height - h) // 2
    return img.crop((x, y, x + w, y + h))


def arr(img: Image.Image) -> np.ndarray:
    return np.asarray(img.convert("RGB"), dtype=np.float32)


def rgba(img: Image.Image) -> np.ndarray:
    a = np.asarray(img.convert("RGBA"), dtype=np.float32)
    return np.concatenate([a[..., :3], a[..., 3:4] / 255.0], axis=2)


def over(base: np.ndarray, layer: np.ndarray, x: int = 0, y: int = 0, alpha: float = 1.0) -> np.ndarray:
    """Composite an RGBA float layer (straight alpha 0..1) onto base at (x, y), clipped to the frame."""
    if alpha <= 0.002:
        return base
    h, w = layer.shape[:2]
    x0, y0, x1, y1 = max(x, 0), max(y, 0), min(x + w, W), min(y + h, H)
    if x0 >= x1 or y0 >= y1:
        return base
    l = layer[y0 - y:y1 - y, x0 - x:x1 - x]
    a = l[..., 3:4] * alpha
    base[y0:y1, x0:x1] = base[y0:y1, x0:x1] * (1 - a) + l[..., :3] * a
    return base


def ease_out(t: float) -> float:
    t = min(max(t, 0.0), 1.0)
    return 1 - (1 - t) ** 3


def text_img(lines, glow=None, glow_r=14, stroke=3) -> np.ndarray:
    """lines: [(text, font_path, size, colour)] stacked and centred -> RGBA float layer cropped to its content."""
    pad = 40
    fonts = [font(f, s) for _, f, s, _ in lines]
    tmp = ImageDraw.Draw(Image.new("RGBA", (10, 10)))
    boxes = [tmp.textbbox((0, 0), t, font=fn, stroke_width=stroke) for (t, *_), fn in zip(lines, fonts)]
    w = max(b[2] - b[0] for b in boxes) + 2 * pad
    h = sum(b[3] - b[1] for b in boxes) + 14 * (len(lines) - 1) + 2 * pad
    im = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    y = pad
    for (t, _, _, col), fn, b in zip(lines, fonts, boxes):
        d.text(((w - (b[2] - b[0])) // 2 - b[0], y - b[1]), t, font=fn, fill=col + (255,),
               stroke_width=stroke, stroke_fill=(0, 0, 0, 255))
        y += b[3] - b[1] + 14
    if glow:
        g = Image.new("RGBA", (w, h), glow + (0,))
        g.putalpha(im.getchannel("A").filter(ImageFilter.GaussianBlur(glow_r)).point(lambda v: min(255, v * 2)))
        im = Image.alpha_composite(g, im)
    return rgba(im)


def center(base, layer, cy=H // 2, alpha=1.0, scale=1.0, dx=0):
    if scale != 1.0:
        h, w = layer.shape[:2]
        img = Image.fromarray(np.concatenate([layer[..., :3], layer[..., 3:4] * 255], 2).astype(np.uint8), "RGBA")
        layer = rgba(img.resize((max(1, int(w * scale)), max(1, int(h * scale))), Image.BILINEAR))
    h, w = layer.shape[:2]
    return over(base, layer, (W - w) // 2 + dx, cy - h // 2, alpha)


def shake(frame: np.ndarray, amount: float, seed: int) -> np.ndarray:
    if amount < 0.5:
        return frame
    r = random.Random(seed)
    return np.roll(frame, (int(r.uniform(-amount, amount)), int(r.uniform(-amount, amount))), axis=(0, 1))


def flash(frame: np.ndarray, k: float, col=(255, 255, 255)) -> np.ndarray:
    if k <= 0.002:
        return frame
    return frame * (1 - k) + np.array(col, np.float32) * k


def glitch(frame: np.ndarray, k: float, seed: int) -> np.ndarray:
    """RGB split + a few displaced horizontal slices."""
    if k <= 0.01:
        return frame
    r = random.Random(seed)
    out = frame.copy()
    s = int(6 + 18 * k)
    out[..., 0] = np.roll(frame[..., 0], s, axis=1)
    out[..., 2] = np.roll(frame[..., 2], -s, axis=1)
    for _ in range(int(3 + 6 * k)):
        y = r.randrange(0, H - 40)
        hh = r.randrange(6, 40)
        out[y:y + hh] = np.roll(out[y:y + hh], r.randrange(-80, 80), axis=1)
    return out


def read_clip(path: Path) -> list[np.ndarray]:
    raw = subprocess.run([FF, "-loglevel", "error", "-i", str(path), "-vf", f"scale={W}:{H},fps={FPS}",
                          "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], capture_output=True, check=True).stdout
    n = len(raw) // (W * H * 3)
    return [np.frombuffer(raw, np.uint8, W * H * 3, i * W * H * 3).reshape(H, W, 3).astype(np.float32) for i in range(n)]


def read_audio(path: Path) -> np.ndarray:
    raw = subprocess.run([FF, "-loglevel", "error", "-i", str(path), "-vn", "-ac", "2", "-ar", str(SR),
                          "-f", "f32le", "-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, np.float32).reshape(-1, 2).copy()


# ----------------------------------------------------------------------------------------------- the picture
class Trailer:
    def __init__(self) -> None:
        ctx = json.loads((RES / "Data" / "game_context.json").read_text(encoding="utf-8"))
        self.cast = [(c["id"], c["name"].upper(), "THE " + c["skill"].upper()) for c in ctx["characters"]]
        self.school = read_clip(SRC / "school_storm.mp4")
        self.director = read_clip(SRC / "director_awakens.mp4")
        rng = np.random.default_rng(3)
        self.grain = [rng.normal(0, 3, (H, W, 1)).astype(np.float32) for _ in range(6)]
        yy, xx = np.mgrid[0:H, 0:W]
        d = np.sqrt(((xx - W / 2) / (W / 2)) ** 2 + ((yy - H / 2) / (H / 2)) ** 2)
        self.vignette = np.clip(1.15 - 0.45 * d ** 1.6, 0.25, 1)[..., None].astype(np.float32)
        self.yy, self.xx = yy, xx

        # roster sprites (neutral, tall) and texts
        self.sprites, self.names = [], []
        for i, (cid, name, skill) in enumerate(self.cast):
            im = Image.open(RES / "Characters" / f"{cid}_neutral.png").convert("RGBA")
            s = 900 / im.height
            self.sprites.append(rgba(im.resize((int(im.width * s), 900), Image.LANCZOS)))
            tint = TINTS[i % len(TINTS)]
            self.names.append(text_img([(name, F_TITLE, 150, WHITE), (skill, F_TEXT, 40, (235, 235, 240))], glow=tint, glow_r=18))
        # angry faces for the montage (head crops)
        self.faces = []
        for cid, *_ in self.cast:
            im = Image.open(RES / "Characters" / f"{cid}_angry.png").convert("RGBA").crop((180, 0, 720, 560))
            bg = Image.new("RGBA", im.size, (10, 0, 4, 255))
            bg.alpha_composite(im)
            g = np.asarray(bg.convert("L").resize((W, int(W * 560 / 540))), np.float32)[:H]
            self.faces.append(g)

        # crime scene: stills generated with FLUX.2 klein (tools/make_intro_crime_shots.py), animated here
        self.crime = {n: Image.open(SRC / f"crime_{n}.png").convert("RGB").resize((W, H), Image.LANCZOS)
                      for n in ("wide", "note", "watch", "killer")}
        self.tape = self._tape()

        title = cover(Image.open(RES / "UI" / "title.jpg").convert("RGB"), int(W * 1.12), int(H * 1.12))
        self.title_bg = arr(ImageEnhance.Brightness(title).enhance(0.55))
        host = Image.open(RES / "Host" / "host_laugh.png").convert("RGBA")
        host.thumbnail((380, 380))
        self.host = rgba(host)

        T = lambda *a, **k: text_img(*a, **k)
        self.t_midnight = T([("MIDNIGHT.", F_TITLE, 120, WHITE)], glow=RED, glow_r=20)
        self.t_place = T([("MAGERIT HIGHSCHOOL", F_TEXT, 30, (200, 200, 210))], stroke=0)
        self.t_door = T([("EVERY DOOR.", F_TITLE, 110, WHITE)], glow=CYAN)
        self.t_locked = T([("LOCKED.", F_TITLE, 170, RED)], glow=RED, glow_r=22)
        self.t_director = T([("MEET YOUR", F_TEXT, 34, (230, 230, 235)), ("DIRECTOR", F_TITLE, 110, PINK)], glow=PINK)
        self.t_ten = T([("10 STUDENTS. 1 KILLER.", F_TITLE, 64, WHITE)], glow=PINK)
        self.t_one = T([("ONE OF YOU...", F_TITLE, 110, WHITE)], glow=(120, 120, 140))
        self.t_killer = T([("IS A KILLER.", F_TITLE, 150, RED)], glow=RED, glow_r=24)
        self.t_who = T([("WHO DID IT?", F_TITLE, 150, WHITE)], glow=RED, glow_r=24)
        self.t_logo1 = T([("MAGERIT", F_TITLE, 190, PINK)], glow=PINK, glow_r=26, stroke=5)
        self.t_logo2 = T([("MYSTERY", F_TITLE, 120, WHITE)], glow=CYAN, glow_r=18, stroke=4)
        self.t_tag = T([("FIND THE KILLER.  SURVIVE THE TRIAL.", F_TEXT, 32, (235, 235, 240))], glow=(0, 0, 0), stroke=2)
        self.t_sub = T([("Every playthrough written live by AI", F_TEXT, 24, (180, 180, 195))], stroke=0)
        rain_rng = random.Random(5)
        self.rain = [(rain_rng.uniform(0, W), rain_rng.uniform(0, H), rain_rng.uniform(900, 1500)) for _ in range(160)]

    # -- shots
    def cold_open(self, t: float) -> np.ndarray:
        f = np.zeros((H, W, 3), np.float32)
        pulse = sum(math.exp(-((t - b) / 0.08) ** 2) for b in (0.25, 0.55, 1.15, 1.45))
        f[...] = np.array([40, 0, 6], np.float32) * pulse * (1 - self.vignette * 0.6)
        a = ease_out((t - 0.5) / 0.6) * (1 - ease_out((t - 1.75) / 0.25))
        center(f, self.t_midnight, H // 2 - 20, a * (0.85 + 0.15 * pulse), scale=1 + 0.04 * t)
        center(f, self.t_place, H // 2 + 70, a * 0.9)
        return f

    def school_shot(self, t: float) -> np.ndarray:
        f = self.school[min(int(t * FPS), len(self.school) - 1)].copy()
        if t > 2.5:
            k = ease_out((t - 2.5) / 0.3)
            center(f, self.t_door, H // 2 - 70, k * (1 - ease_out((t - 3.9) / 0.1)), scale=1.08 - 0.08 * k)
        if t > 3.1:
            k = ease_out((t - 3.1) / 0.12)
            center(f, self.t_locked, H // 2 + 40, k, scale=1.6 - 0.6 * k)
            f = shake(f, 18 * max(0, 1 - (t - 3.1) / 0.35), int(t * FPS))
            f = flash(f, max(0, 0.6 - (t - 3.1) * 4), (255, 40, 60))
        return f

    def director_shot(self, t: float) -> np.ndarray:
        f = self.director[min(int(t * FPS), len(self.director) - 1)].copy()
        if t < 0.15:
            f = flash(f, 1 - t / 0.15, (0, 0, 0))
        if t > 3.2:
            k = ease_out((t - 3.2) / 0.35)
            center(f, self.t_director, H - 130, k * (1 - ease_out((t - 5.6) / 0.4)), dx=int(40 * (1 - k)))
        return f

    def roster_shot(self, t: float) -> np.ndarray:
        i = min(int(t / BEAT), len(self.cast) - 1)
        lt = t - i * BEAT
        tint = np.array(TINTS[i % len(TINTS)], np.float32)
        side = 1 if i % 2 == 0 else -1           # sprite right / name left, then the other way round
        # background: dark gradient in the character's colour, diagonal speed stripes sliding
        g = (1 - self.yy / H)[..., None] * 0.35 + 0.08
        f = g * tint * 0.55 + 6
        stripes = ((self.xx + self.yy * 0.6 + side * lt * 900) % 120) < 10
        f[stripes] = f[stripes] * 0.6 + tint * 0.25
        # the sprite slides in fast, then drifts
        sp = self.sprites[i]
        k = ease_out(lt / 0.14)
        sx = W // 2 + side * 190 - sp.shape[1] // 2 + int(side * (1 - k) * 700) - int(side * lt * 30)
        sh = sp.copy()
        sh[..., :3] = 0
        over(f, sh, sx + side * 18, 60, 0.6)
        over(f, sp, sx, 40 - int(lt * 12))
        # the name slams in from the other side
        nm = self.names[i]
        kn = ease_out((lt - 0.06) / 0.14)
        nx = W // 2 - side * 300 - nm.shape[1] // 2 + int(-side * (1 - kn) * 500)
        over(f, nm, nx, H // 2 - nm.shape[0] // 2 + 40, kn)
        f = flash(f, max(0, 0.85 - lt * 9))
        f = shake(f, 14 * max(0, 1 - lt / 0.18), int(t * FPS) + 99)
        # "10 STUDENTS. 1 KILLER." banner across the first half
        if t < 2 * BEAT:
            center(f, self.t_ten, 70, ease_out(t / 0.2) * (1 - ease_out((t - 1.5) / 0.2)))
        return f

    @staticmethod
    def _tape() -> np.ndarray:
        """Our own police tape (crisp lettering, unlike the image model's): a long yellow band, tilted."""
        band = Image.new("RGBA", (3200, 64), (250, 205, 20, 255))
        d = ImageDraw.Draw(band)
        d.rectangle([0, 0, 3200, 5], fill=(20, 20, 20, 255))
        d.rectangle([0, 58, 3200, 64], fill=(20, 20, 20, 255))
        fn = font(F_TITLE, 40)
        x = 0
        while x < 3200:
            d.text((x, 9), "CRIME SCENE  -  DO NOT CROSS  -", font=fn, fill=(15, 15, 15, 255))
            x += int(d.textlength("CRIME SCENE  -  DO NOT CROSS  -  ", font=fn))
        band = band.rotate(-7, expand=True, resample=Image.BICUBIC)
        sh = Image.new("RGBA", band.size, (0, 0, 0, 0))
        sh.putalpha(band.getchannel("A").point(lambda v: v * 0.5).filter(ImageFilter.GaussianBlur(6)))
        out = Image.new("RGBA", (band.width + 12, band.height + 12), (0, 0, 0, 0))
        out.alpha_composite(sh, (12, 12))
        out.alpha_composite(band, (0, 0))
        return rgba(out)

    def kenburns(self, name: str, t: float, z0: float, z1: float, cx: float = 0.5, cy: float = 0.5, dur: float = 1.0):
        img = self.crime[name]
        z = z0 + (z1 - z0) * ease_out(t / dur) if dur > 0 else z1
        cw, ch = W / z, H / z
        x0 = min(max(cx * W - cw / 2, 0), W - cw)
        y0 = min(max(cy * H - ch / 2, 0), H - ch)
        return arr(img.resize((W, H), Image.BILINEAR, box=(x0, y0, x0 + cw, y0 + ch)))

    def crime_shot(self, t: float) -> np.ndarray:
        n = int(t * FPS)
        c1, c2, c3 = CRIME_CUTS
        if t < c1:
            # the scene: slow push-in on the body, a flashlight sweeps across, the lights flicker, police tape slides
            f = self.kenburns("wide", t, 1.0, 1.12, 0.5, 0.62, dur=c1)
            cx = W * (0.15 + 0.55 * ease_out(t / 1.6)) + 30 * math.sin(t * 6)
            cy = H * 0.66 + 20 * math.sin(t * 4)
            d = np.sqrt((self.xx - cx) ** 2 + ((self.yy - cy) * 1.4) ** 2)
            light = np.clip(1.4 - d / 330, 0.62, 1.3)[..., None]
            flick = 0.8 + 0.2 * (random.Random(n * 7).random() > 0.15)
            f = f * light * flick
            over(f, self.tape, int(-300 - 120 * t), H - 175)
            center(f, self.t_one, 110, ease_out((t - 0.5) / 0.4) * (1 - ease_out((t - c1 + 0.12) / 0.12)))
        elif t < c2:
            f = self.kenburns("note", t - c1, 1.05, 1.3, 0.5, 0.5, dur=c2 - c1)
            f = flash(f, max(0, 0.7 - (t - c1) * 6))
            f = shake(f, 10 * max(0, 1 - (t - c1) / 0.15), n + 3)
        elif t < c3:
            f = self.kenburns("watch", t - c2, 1.05, 1.3, 0.5, 0.55, dur=c3 - c2)
            f = flash(f, max(0, 0.7 - (t - c2) * 6))
            f = shake(f, 10 * max(0, 1 - (t - c2) / 0.15), n + 5)
        else:
            # the killer at the end of the corridor: push in toward him, his eyes pulse, then the line slams in
            lt = t - c3
            f = self.kenburns("killer", lt, 1.0, 1.25, 0.72, 0.5, dur=T_MONTAGE - T_CRIME - c3)
            f = f * (0.85 + 0.15 * (random.Random(n * 3).random() > 0.2))
            k = ease_out((lt - 0.1) / 0.12)
            center(f, self.t_killer, H - 150, k, scale=1.7 - 0.7 * k)
            f = shake(f, 22 * max(0, 1 - (lt - 0.1) / 0.4), n + 7)
            f = flash(f, max(0, 0.55 - (lt - 0.1) * 3), (200, 0, 20))
        return f

    def montage_shot(self, t: float) -> np.ndarray:
        i = int(t / 0.16) % len(self.faces)
        g = self.faces[(i * 3) % len(self.faces)][..., None] / 255.0
        f = g * np.array([255, 40, 60], np.float32) + (1 - g) * np.array([8, 0, 4], np.float32)
        f = glitch(f, 0.6 + 0.4 * random.Random(int(t * FPS)).random(), int(t * FPS))
        center(f, self.t_who, H // 2, 1.0, scale=1.0 + 0.05 * math.sin(t * 40))
        return f

    def title_shot(self, t: float) -> np.ndarray:
        z = 1 + 0.05 * t / 6
        bh, bw = self.title_bg.shape[:2]
        cw, ch = int(W / z * 1.0), int(H / z * 1.0)
        x0, y0 = (bw - cw) // 2, (bh - ch) // 2
        crop = Image.fromarray(self.title_bg[y0:y0 + ch, x0:x0 + cw].astype(np.uint8)).resize((W, H), Image.BILINEAR)
        f = arr(crop)
        # rain
        im = Image.new("L", (W, H), 0)
        d = ImageDraw.Draw(im)
        for x, y, v in self.rain:
            yy = (y + v * t) % (H + 60) - 30
            xx = (x - 0.25 * v * t) % W
            d.line([(xx, yy), (xx - 6, yy + 28)], fill=120, width=1)
        f = f + np.asarray(im, np.float32)[..., None] * 0.55
        # the Director looms behind the logo
        if t > 1.6:
            ka = ease_out((t - 1.6) / 0.8)
            # smaller and on the right, standing on his pedestal at the bottom edge: never behind the logo or the text
            over(f, self.host, W - self.host.shape[1] - 20, H - self.host.shape[0] + 10, ka * 0.95)
        k = ease_out(t / 0.14)
        center(f, self.t_logo1, H // 2 - 80, k, scale=1.8 - 0.8 * k, dx=TITLE_DX)
        k2 = ease_out((t - 0.35) / 0.14)
        center(f, self.t_logo2, H // 2 + 50, k2, scale=1.6 - 0.6 * k2, dx=TITLE_DX)
        center(f, self.t_tag, H // 2 + 150, ease_out((t - 1.3) / 0.5), dx=TITLE_DX)
        center(f, self.t_sub, H - 40, ease_out((t - 2.2) / 0.6) * 0.9, dx=TITLE_DX)
        f = shake(f, 22 * max(0, 1 - t / 0.45), int(t * FPS) + 31)
        f = flash(f, max(0, 1 - t / 0.25))
        if t > TOTAL - T_TITLE - 0.9:
            f = f * (1 - ease_out((t - (TOTAL - T_TITLE - 0.9)) / 0.9))
        return f

    def frame(self, t: float, n: int) -> np.ndarray:
        if t < T_SCHOOL:
            f = self.cold_open(t)
        elif t < T_DIRECTOR:
            f = self.school_shot(t - T_SCHOOL)
        elif t < T_ROSTER:
            f = self.director_shot(t - T_DIRECTOR)
        elif t < T_CRIME:
            f = self.roster_shot(t - T_ROSTER)
        elif t < T_MONTAGE:
            f = self.crime_shot(t - T_CRIME)
        elif t < T_TITLE:
            f = self.montage_shot(t - T_MONTAGE)
        else:
            f = self.title_shot(t - T_TITLE)
        # quick glitch on every cut
        for cut in (T_SCHOOL, T_DIRECTOR, T_ROSTER, T_CRIME, T_MONTAGE, T_CRIME + CRIME_CUTS[2]):
            if 0 <= t - cut < 0.12:
                f = glitch(f, 1 - (t - cut) / 0.12, n)
        f = f * self.vignette + self.grain[n % len(self.grain)]
        return f


# ----------------------------------------------------------------------------------------------- the sound
def env(n: int, attack: float, decay: float) -> np.ndarray:
    t = np.arange(n) / SR
    return np.minimum(t / max(attack, 1e-4), 1) * np.exp(-t / decay)


def tone_sweep(dur: float, f0: float, f1: float) -> np.ndarray:
    n = int(dur * SR)
    f = np.geomspace(f0, f1, n)
    return np.sin(2 * np.pi * np.cumsum(f) / SR)


def lowpass(x: np.ndarray, hz: float) -> np.ndarray:
    b, a = signal.butter(2, hz / (SR / 2), "low")
    return signal.lfilter(b, a, x)


def boom(dur=1.6) -> np.ndarray:
    n = int(dur * SR)
    noise = lowpass(np.random.default_rng(1).normal(0, 1, n), 300)
    return (tone_sweep(dur, 90, 32) * 0.9 + noise * 0.5) * env(n, 0.005, 0.45)


def hit() -> np.ndarray:
    n = int(0.5 * SR)
    click = np.random.default_rng(2).normal(0, 1, n) * env(n, 0.001, 0.012)
    return tone_sweep(0.5, 140, 48) * env(n, 0.002, 0.16) + click * 0.35


def heartbeat() -> np.ndarray:
    n = int(0.35 * SR)
    return tone_sweep(0.35, 70, 40) * env(n, 0.004, 0.08)


def whoosh(dur=0.35) -> np.ndarray:
    n = int(dur * SR)
    t = np.arange(n) / n
    x = np.random.default_rng(4).normal(0, 1, n)
    b, a = signal.butter(2, [600 / (SR / 2), 5000 / (SR / 2)], "band")
    return signal.lfilter(b, a, x) * np.sin(np.pi * t) ** 2


def riser(dur: float) -> np.ndarray:
    n = int(dur * SR)
    t = np.arange(n) / n
    x = np.random.default_rng(6).normal(0, 1, n)
    b, a = signal.butter(2, [300 / (SR / 2), 7000 / (SR / 2)], "band")
    return signal.lfilter(b, a, x) * t ** 2.5 + tone_sweep(dur, 60, 240) * t ** 3 * 0.4


def braam(dur=4.0) -> np.ndarray:
    n = int(dur * SR)
    t = np.arange(n) / SR
    x = sum(signal.sawtooth(2 * np.pi * fr * t * (1 + 0.003 * np.sin(2 * np.pi * 0.7 * t))) for fr in (55, 82.4, 110, 164.8))
    x = np.tanh(lowpass(x, 700) * 1.6)
    return x * env(n, 0.02, 1.6) * 0.6


def build_audio(path: Path) -> None:
    n = int(TOTAL * SR)
    mix = np.zeros((n, 2), np.float32)

    def add(x, at, gain=1.0, pan=0.0):
        x = np.asarray(x, np.float32)
        if x.ndim == 1:
            x = np.stack([x * (1 - max(pan, 0)), x * (1 + min(pan, 0))], 1)
        i = int(at * SR)
        if i >= n:
            return
        x = x[: n - i]
        mix[i:i + len(x)] += x * gain

    for b in (0.25, 0.55, 1.15, 1.45):
        add(heartbeat(), b - 0.02, 0.9)
    school = read_audio(SRC / "school_storm.mp4")
    add(school * np.linspace(1, 0.7, len(school))[:, None], T_SCHOOL, 0.9)
    add(boom(), T_SCHOOL + 3.1, 0.9)
    director = read_audio(SRC / "director_awakens.mp4")
    add(director, T_DIRECTOR, 0.85)
    music = read_audio(SRC / "music_epic.mp3")
    start = max(0, int((T_ROSTER - MUSIC_AT) * SR))      # it starts inside the roster: skip what falls before
    add(music[start:], max(MUSIC_AT, T_ROSTER), 0.8)
    for i in range(10):
        at = T_ROSTER + i * BEAT
        add(hit(), at, 0.75)
        add(whoosh(), at - 0.12, 0.35, pan=0.6 if i % 2 == 0 else -0.6)
    for cut in CRIME_CUTS[:2]:
        add(hit(), T_CRIME + cut, 0.8)
        add(whoosh(0.25), T_CRIME + cut - 0.1, 0.4)
    add(boom(2.2), T_CRIME + CRIME_CUTS[2] + 0.1, 0.9)
    add(riser(T_TITLE - T_MONTAGE), T_MONTAGE, 0.45)
    add(boom(2.5), T_TITLE, 1.0)
    add(braam(4.5), T_TITLE, 0.6)
    add(hit(), T_TITLE + 0.35, 0.8)
    # master: soft clip, fade out the last second
    fade = np.ones(n, np.float32)
    k = int(1.0 * SR)
    fade[-k:] = np.linspace(1, 0, k)
    mix = np.tanh(mix * 0.9) * fade[:, None]
    pcm = (np.clip(mix, -1, 1) * 32000).astype(np.int16)
    with wave.open(str(path), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(ROOT / "unity" / "Assets" / "StreamingAssets" / "intro.mp4"))
    a = ap.parse_args()
    out = Path(a.out)
    with tempfile.TemporaryDirectory() as tmp:
        wav = Path(tmp) / "mix.wav"
        build_audio(wav)
        tr = Trailer()
        cmd = [FF, "-y", "-loglevel", "error",
               "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-", "-i", str(wav),
               "-map", "0:v", "-map", "1:a",
               "-c:v", "libx264", "-preset", "medium", "-crf", "23", "-profile:v", "baseline", "-level", "3.1",
               "-pix_fmt", "yuv420p", "-g", str(FPS * 2), "-bf", "0",
               "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
               "-x264-params", "colorprim=bt709:transfer=bt709:colormatrix=bt709",
               "-c:a", "aac", "-b:a", "160k", "-ac", "2", "-ar", "44100", "-movflags", "+faststart",
               "-t", f"{TOTAL:.2f}", str(out)]
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE)
        for n in range(int(TOTAL * FPS)):
            proc.stdin.write(np.clip(tr.frame(n / FPS, n), 0, 255).astype(np.uint8).tobytes())
            if n % (FPS * 5) == 0:
                print(f"  {n / FPS:4.1f}s / {TOTAL:.0f}s", flush=True)
        proc.stdin.close()
        if proc.wait() != 0:
            print("ffmpeg failed")
            return 1
    print(f"saved -> {out} ({out.stat().st_size / 1e6:.1f} MB, {TOTAL:.1f} s)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
