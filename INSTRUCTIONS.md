# Running the Unity Project

This guide covers the supported runtime: a local Ollama LLM with scripted offline fallbacks, and live images from Cloudflare FLUX.2 klein 4B with local-art fallbacks.

---

## 1. Requirements

### Required to Run the Game
* **Unity Hub** + **Unity Editor `6000.6.10f1`** (see `ProjectSettings/ProjectVersion.txt`)
* **No external API or server is strictly required** — `unity/Assets/` is self-contained and every AI agent has an automatic **offline (scripted) fallback**, so the game runs out of the box.

### Optional (for live generation)
* **Local LLM:** [Ollama](https://ollama.com), configured by `tools/ollama/setup_ollama.ps1`. If Ollama is unavailable, the agents use their scripted offline fallbacks.
* **Live images:** Cloudflare Workers AI with **FLUX.2 klein 4B**. If it is unavailable or unconfigured, the game uses its local fallback art.

---

## 2. Accounts and Installation

### Unity account
1. Create a Unity ID at [id.unity.com](https://id.unity.com/account/new) and verify your email.
2. Install and open [Unity Hub](https://unity.com/download), then sign in with that Unity ID.
3. If Hub asks for a license, select **Get a free Personal license** (eligibility and terms apply).
   A Unity account is needed to sign in and manage the Editor license; it is not used by the game at runtime.

### Ollama account
No Ollama account is required to install Ollama or run local models. Download and install it from
[ollama.com/download](https://ollama.com/download). An Ollama account is only relevant to Ollama's
separate cloud features; this project uses the local Ollama server and does not use those features
([Ollama FAQ](https://ollama.com/docs/faq)).

### Cloudflare account (optional, for live images)
1. Create an account at [dash.cloudflare.com/sign-up](https://dash.cloudflare.com/sign-up) and verify your email.
2. Open **Workers AI** in the Cloudflare dashboard and follow **Get started → Use REST API**.
3. Create a Workers AI API token using Cloudflare's template, then copy both the token and your
   Account ID. If creating a custom token, grant the Workers AI **Read** and **Edit** permissions.
4. Enter the Account ID and token in the setup wizard when it asks to enable FLUX. The token is
   entered using hidden input and saved in Windows user environment variables, not in project JSON.
   Restart Unity Hub after setup. Live images are optional; declining Cloudflare keeps the local fallback art.

Official account and token guides: [Unity ID](https://docs.unity.com/en-us/cloud/accounts/create-account),
[Workers AI REST API setup](https://developers.cloudflare.com/workers-ai/get-started/rest-api/).

## 3. Unity Installation & Launch

1. Install **Unity Hub** from [unity.com/download](https://unity.com/download).
2. In Unity Hub → **Installs** → **Install Editor**, install version **`6000.6.10f1`**.
3. Clone the repository and in Unity Hub click **Add → Add project from disk**, selecting the **`unity/`** folder (not the repo root).
4. Open the project. The first launch takes a few minutes while Unity generates `Library/`.
5. Press **Play** in the Editor (no specific scene needs to be opened—`GameBootstrap.cs` initializes the game automatically on load).
   * The title screen displays the 4 AI agents (`plot`, `dialogue`, `host`, `music`) and the active model/provider for each.

---

## 4. Local LLM Configuration (`llm_config.json`)

The game reads `llm_config.json` from the first location found:
1. `{Application.persistentDataPath}/llm_config.json`
2. `unity/Assets/StreamingAssets/llm_config.json`
3. *(Editor only)* `data/llm/llm_config.json`

The game accepts only an OpenAI-compatible endpoint on the local machine (for example Ollama at `http://localhost:11434/v1`). Cloud LLM providers and remote endpoints are rejected and those agents run offline instead.

### Run with Ollama
1. Install [Ollama](https://ollama.com).
2. From the repo root, run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/ollama/setup_ollama.ps1
   ```
   The English-language interactive wizard asks for a VRAM tier, recommends one of four Ollama profiles, and imports only the selected model. Choose `None` to skip model downloads and use the offline agents. It also lets you enable Cloudflare FLUX or disable live image calls.
3. If you selected an Ollama model, restart Ollama (quit it from the system tray and reopen it) so `OLLAMA_KEEP_ALIVE=60m` takes effect.
4. The wizard writes `llm_config.json` and `image_config.json` to the Unity persistent-data, StreamingAssets, and editor config locations. Start Ollama if selected, then press Play. If a local model is missing or a request fails, that agent falls back to its scripted version.

The VRAM choices are recommendations, not hardware detection: no GPU/1 GB recommends `magerit-fast`, 4 GB `magerit-npc`, 8 GB `magerit-chat`, and 12+ GB `magerit-plot`. Ollama may use system RAM/CPU when VRAM is insufficient, with slower performance.
Case-file generation stays on its offline implementation unless `magerit-plot` is selected, because the other profiles have shorter context/output limits.

### Run entirely offline
Do not create `llm_config.json`, or set its top-level `"provider"` to `"offline"`. The game then uses scripted agents and does not call an LLM.

---

## 5. Live FLUX Image Generation (`image_config.json`)

For crime-scene and key-clue images, the setup wizard configures Cloudflare Workers AI **FLUX.2 klein 4B** or disables live generation. Other image providers and models are ignored by the game.

When enabling it, provide `CLOUDFLARE_ACCOUNT_ID` and `CLOUDFLARE_API_TOKEN` (Workers AI permission required). The account ID and token are saved as user environment variables; the token is entered with hidden input and is never written to JSON. Restart Unity Hub after setup. If FLUX is disabled, unconfigured, or unavailable, the game uses local room/clue fallback art; it does not switch to another image service.

*(Note: NPC & Host gibberish voices are synthesized locally on the fly by `Animalese.cs` with no extra setup or external models required.)*
