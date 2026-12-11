# LLM configuration: the 4 AI agents

The game runs four AI agents. Each one can use its own provider and model, and each one falls back on its own to an
offline (scripted) version, so the game never stalls.

| Agent (`agents.<name>`) | What it does | Prompt (`narrative/`) | Calls per playthrough |
| --- | --- | --- | --- |
| `plot` | The story of the whole run (why everyone is locked in, a thread for each case, the final twist), the 3 hidden case files, and the final revelation | `plot_system_prompt.md` + `master_system_prompt.md` | ~5-8 |
| `dialogue` (**BuLLe**) | NPC interrogations and room inspections | `action_system_prompt.md` | ~10-25 |
| `host` | The Host's live lines (dice, lost turn, last round, trial, verdict) and the class-trial debate | `host_system_prompt.md` | ~25 |
| `music` | Picks the music loop from the tension (rounds left, clues, hostile suspects, events) | `music_system_prompt.md` | ~20-40 |

The engine always has the last word. Clue access, the anti-cheat rules, leak checks on the dialogue, the Host and the trial,
and the list of tracks the music agent may pick from are all enforced in code (`unity/Assets/Scripts/Core/Agents`, `Core/Llm`).

## Quick start (Hugging Face)

1. Create a free token at <https://huggingface.co/settings/tokens>. Use a *fine-grained* token with "Make calls to Inference Providers".
2. Copy `llm_config.example.json` to `llm_config.json` (in this folder). Then either paste the token into each agent's `api_key`,
   or leave those fields empty and set the environment variable `HF_TOKEN`.
3. Press Play. The title screen lists the 4 agents and the model each one uses.

Hugging Face models are called through `https://router.huggingface.co/v1/chat/completions` (OpenAI format), so any
chat model on <https://huggingface.co/models> that an Inference Provider serves will work. Copy its id, e.g. `Qwen/Qwen2.5-72B-Instruct`.
If a provider does not serve the model, the agent tries the next default model and then goes offline.
The free tier has a small monthly credit. The music and host agents make the most calls, so give them small models.

## The BuLLe model

We have not found the exact Hugging Face id of the model the team recommended ("BuLLe"). Once you have it, put it in
`agents.dialogue.model` (e.g. `"model": "<org>/<BuLLe-model-id>"`). If it is not served by HF Inference Providers, run it
locally (below) and point `dialogue` at it.

## Settings per agent

The top-level fields are the defaults; each `agents.<name>` entry overrides them:

- `provider`: `huggingface` | `groq` | `gemini` | `openai` (any OpenAI-compatible server, also `local` / `ollama`) | `pollinations` | `offline`.
  Leave it empty to use the top-level provider.
- `model`, `api_key`, `base_url`: empty means inherit, but only when the agent uses the same provider as the top level
  (a Groq key or model id means nothing to Hugging Face).
- `timeout_seconds` (0 = inherit) and `temperature` (-1 = inherit). The host and music agents are always capped at 20 s and 10 s with one attempt.
- `"provider": "offline"` turns that agent off (scripted version).

Keys from the environment: `HF_TOKEN`, `GROQ_API_KEY`, `GEMINI_API_KEY` / `GOOGLE_API_KEY`, `OPENAI_API_KEY`.
With `"provider": "auto"` at the top level, a key starting with `hf_` selects Hugging Face, `gsk_` selects Groq, and any other key selects Gemini.

### The old setup still works

A single Groq or Gemini key with no `agents` section runs all four agents on that model, as before:

```json
{ "provider": "auto", "api_key": "gsk_..." }
```

### Running locally with Ollama (the team's current setup)

