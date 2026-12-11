"""Import the team's music and SFX from data/dynamic audio into the Unity project.

    python tools/import_audio.py            # copies into unity/Assets/Resources/Audio/{Music,Sfx}
    python tools/import_audio.py --check    # only reports what it would do

File names are kept: they are the ids GameAudio loads (Resources.Load without extension).
Import settings (streaming Vorbis music, decompressed mono SFX) come from Editor/AudioImportSettings.cs.
"""
from __future__ import annotations

import argparse
import filecmp
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "data" / "dynamic audio"
DST = ROOT / "unity" / "Assets" / "Resources" / "Audio"

FOLDERS = {"Music": "Music", "SFX": "Sfx"}
EXTS = {".wav", ".mp3", ".ogg"}


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--check", action="store_true", help="report only, copy nothing")
    args = ap.parse_args()

    jobs: list[tuple[Path, Path]] = []
    for src_name, dst_name in FOLDERS.items():
        for f in sorted((SRC / src_name).iterdir()):
            if f.suffix.lower() in EXTS:
                jobs.append((f, DST / dst_name / f.name))
    credits = SRC / "CREDITS.txt"
    if credits.exists():
        jobs.append((credits, DST / "CREDITS.txt"))

    copied = 0
    for src, dst in jobs:
        if dst.exists() and filecmp.cmp(src, dst, shallow=False):
            continue
        print(("would copy " if args.check else "copy ") + f"{src.relative_to(ROOT)} -> {dst.relative_to(ROOT)}")
        if not args.check:
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
        copied += 1
    print(f"{copied} file(s) {'to copy' if args.check else 'copied'}, {len(jobs) - copied} up to date.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
