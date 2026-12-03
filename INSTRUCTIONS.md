# Running the Unity Project

This guide covers requirements, Unity installation, local Ollama setup, and all supported LLM and image-generation alternatives.

---

## 1. Requirements

### Required to Run the Game
* **Unity Hub** + **Unity Editor `6000.6.10f1`** (see `ProjectSettings/ProjectVersion.txt`)
* **No external API or server is strictly required** — `unity/Assets/` is self-contained and every AI agent has an automatic **offline (scripted) fallback**, so the game runs out of the box.

### Optional (for Live AI Agents & Generated Images)
* **Local LLM:** [Ollama](https://ollama.com) (configured via `tools/ollama/setup_ollama.ps1`)
* **Cloud LLM (any of):** Hugging Face Inference Providers (`HF_TOKEN`), Groq (`GROQ_API_KEY`), Google Gemini (`GEMINI_API_KEY` / `GOOGLE_API_KEY`), or OpenAI (`OPENAI_API_KEY`)
* **Live Images (any of):** Cloudflare Workers AI (`CLOUDFLARE_ACCOUNT_ID` + `CLOUDFLARE_API_TOKEN`), local `sd-server` (`stable-diffusion.cpp`), Kaggle T4 notebook (`tools/images/kaggle_image_server.py`), or Pollinations (`POLLINATIONS_API_KEY` optional)

---

## 2. Unity Installation & Launch

1. Install **Unity Hub** from [unity.com/download](https://unity.com/download).
2. In Unity Hub → **Installs** → **Install Editor**, install version **`6000.6.10f1`**.
3. Clone the repository and in Unity Hub click **Add → Add project from disk**, selecting the **`unity/`** folder (not the repo root).
4. Open the project. The first launch takes a few minutes while Unity generates `Library/`.
5. Press **Play** in the Editor (no specific scene needs to be opened—`GameBootstrap.cs` initializes the game automatically on load).
   * The title screen displays the 4 AI agents (`plot`, `dialogue`, `host`, `music`) and the active model/provider for each.

---

## 3. LLM Configuration (`llm_config.json`)

The game reads `llm_config.json` from the first location found:
1. `{Application.persistentDataPath}/llm_config.json`
2. `unity/Assets/StreamingAssets/llm_config.json`
3. *(Editor only)* `data/llm/llm_config.json`

> **Never commit `llm_config.json`** if it contains API keys (it is git-ignored).

### Alternative A: Local with Ollama (Recommended Free/Local AI)
1. Install [Ollama](https://ollama.com).
2. From the repo root, run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/ollama/setup_ollama.ps1
   ```
   This pulls `qwen2.5:7b` and `qwen2.5:1.5b`, creates custom models (`magerit-plot`, `magerit-chat`, `magerit-fast`), and sets `OLLAMA_KEEP_ALIVE=60m` so models stay loaded in memory.
3. **Restart Ollama** (quit from the system tray and reopen) so `OLLAMA_KEEP_ALIVE` takes effect.
4. Create `unity/Assets/StreamingAssets/llm_config.json`:
   ```json
   {
     "provider": "ollama",
     "base_url": "http://localhost:11434/v1",
     "model": "magerit-chat",
     "timeout_seconds": 120,
     "agents": {
       "plot":     { "model": "magerit-chat", "timeout_seconds": 300 },
       "cases":    { "provider": "offline" },
       "dialogue": { "model": "magerit-chat" },
       "host":     { "model": "magerit-fast", "timeout_seconds": 30 },
       "music":    { "model": "magerit-fast", "timeout_seconds": 15 }
     }
   }
   ```
   * *Note:* `cases` is set to `"offline"` by default for fast CPU play. To generate case files with the LLM instead, change it to `{ "model": "magerit-plot", "timeout_seconds": 900 }`.

### Alternative B: Cloud Providers (Hugging Face, Groq, Gemini, OpenAI)
* **Hugging Face (multi-model default):** Copy `unity/Assets/StreamingAssets/llm_config.example.json` to `unity/Assets/StreamingAssets/llm_config.json` and set `HF_TOKEN` as an environment variable (or paste your fine-grained token into each `api_key`).
* **Single Cloud Key (`auto`):** Put a single key in `llm_config.json` (`hf_...` → Hugging Face, `gsk_...` → Groq, otherwise → Gemini) or set `GROQ_API_KEY` / `GEMINI_API_KEY` / `OPENAI_API_KEY`:
  ```json
  { "provider": "auto", "api_key": "gsk_..." }
  ```

### Alternative C: Fully Offline (Scripted Fallback)
* Do not create `llm_config.json`, or set `"provider": "offline"`. All agents fall back to scripted behavior automatically.

---

## 4. Live Image Generation (`image_config.json`)

For crime-scene and key-clue images, copy `data/llm/image_config.example.json` to `unity/Assets/StreamingAssets/image_config.json` (or `data/llm/image_config.json` in Editor). The game tries enabled providers **in order** and falls back to static room art if none respond:

1. **Cloudflare Workers AI (`flux-2-klein-4b`)**: Free tier (10,000 neurons/day). Set environment variables `CLOUDFLARE_ACCOUNT_ID` and `CLOUDFLARE_API_TOKEN` (with Workers AI permission).
2. **Local SD-Turbo (`sdapi` at `http://127.0.0.1:7860`)**: CPU-friendly via `stable-diffusion.cpp`:
   ```powershell
   sd-server -m sd_turbo.safetensors --listen-port 7860
   ```
3. **Kaggle T4 + Animagine XL 4.0**: Run `tools/images/kaggle_image_server.py` in a Kaggle T4 notebook (Internet enabled), paste the printed `trycloudflare.com` URL into `base_url`, and set `IMAGE_SERVER_TOKEN`.
4. **Pollinations**: Works keyless (rate-limited, `sana` model) or with `POLLINATIONS_API_KEY` (`flux-2-klein-4b` / `klein`).

*(Note: NPC & Host gibberish voices are synthesized locally on the fly by `Animalese.cs` with no extra setup or external models required.)*
