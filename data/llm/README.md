# Local LLM and live image configuration

The game runtime has two supported modes for text generation:

- **Local Ollama LLM:** each agent sends requests only to an OpenAI-compatible endpoint on
  the same machine, normally `http://localhost:11434/v1`.
- **Scripted offline fallback:** used when no local model is configured, an agent is set to
  `"provider": "offline"`, or a local request fails. Remote LLM providers and endpoints are
  rejected by the game.

## Set up Ollama

1. Install Ollama from <https://ollama.com>.
2. From the repository root, run the interactive setup:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/ollama/setup_ollama.ps1
   ```

   Choose a VRAM tier to get a recommendation, then import that model, select another of the
   four profiles, or choose `Ninguno` to stay offline. The wizard downloads only the selected
   profile's base model and writes the runtime configs. Choose `None` to skip model downloads.
   The mapping is advisory: no GPU/1 GB
   recommends `magerit-fast`, 4 GB `magerit-npc`, 8 GB `magerit-chat`, and 12+ GB `magerit-plot`.
   Case-file generation uses the offline implementation unless `magerit-plot` is selected;
   the other profiles have shorter context/output limits.
3. Start Ollama before running the Unity project if you imported a model. If it is stopped or a model is unavailable,
   affected agents use the scripted fallback.

The game looks for `llm_config.json` in this order:

1. `{Application.persistentDataPath}/llm_config.json`
2. `unity/Assets/StreamingAssets/llm_config.json`
3. (Editor only) `data/llm/llm_config.json`

For fully offline gameplay, omit the config or set its top-level provider to `"offline"`.
Do not add cloud credentials; the game does not use cloud LLM providers.

## Live images: Cloudflare FLUX only

Crime-scene and clue images can be generated live only with Cloudflare Workers AI
**FLUX.2 klein 4B**. The project configuration and runtime reject other image providers or
models. If FLUX is not configured or a request fails, the game uses its local fallback art.

The setup wizard asks whether to enable FLUX. If enabled, enter a Cloudflare Account ID and
an API token with Workers AI permission. It stores them as user environment variables (the
token prompt is hidden) and writes only the variable name to `image_config.json`. If disabled,
the config prevents all live image calls and the game uses its local fallback art.

Keep credentials out of JSON files and source control. Restart Unity Hub after changing
environment variables so Unity inherits them. Image configuration is searched in
`Application.persistentDataPath`, `unity/Assets/StreamingAssets`, and (in the Editor)
`data/llm`, in that order.

## Localized dialogue voices

NPC and Host gibberish voices are synthesized locally by
`unity/Assets/Scripts/Game/Audio/Animalese.cs`; they do not use an LLM or external service.
