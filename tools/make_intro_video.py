"""Build the intro video, narrated by the Director (the Host), from the game's own art and audio.

    python tools/make_intro_video.py          # -> unity/Assets/StreamingAssets/intro.mp4

The Director narrates every scene in Animalese, the same synthesised voice he has in the game (tools/animalese.py),
with a subtitle box with his portrait, and he appears on stage. Each scene lasts as long as its narration. 1280x720, 24 fps, H.264 Baseline + AAC, BT.709 tagged: the
format Windows Media Foundation decodes without warnings. It lives in StreamingAssets and is played by URL (no import,
no transcoding), preloaded on the title screen and started the moment the player presses "New Game".
Generic on purpose: the story of each playthrough is generated live by the plot agent.
Needs Pillow, numpy and imageio-ffmpeg (bundled ffmpeg binary).
"""
from __future__ import annotations

import argparse
import json
import math
import subprocess
import tempfile
import wave
from pathlib import Path

import imageio_ffmpeg
from animalese import synthesize, write_wav
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parent.parent
RES = ROOT / "unity" / "Assets" / "Resources"
VOICE = ROOT / "data" / "dynamic audio" / "Voice" / "director"
W, H, FPS = 1280, 720, 24
PINK, CYAN, WHITE, RED = (255, 46, 136), (46, 230, 255), (240, 240, 245), (220, 25, 45)
F_TITLE = "C:/Windows/Fonts/impact.ttf"
F_TEXT = "C:/Windows/Fonts/arialbd.ttf"
FF = imageio_ffmpeg.get_ffmpeg_exe()
# Deep, slightly echoing "gargoyle" voice from any TTS voice: lower the pitch, keep the pace.
# The Director speaks Animalese, exactly like in the game (tools/animalese.py = Animalese.cs, speaker "host"),
# with a light hall echo for the announcement feel.
VOICE_FX = "aecho=0.8:0.5:60:0.22,loudnorm=I=-15:TP=-1.5"

# scene -> narration lines (file stem, subtitle). The text must match tools/make_director_voice.ps1.
SCENES = [
    ("cover", [("01_cover", "Good evening, students of Magerit Highschool.")]),
    ("map", [("02_map", "Ten students. One school. And every single door... locked.")]),
    ("host", [("03_host", "I am your Director. From tonight, your only teacher."),
              ("04_rule", "Nobody leaves this school... until the truth comes out!")]),
    ("cast", [("05_cast", "Find the killer. Survive the class trial.")]),
    ("alarm", [("06_alarm", "Ding-dong! A body has been discovered!")]),
    ("end", [("07_end", "Let the game... begin.")]),
]
LEAD, GAP, TAIL = 0.4, 0.3, 0.9   # silence before the first line, between lines, after the last one


def font(path: str, size: int):
    try:
        return ImageFont.truetype(path, size)
    except OSError:
        return ImageFont.load_default(size)


def cover(img: Image.Image, w: int, h: int) -> Image.Image:
    s = max(w / img.width, h / img.height)
    img = img.resize((math.ceil(img.width * s), math.ceil(img.height * s)), Image.LANCZOS)
    x, y = (img.width - w) // 2, (img.height - h) // 2
    return img.crop((x, y, x + w, y + h))


def premul(img: Image.Image) -> np.ndarray:
    a = np.asarray(img.convert("RGBA"), dtype=np.float32)
    k = a[..., 3:4] / 255.0
    return np.concatenate([a[..., :3] * k, k], axis=2)


