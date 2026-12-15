"""Copy the narrative files Unity reads at runtime into unity/Assets/Resources/Data.

    python tools/sync_unity_data.py

narrative/game_context.json          -> Resources/Data/game_context.json
narrative/master_system_prompt.md    -> Resources/Data/master_system_prompt.txt   (TextAsset needs .txt)
narrative/action_system_prompt.md    -> Resources/Data/action_system_prompt.txt
narrative/plot_system_prompt.md      -> Resources/Data/plot_system_prompt.txt     (plot agent: arc + ending)
narrative/host_system_prompt.md      -> Resources/Data/host_system_prompt.txt     (host agent: Host lines + trial)
narrative/music_system_prompt.md     -> Resources/Data/music_system_prompt.txt    (music agent)
narrative/reaction_system_prompt.md  -> Resources/Data/reaction_system_prompt.txt (event reactions)

Run it after every prompt/context change. tests/CoreTests fails if the copies are out of date.
"""
from __future__ import annotations

import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DST = ROOT / "unity" / "Assets" / "Resources" / "Data"
FILES = {
    "narrative/game_context.json": "game_context.json",
    "narrative/master_system_prompt.md": "master_system_prompt.txt",
    "narrative/action_system_prompt.md": "action_system_prompt.txt",
    "narrative/plot_system_prompt.md": "plot_system_prompt.txt",
    "narrative/host_system_prompt.md": "host_system_prompt.txt",
    "narrative/music_system_prompt.md": "music_system_prompt.txt",
    "narrative/reaction_system_prompt.md": "reaction_system_prompt.txt",
}

if __name__ == "__main__":
    DST.mkdir(parents=True, exist_ok=True)
    for src, dst in FILES.items():
        shutil.copyfile(ROOT / src, DST / dst)
        print(f"{src} -> {(DST / dst).relative_to(ROOT)}")
