# Magerit Mystery

A murder-mystery visual novel made in Unity where generative AI writes and runs every case.
Ten students are locked inside Magerit Highschool by a mysterious Host. Each case starts with
a body. The player is one of the students, the Detective. They have 7 dice rounds to inspect
rooms, question the others and unlock clues with special skills. Then a class trial votes on
the culprit: a wrong vote ends the game, and solving 3 cases wins it.

Group 4 · GenAI & LMs practical project · UPM MUCD 2026-27

| | |
| --- | --- |
| Repository | https://github.com/101PHOENIX/genai-lms-project-group4 |
| Game intro (31 seconds) | [Watch the intro](unity/Assets/StreamingAssets/intro.mp4) |
| Play on Windows | Open the project in Unity and press **Play** (see below). |
| Final report | [Magerit Mystery (PDF)](docs/Magerit-Mystery.pdf) · [LaTeX source](docs/Magerit-Mystery.tex) |
| Game overview | [One-page summary (PDF)](docs/Game-Overview.pdf) |
| Moodle PDF outline | [`docs/SUBMISSION.md`](docs/SUBMISSION.md) |
| Team and task distribution | [`docs/TASK_DISTRIBUTION.md`](docs/TASK_DISTRIBUTION.md) |

## Concept: why the game needs GenAI

- **Every case is new.** The case generator (`narrative/master_system_prompt.md`) writes the
  hidden truth of each case as JSON: victim, killer or suicide, accomplice, weapon, motive,
  autopsy, 4–5 key clues, false leads and a secret for every student. The game validates and
  repairs it before play (`Core/CaseValidator.cs`).
- **Every student talks through an LLM.** The dialogue agent (`narrative/action_system_prompt.md`)
  answers the player in character, lies when the case says so and changes trust. The engine
  decides which clues an answer may reveal. The model never sees the whole case and cannot
  name the culprit (`ClueAccess`, `Leaks`).
- **Four agents, each with an offline fallback.** Plot (story arc and ending), dialogue (NPCs),
  Host (live lines and the trial debate) and music (picks the loop for the tension).
- **Generated media.** Crime-scene and clue images come live from FLUX.2 klein 4B on Cloudflare
  Workers AI, with local art as the fallback. The intro trailer uses Veo 3.1 clips and a
  MiniMax Music v2 score. The music loops come from ACE-Step 1.5 and the sound effects from
  Stable Audio (`data/dynamic audio/CREDITS.txt`).

Design rule: **the LLM proposes, the game decides.** Every model output is checked by code
before it changes the game state ([`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)).

## How to run

1. Install Unity Hub and Unity Editor **6000.6.10f1**.
2. Add the `unity/` folder as a project in Unity Hub, open it and press **Play**.
   No scene needs to be opened.
3. Agents use a local Ollama model or their scripted offline fallback; remote LLM providers are not used by the game.
   Live crime-scene and clue images use Cloudflare FLUX.2 klein 4B only, with local art as the fallback.
   Run `powershell -ExecutionPolicy Bypass -File tools/ollama/setup_ollama.ps1` for the interactive model/Cloudflare setup.
   See [`INSTRUCTIONS.md`](INSTRUCTIONS.md) for details.

Tests and measurements:

```bash
dotnet test tests/CoreTests
python tools/benchmark_llm.py --provider ollama --model magerit-plot --runs 1 --retry
python tools/run_injection.py
```

PlayMode tests run from Unity's Test Runner (`unity/Assets/Tests/PlayMode`).

## Status

| Area | State |
| --- | --- |
| Full loop: character select → 3 cases → trial → ending | Playable |
| Case generator, NPC dialogue, Host, plot, music agents | Live via local Ollama or scripted offline fallback |
| Live crime-scene and clue images | Live (Cloudflare FLUX.2 klein 4B) with room-art fallback |
| Tests | Current counts in [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) §3 |
| Prompt and model iterations | [`PROMPT_LOG.md`](PROMPT_LOG.md), [`ITERATION_LOG.md`](ITERATION_LOG.md), raw runs in `baselines/` |

## Repository map

| Folder | What is there |
| --- | --- |
| `unity/` | The game (Unity 6). Engine-free rules in `Assets/Scripts/Core`, UI in `Assets/Scripts/Game` |
| `narrative/` | System prompts for every agent, `game_context.json` (cast, rooms), `sample_case.json` (the case-file contract) |
| `tools/` | Benchmarks, validators, asset importers, intro video builder |
| `tests/` | .NET unit tests (`CoreTests`) and the prompt-injection set (`injection`) |
| `baselines/` | Saved model outputs and `summary.json` for every measured run |
| `data/` | Agent configs and team working material (art, audio, narrative) |
| `docs/` | Architecture, Moodle PDF outline, task distribution, jury self-critique |