def text_layer(lines, glow=PINK, y_center=None, gap=14) -> np.ndarray:
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    fonts = [font(f, s) for _, f, s, _ in lines]
    hs = [d.textbbox((0, 0), t, font=fn)[3] for (t, _, _, _), fn in zip(lines, fonts)]
    y = (y_center if y_center is not None else H // 2) - (sum(hs) + gap * (len(lines) - 1)) // 2
    for (t, _, _, col), fn, h in zip(lines, fonts, hs):
        w = d.textbbox((0, 0), t, font=fn)[2]
        d.text(((W - w) // 2, y), t, font=fn, fill=col + (255,), stroke_width=2, stroke_fill=(0, 0, 0, 255))
        y += h + gap
    if glow:
        g = Image.new("RGBA", (W, H), glow + (0,))
        g.putalpha(layer.getchannel("A").filter(ImageFilter.GaussianBlur(10)))
        layer = Image.alpha_composite(g, layer)
    return premul(layer)


def subtitle(text: str, portrait: Image.Image | None, top: bool) -> np.ndarray:
    """The Director's subtitle box: his small portrait, 'DIRECTOR' in pink, the line in white."""
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    y0 = 24 if top else H - 150
    x0 = 150 if portrait else 60
    d.rounded_rectangle([40, y0, W - 40, y0 + 120], 18, fill=(8, 10, 20, 215), outline=PINK + (255,), width=3)
    d.text((x0, y0 + 14), "DIRECTOR", font=font(F_TEXT, 22), fill=PINK + (255,))
    fn = font(F_TEXT, 30)
    words, lines, cur = text.split(), [], ""
    for wd in words:
        nxt = (cur + " " + wd).strip()
        if d.textbbox((0, 0), nxt, font=fn)[2] > W - x0 - 70:
            lines.append(cur)
            cur = wd
        else:
            cur = nxt
    lines.append(cur)
    for i, ln in enumerate(lines[:2]):
        d.text((x0, y0 + 44 + 34 * i), ln, font=fn, fill=WHITE + (255,))
    if portrait:
        p = portrait.copy()
        p.thumbnail((110, 140))
        layer.alpha_composite(p, (40 + (110 - p.width) // 2, y0 + 120 - p.height))
    return premul(layer)


def over(base: np.ndarray, layer: np.ndarray, alpha: float) -> np.ndarray:
    if alpha <= 0.001:
        return base
    return base * (1 - layer[..., 3:4] * alpha) + layer[..., :3] * alpha


def paste(base: np.ndarray, sp: np.ndarray, cx: float, bottom: float, alpha: float = 1.0) -> np.ndarray:
    sh, sw = sp.shape[:2]
    x0, y0 = int(cx - sw / 2), int(bottom - sh)
    cx0, cy0, cx1, cy1 = max(0, x0), max(0, y0), min(W, x0 + sw), min(H, y0 + sh)
    if alpha <= 0.001 or cx0 >= cx1 or cy0 >= cy1:
        return base
    s = sp[cy0 - y0:cy1 - y0, cx0 - x0:cx1 - x0]
    base[cy0:cy1, cx0:cx1] = base[cy0:cy1, cx0:cx1] * (1 - s[..., 3:4] * alpha) + s[..., :3] * alpha
    return base


def sprite(img: Image.Image, height: int) -> np.ndarray:
    return premul(img.resize((max(1, round(img.width * height / img.height)), height), Image.LANCZOS))


def fade(t, a, b, i=0.4, o=0.4):
    if t < a or t > b:
        return 0.0
    return max(0.0, min(1.0, (t - a) / i if i else 1.0, (b - t) / o if o else 1.0))


def ease(x):
    x = min(1.0, max(0.0, x))
    return 1 - (1 - x) ** 3


def vignette() -> np.ndarray:
    yy, xx = np.mgrid[0:H, 0:W]
    r = np.sqrt(((xx - W / 2) / (W / 2)) ** 2 + ((yy - H / 2) / (H / 2)) ** 2)
    return np.clip(1.15 - 0.55 * r, 0.25, 1.0)[..., None].astype(np.float32)


# ------------------------------------------------------------------ narration

def wav_seconds(p: Path) -> float:
    with wave.open(str(p)) as w:
        return w.getnframes() / w.getframerate()


def build_voice(tmp: Path) -> tuple[dict, dict, float]:
    """Processes every line; returns scene -> (start, end), line -> (start, end, text, wav) and the total length."""
    scenes, lines, t = {}, {}, 0.0
    for name, items in SCENES:
        start = t
        t += LEAD
        for stem, text in items:
            src = tmp / f"{stem}_raw.wav"
            write_wav(str(src), synthesize(text, "host", seed=len(text)))
            out = tmp / f"{stem}.wav"
            subprocess.run([FF, "-loglevel", "error", "-y", "-i", str(src), "-af", VOICE_FX, "-ac", "2", str(out)], check=True)
            d = wav_seconds(out)
            lines[stem] = (t, t + d, text, out)
            t += d + GAP
        t += TAIL - GAP
        scenes[name] = (start, max(t, start + 3.0))
        t = scenes[name][1]
    return scenes, lines, t


# ------------------------------------------------------------------ frames

class Intro:
    def __init__(self, scenes: dict, lines: dict):
        self.S, self.L = scenes, lines
        ctx = json.loads((RES / "Data" / "game_context.json").read_text(encoding="utf-8"))
        self.school = ctx["school_name"].upper()
        self.vig = vignette()
        self.title_img = cover(Image.open(RES / "UI" / "title.jpg").convert("RGB"), int(W * 1.15), int(H * 1.15))
        self.map_img = cover(Image.open(RES / "UI" / "map.jpg").convert("RGB"), int(W * 1.25), int(H * 1.25))
        host_img = {e: Image.open(RES / "Host" / f"host_{e}.png").convert("RGBA") for e in ("neutral", "laugh", "angry")}
        self.host = {e: sprite(im, 470) for e, im in host_img.items()}
        ids = [c["id"] for c in ctx["characters"]]
        self.cast = [sprite(Image.open(RES / "Characters" / f"{i}_neutral.png").convert("RGBA"), 400) for i in ids]
        self.cast_nervous = [sprite(Image.open(RES / "Characters" / f"{i}_nervous.png").convert("RGBA"), 400) for i in ids]
        dark = cover(Image.open(RES / "Backgrounds" / "chapel.jpg").convert("RGB"), W, H).filter(ImageFilter.GaussianBlur(6))
        self.stage = np.asarray(dark, dtype=np.float32) * 0.35 * self.vig
        yy, xx = np.ogrid[0:H, 0:W]
        self.spot = np.clip(1.4 - np.sqrt(((xx - 380) / 360.0) ** 2 + ((yy - 430) / 420.0) ** 2), 0, 1)[..., None].astype(np.float32)

        # Subtitles: with his portrait when he is not on stage; at the top while the students fill the bottom.
        on_stage = {"03_host", "04_rule", "06_alarm"}
        top = {"05_cast", "06_alarm"}
        face = {"04_rule": "laugh", "06_alarm": "angry"}
        self.subs = {stem: subtitle(text, None if stem in on_stage else host_img[face.get(stem, "neutral")], stem in top)
                     for stem, (_, _, text, _) in lines.items()}
        self.t_title = text_layer([(self.school, F_TITLE, 104, WHITE)], y_center=H // 2 - 60)
        self.t_map = text_layer([("10 STUDENTS  -  1 LOCKED SCHOOL", F_TITLE, 54, WHITE)], y_center=90)
        self.t_alarm = text_layer([("DING-DONG...", F_TITLE, 110, WHITE)], glow=RED, y_center=H // 2 - 40)
        self.t_end = text_layer([("A MAGERIT MYSTERY", F_TITLE, 100, WHITE), ("Every playthrough is written live by AI.", F_TEXT, 30, CYAN)])

    def pan(self, img: Image.Image, u: float, zoom: float) -> np.ndarray:
        z = 1 + zoom * u
        cw, ch = int(img.width / z), int(img.height / z)
        px, py = (img.width - cw) * (0.2 + 0.6 * u), (img.height - ch) * 0.5
        crop = img.crop((int(px), int(py), int(px) + cw, int(py) + ch)).resize((W, H), Image.BILINEAR)
        return np.asarray(crop, dtype=np.float32)

    def scene(self, t: float) -> np.ndarray:
        for name, (a, b) in self.S.items():
            if t < b:
                u = (t - a) / (b - a)
                return getattr(self, "s_" + name)(t, a, b, u)
        a, b = self.S["end"]
        return self.s_end(t, a, b, 1.0)

    def frame(self, t: float) -> np.ndarray:
        f = self.scene(t)
        for stem, (a, b, _, _) in self.L.items():
            f = over(f, self.subs[stem], fade(t, a - 0.15, b + 0.25, 0.15, 0.2))
        return f

    def s_cover(self, t, a, b, u):
        f = self.pan(self.title_img, u, 0.10) * 0.7 * self.vig
        f *= min(1.0, t / 0.8, (b - t) / 0.4)
        return over(f, self.t_title, fade(t, 0.6, b, 0.7, 0.4))

    def s_map(self, t, a, b, u):
        f = self.pan(self.map_img, u, 0.18) * 0.75 * self.vig
        f *= min(1.0, (t - a) / 0.4, (b - t) / 0.4)
        return over(f, self.t_map, fade(t, a + 0.3, b, 0.4, 0.3))

    def s_host(self, t, a, b, u):
        f = self.stage + self.spot * 70 * min(1.0, (t - a) / 0.8)
        rise = ease((t - a) / 1.2)
        laugh = t >= self.L["04_rule"][0] - 0.1
        wobble = math.sin(t * 9) * 4 if laugh else 0
        f = paste(f, self.host["laugh" if laugh else "neutral"], 640 + wobble, H - 150 + (1 - rise) * 500, rise)
        return f * min(1.0, (b - t) / 0.3)

    def s_cast(self, t, a, b, u):
        f = self.stage.copy()
        step = (W - 140) / (len(self.cast) - 1)
        for k, sp in enumerate(self.cast):
            v = ease((t - a - k * 0.12) / 0.5)
            f = paste(f, sp, 70 + k * step + (1 - v) * 300, H + 30 + 14 * (k % 2), v)
        return f * min(1.0, (t - a) / 0.3)

    def s_alarm(self, t, a, b, u):
        f = self.stage.copy()
        step = (W - 140) / (len(self.cast_nervous) - 1)
        for k, sp in enumerate(self.cast_nervous):
            f = paste(f, sp, 70 + k * step + math.sin(t * 50 + k) * 4, H + 30 + 14 * (k % 2))
        f = paste(f, self.host["angry"], W / 2, 560)
        f *= 0.55
        pulse = 0.5 + 0.5 * math.sin((t - a) * math.pi * 2 * 1.2)
        f = f * (1 - 0.45 * pulse) + np.array(RED, np.float32) * 0.45 * pulse
        if t - a < 0.12:
            f = f * 0.3 + 255 * 0.7
        return over(f, self.t_alarm, fade(t, a + 0.2, b, 0.2, 0.3))

    def s_end(self, t, a, b, u):
        f = self.stage * 0.5 + self.spot * 40
        f = paste(f, self.host["laugh"], W / 2, H - 60, 0.35 * min(1.0, (t - a) / 0.6))
        f = over(f, self.t_end, fade(t, a + 0.2, b, 0.5, 0.8))
        return f * min(1.0, (b - t) / 0.6)


# ------------------------------------------------------------------ audio + encode

def audio_args(scenes: dict, lines: dict, total: float) -> tuple[list[str], str]:
    music, sfx = RES / "Audio" / "Music", RES / "Audio" / "Sfx"
    ins = [str(music / "exploration.wav"), str(sfx / "door_open.wav"), str(sfx / "body_alarm.wav"), str(music / "crime_discovery.wav")]
    ins += [str(v[3]) for v in lines.values()]
    a0 = scenes["alarm"][0]
    door = int((scenes["map"][1] - 0.6) * 1000)
    ms = lambda s: int(s * 1000)
    parts = [
        f"[1:a]atrim=0:{a0},afade=t=in:d=1.5,afade=t=out:st={a0 - 1.2}:d=1.2,volume=0.35[m1]",       # music under the voice
        f"[2:a]adelay={door}|{door},volume=0.6[door]",
        f"[3:a]adelay={ms(a0)}|{ms(a0)},volume=0.8[alarm]",
        f"[4:a]atrim=0:{total - a0},afade=t=in:d=0.4,afade=t=out:st={total - a0 - 1.5}:d=1.5,"
        f"adelay={ms(a0 + 0.2)}|{ms(a0 + 0.2)},volume=0.4[m2]",
    ]
    voices = []
    for i, (stem, (start, _, _, _)) in enumerate(lines.items()):
        parts.append(f"[{5 + i}:a]adelay={ms(start)}|{ms(start)},volume=1.0[v{i}]")
        voices.append(f"[v{i}]")
    parts.append(f"[m1][door][alarm][m2]{''.join(voices)}amix=inputs={4 + len(voices)}:normalize=0,"
                 f"atrim=0:{total},alimiter=limit=0.95,aresample=44100[aout]")
    args = []
    for p in ins:
        args += ["-i", p]
    return args, ";".join(parts)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(ROOT / "unity" / "Assets" / "StreamingAssets" / "intro.mp4"))
    a = ap.parse_args()
    out = Path(a.out)
    out.parent.mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory() as tmpdir:
        scenes, lines, total = build_voice(Path(tmpdir))
        print("scenes: " + ", ".join(f"{k} {v[0]:.1f}-{v[1]:.1f}s" for k, v in scenes.items()), flush=True)
        intro = Intro(scenes, lines)
        ains, afx = audio_args(scenes, lines, total)
        cmd = [FF, "-y", "-loglevel", "error",
               "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-", *ains,
               "-filter_complex", afx, "-map", "0:v", "-map", "[aout]",
               # Baseline (no B-frames) + BT.709 tags: Windows Media Foundation plays it without timestamp/colour warnings.
               "-c:v", "libx264", "-preset", "medium", "-crf", "24", "-profile:v", "baseline", "-level", "3.1",
               "-pix_fmt", "yuv420p", "-g", str(FPS * 2), "-bf", "0",
               "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
               "-x264-params", "colorprim=bt709:transfer=bt709:colormatrix=bt709",
               "-c:a", "aac", "-b:a", "128k", "-ac", "2", "-ar", "44100", "-movflags", "+faststart",
               "-t", f"{total:.2f}", str(out)]
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE)
        for n in range(int(total * FPS)):
            proc.stdin.write(np.clip(intro.frame(n / FPS), 0, 255).astype(np.uint8).tobytes())
            if n % (FPS * 8) == 0:
                print(f"  {n / FPS:4.1f}s / {total:.0f}s", flush=True)
        proc.stdin.close()
        if proc.wait() != 0:
            print("ffmpeg failed")
            return 1
    print(f"saved -> {out} ({out.stat().st_size / 1e6:.1f} MB, {total:.1f} s)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
