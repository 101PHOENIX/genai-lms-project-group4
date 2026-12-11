"""Animalese voice synthesis in Python: the same algorithm and voices as unity/Assets/Scripts/Game/Audio/Animalese.cs,
so pre-rendered media (the intro video) sounds exactly like the game.

    python tools/animalese.py host "Good evening, students!" out.wav

Every letter becomes a short sung syllable: a consonant noise burst + a sawtooth through two vowel formants,
with a random pitch wobble per syllable, rising on questions and falling otherwise. Needs numpy.
"""
from __future__ import annotations

import math
import random
import sys
import unicodedata
import wave

import numpy as np


def voice_for(speaker: str) -> tuple[float, float, float]:
    """(F0 Hz, seconds per letter, formant scale). Same FNV-1a hash as Animalese.Voice.For."""
    if speaker == "host":
        return 105.0, 0.068, 0.88
    h = 2166136261
    for ch in speaker:
        h ^= ord(ch)
        h = (h * 16777619) & 0xFFFFFFFF
    semis = (h % 15) - 5
    return 175.0 * 2 ** (semis / 12), 0.048 + (h >> 8) % 5 * 0.005, 0.95 + (h >> 16) % 7 * 0.035


def _formants(c: str) -> tuple[float, float]:
    if c in "ar":
        return 730, 1090
    if c in "o0":
        return 570, 840
    if c in "uqw":
        return 300, 870
    if c in "iybcdegptvz":
        return 270, 2290
    return 530, 1840


def _kind(c: str) -> str:
    if c in "bcdgkpqt":
        return "plosive"
    if c in "fhjsvxz":
        return "fricative"
    return "voiced"


class _Resonator:
    def __init__(self, freq: float, bw: float, sr: int):
        r = math.exp(-math.pi * bw / sr)
        self.a0, self.b1, self.b2 = 1 - r, 2 * r * math.cos(2 * math.pi * freq / sr), -r * r
        self.y1 = self.y2 = 0.0

    def run(self, x: np.ndarray) -> np.ndarray:
        out = np.empty_like(x)
        a0, b1, b2, y1, y2 = self.a0, self.b1, self.b2, self.y1, self.y2
        for i, v in enumerate(x):
            y = a0 * v + b1 * y1 + b2 * y2
            y2, y1 = y1, y
            out[i] = y
        self.y1, self.y2 = y1, y2
        return out


def synthesize(text: str, speaker: str = "host", sr: int = 44100, variation: float = 1.6,
               max_seconds: float | None = None, seed: int | None = 7) -> np.ndarray:
    f0_base, char_s, formant = voice_for(speaker)
    rng = random.Random(seed)
    clean = "".join(ch for ch in unicodedata.normalize("NFD", text.strip()) if unicodedata.category(ch) != "Mn")
    letters = sum(ch.isalnum() for ch in clean)
    if max_seconds:
        letters = min(letters, max(1, int(max_seconds / char_s)))
    if letters == 0:
        return np.zeros(0, np.float32)
    question, shout = clean.endswith("?"), "!" in clean
    parts, phase, done = [], 0.0, 0
    for raw in clean:
        if done >= letters:
            break
        c = raw.lower()
        if not c.isalnum():
            pause = 0.02 if c == " " else 0.11 if c in ",;:" else 0.17 if c in ".!?\n" else 0.0
            parts.append(np.zeros(int(pause * sr), np.float32))
            continue
        progress = done / (letters - 1) if letters > 1 else 0.0
        done += 1
        semis = (rng.random() * 2 - 1) * variation
        semis += progress * progress * 5 if question else -progress * 1.5
        if shout:
            semis += 1.5
        if raw.isupper():
            semis += 2
        f0 = f0_base * 2 ** (semis / 12)
        gain = 1.15 if shout else 1.0
        f1, f2 = _formants(c)
        r1, r2 = _Resonator(f1 * formant, 90, sr), _Resonator(f2 * formant, 140, sr)
        kind = _kind(c)
        noise_n = int(0.007 * sr) if kind == "plosive" else int(0.02 * sr) if kind == "fricative" else 0
        if noise_n:
            white = np.array([rng.random() * 2 - 1 for _ in range(noise_n)], np.float32)
            prev = np.concatenate([[0.0], white[:-1]])
            parts.append(((white - prev * 0.8) * 0.25 * gain * (1 - np.arange(noise_n) / noise_n)).astype(np.float32))
        n = int(char_s * sr)
        ph = (phase + np.arange(1, n + 1) * f0 / sr) % 1.0
        phase = float(ph[-1])
        src = (2 * ph - 1).astype(np.float32)
        y = r1.run(src) + 0.6 * r2.run(src)
        attack, rel = max(1.0, 0.004 * sr), 0.55 * n
        i = np.arange(n)
        env = np.where(i < attack, i / attack, np.where(i > rel, 1 - (i - rel) / (n - rel), 1.0))
        parts.append((y * env * gain).astype(np.float32))
    data = np.concatenate(parts) if parts else np.zeros(0, np.float32)
    peak = float(np.abs(data).max()) if data.size else 0.0
    return data * (0.9 / peak) if peak > 1e-6 else data


def write_wav(path: str, data: np.ndarray, sr: int = 44100) -> float:
    pcm = (np.clip(data, -1, 1) * 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(pcm.tobytes())
    return len(data) / sr


if __name__ == "__main__":
    if len(sys.argv) != 4:
        print(__doc__)
        raise SystemExit(1)
    print(f"{write_wav(sys.argv[3], synthesize(sys.argv[2], sys.argv[1])):.2f} s")