1. Install Ollama (<https://ollama.com>) and run `powershell -ExecutionPolicy Bypass -File tools/ollama/setup_ollama.ps1`.
   This downloads `qwen2.5:3b` (1.9 GB) and creates `magerit-plot` (10k context, for case files) and `magerit-chat`
   (6k context, for dialogue, Host and music). Ollama's default context is too short for a case file.
2. Use this `llm_config.json`. No key is needed:

Fast setup (what `data/llm/llm_config.json` uses now; times measured on the team laptop, CPU only):

```json
{
  "provider": "ollama", "base_url": "http://localhost:11434/v1", "model": "magerit-chat", "timeout_seconds": 120,
  "agents": {
    "plot":     { "model": "magerit-chat", "timeout_seconds": 300 },
    "cases":    { "provider": "offline" },
    "dialogue": { "model": "magerit-chat" },
    "host":     { "model": "magerit-fast", "timeout_seconds": 30 },
    "music":    { "model": "magerit-fast", "timeout_seconds": 15 }
  }
}
```

| Agent | Model | Time |
| --- | --- | --- |
| Story arc | `magerit-chat` (3B) | ~55 s, generated while the player picks a character |
| Cases | offline generator | instant (a 3B model needs ~6+ min per case file on CPU) |
| NPC dialogue | `magerit-chat` (3B) | ~6 s with a warm model |
| Host | `magerit-fast` (1.5B) | ~4 s |
| Music | `magerit-fast` (1.5B) | ~3 s; the rules play the right loop at once, the agent only adjusts it |
| Images | Cloudflare `flux-2-klein-4b` (FLUX.2 klein 4B) | ~5 s, free tier (`CLOUDFLARE_ACCOUNT_ID` + `CLOUDFLARE_API_TOKEN`) |

Tried for NPC dialogue: `magerit-npc` (Llama 3.2 3B, `tools/ollama/npc.Modelfile`): 9.6 s per reply and it broke the NPC's
alibi, so the dialogue stays on Qwen 2.5 3B.

The game warms the local models up on the title screen (it loads them and caches their system prompts). The first load of a model
from disk can take minutes, so `OLLAMA_KEEP_ALIVE=60m` (set by the setup script) stops Ollama unloading them after 5 idle minutes.
For case files from the LLM, set `"cases": { "model": "magerit-plot", "timeout_seconds": 900 }`.

- An explicit `timeout_seconds` on `host`/`music` overrides the 20 s / 10 s cloud caps. Local models get 1 attempt (no retry loop).
- On a laptop without a GPU everything runs on the CPU (measured on the team PC: ~10 tokens/s generated, ~29 tokens/s of prompt),
  so a case file takes minutes and every reply tens of seconds. Ollama also answers one request at a time.
  Measure your machine with `BENCH_TIMEOUT=1200 python tools/benchmark_llm.py --provider ollama --model magerit-plot --runs 1 --interval 0`.
- To try BuLLe, or any other model in GGUF format, `ollama pull` / `ollama create` it and set `agents.dialogue.model`.
- The demo PC must have Ollama running with the models created.

## Where the file is read from

1. `{Application.persistentDataPath}/llm_config.json`
2. `unity/Assets/StreamingAssets/llm_config.json`
3. (Editor only) `data/llm/llm_config.json`

**Never commit `llm_config.json`**: it holds your keys. It is git-ignored.
## Live images (free, no Hugging Face credits)

The crime scene and key-clue images come from the providers in `image_config.json` (same folders as `llm_config.json`;
copy `image_config.example.json`). For every image the game tries them **in order** and uses the first that answers;
if all fail it shows the room art. A local server that is not running is skipped for the rest of the session.
Style references: `data/visuals/STYLE_REFERENCES.md`.

| `type` | What it talks to | Cost |
| --- | --- | --- |
| `sdapi` | `POST {base_url}/sdapi/v1/txt2img`: AUTOMATIC1111, Forge, stable-diffusion.cpp `sd-server`, or `tools/images/kaggle_image_server.py` | free (your PC or Kaggle's GPU) |
| `openai` | `POST {base_url}/v1/images/generations` (e.g. `sd-server`, LocalAI) | free if local |
| `pollinations` | image.pollinations.ai (keyless: 1 image every ~46 s, default model only) | free |

Each provider has its own `prompt_prefix` / `prompt_suffix` / `negative_prompt`, `steps`, `cfg_scale`, `sampler` and
`max_side`, so every model gets prompts in its own dialect (Animagine XL wants quality tags, SD-Turbo wants 1-4 steps and cfg 1).

The example config ships three providers:

1. **Local SD-Turbo** (`stabilityai/sd-turbo`, CPU friendly at 512 px). Download the `.safetensors` from Hugging Face,
   get `sd-server` from the stable-diffusion.cpp releases, and run `sd-server -m sd_turbo.safetensors --listen-port 7860`
   (check `sd-server --help` for your version).
2. **Kaggle T4 + Animagine XL 4.0** (`cagliostrolab/animagine-xl-4.0`, anime SDXL, closest to our visual-novel style).
   Paste `tools/images/kaggle_image_server.py` into a Kaggle notebook (GPU T4, Internet on), run it, put the printed
   `trycloudflare.com` URL in `base_url` and the printed token in `IMAGE_SERVER_TOKEN`. Change `IMAGE_MODEL` at the top of
   the script for any other diffusers model (e.g. `stabilityai/sdxl-turbo` with steps 4, cfg_scale 0).
   Free quota is about 30 GPU hours a week; the URL changes every session.
3. **Pollinations**, last resort (with a key in `POLLINATIONS_API_KEY` it uses **FLUX.2 klein 4B** (`model: "klein"`)).

Hugging Face Spaces are not used: Gradio 5 Spaces return WebP, which Unity cannot decode.

## Animalese voices (Animal Crossing-style dialogue)

`unity/Assets/Scripts/Game/Audio/Animalese.cs` voices every NPC and Host line as Animal Crossing-like gibberish:
each letter becomes a tiny sung syllable with its own pitch wobble, and questions rise at the end. It is synthesised on
the fly (no model, no samples, no network). Every character id gets a stable pitch, speed and timbre; the Host is low and slow.
The narrator and the player's own lines stay silent. Switch it off with `animaleseVoices` on the GameController, or
`Animalese.Enabled = false`. Volume, max length and pitch wobble are on the component.
