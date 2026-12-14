# API keys and tokens used by the project

Every key and token the game and its tools can use, what each one is for, where the code reads it and how to get it.

**No secret values go in this file or anywhere in the repository.** Keys live in environment variables (Windows: *Edit
the system environment variables* → User variables, then restart Unity) or in the local config files listed at the end,
which git ignores.

Every key is optional. Without one, an agent or image provider goes to the next option and finally plays offline, so the
game always runs.

## Text models (the AI agents)

| Variable | Provider | Used by | Read in | Get it at |
| --- | --- | --- | --- | --- |
| `GROQ_API_KEY` | Groq (`gsk_...`) | Any agent with `"provider": "groq"` (case files use `openai/gpt-oss-120b`, dialogue `openai/gpt-oss-20b`). Also `tools/benchmark_llm.py` and `tools/run_injection.py --provider groq` | `Core/Llm/LlmClient.cs` (`ResolveProvider`), `Net/UnityLlm.cs` | <https://console.groq.com/keys> |
| `HF_TOKEN` (alias `HUGGINGFACE_API_KEY`) | Hugging Face Inference Providers (`hf_...`) | Any agent with `"provider": "huggingface"` | `Core/Llm/LlmClient.cs`, `Net/UnityLlm.cs` | <https://huggingface.co/settings/tokens>: a *fine-grained* token with "Make calls to Inference Providers" |
| `GEMINI_API_KEY` (alias `GOOGLE_API_KEY`) | Google Gemini | Any agent with `"provider": "gemini"`; `tools/benchmark_llm.py` | `Core/Llm/LlmClient.cs`, `Net/UnityLlm.cs` | <https://aistudio.google.com/apikey> |
| `OPENAI_API_KEY` | Any OpenAI-compatible server (`"provider": "openai"` / `local` / `ollama`) | Only if that server asks for a key. Local Ollama needs none | `Core/Llm/LlmClient.cs` | The server's own settings |
| `POLLINATIONS_API_KEY` | Pollinations (text) | `"provider": "pollinations"`, the last resort with `auto` | `Core/Llm/LlmClient.cs` | <https://enter.pollinations.ai/keys> |

How a key is chosen (`LlmSettings.ResolveProvider`):

1. The agent's `api_key` in `llm_config.json`, if set, wins over the environment.
2. With `"provider": "auto"`, a key that starts with `hf_` selects Hugging Face, `gsk_` selects Groq and any other key
   selects Gemini. With no key in the file, the environment is checked in this order: Gemini → Groq → Hugging Face →
   Pollinations.
3. No key at all: keyless Pollinations is too limited for case files (800-token replies, 1 reply per 45 s), so the agent
   plays offline.

The event reactions (`Core/Agents/ReactionAgent.cs`) have no key of their own: they use the **host** agent's
provider, model and key.

## Image models (crime scene and clues)

| Variable | Provider | Used by | Read in | Get it at |
| --- | --- | --- | --- | --- |
| `CLOUDFLARE_ACCOUNT_ID` | Cloudflare Workers AI | First live image provider: FLUX.2 klein 4B (free tier: 10,000 neurons/day, about 26 per image). Also `tools/benchmark_cf_images.py` and `tools/make_intro_crime_shots.py` | `Net/ImageProviders.cs` | Cloudflare dashboard → Workers AI (the account id is shown there) |
| `CLOUDFLARE_API_TOKEN` | Cloudflare Workers AI | Same as above. The token needs the **Workers AI** permission | `Net/ImageProviders.cs`, the two tools above | Cloudflare dashboard → My Profile → API Tokens |
| `IMAGE_SERVER_TOKEN` | Our own Kaggle image server (Animagine XL 4.0 on a T4) | The `sdapi` provider pointing at `tools/images/kaggle_image_server.py`. Set in `image_config.json` as `"api_key_env": "IMAGE_SERVER_TOKEN"` | `Net/ImageProviders.cs`, `tools/images/kaggle_image_server.py` | Printed by the server when it starts in the Kaggle notebook; a new one each session |
| `POLLINATIONS_API_KEY` (the tool also accepts `POLLINATIONS_KEY`) | Pollinations (images) | Last image provider. With a key it uses FLUX.2 klein 4B (`"model": "klein"`); keyless it gets 1 image per ~46 s with the default model | `Net/ImageProviders.cs`, `tools/benchmark_images.py` | <https://enter.pollinations.ai/keys> |

Cloudflare is skipped when either of its two variables is missing. The local SD-Turbo server and Ollama need no key.

## Status on the team laptop (checked 2026-12-14, values not shown)

| Variable | Set as a user variable |
| --- | --- |
| `GROQ_API_KEY` | yes |
| `CLOUDFLARE_ACCOUNT_ID` | yes |
| `CLOUDFLARE_API_TOKEN` | yes |
| `HF_TOKEN`, `HUGGINGFACE_API_KEY`, `GEMINI_API_KEY`, `GOOGLE_API_KEY`, `OPENAI_API_KEY`, `POLLINATIONS_API_KEY`, `POLLINATIONS_KEY`, `IMAGE_SERVER_TOKEN` | no |

With the current `data/llm/llm_config.json` (all its `api_key` fields are empty):

| Agent | Provider / model | Key it uses |
| --- | --- | --- |
| plot, cases, dialogue | Groq: `openai/gpt-oss-120b` (dialogue: `openai/gpt-oss-20b`) | `GROQ_API_KEY` |
| host, music, event reactions | Local Ollama: `magerit-fast` | none |
| live images | Cloudflare FLUX.2 klein 4B | `CLOUDFLARE_ACCOUNT_ID` + `CLOUDFLARE_API_TOKEN` |

## Local config files that may hold a key

| File | In `.gitignore` | Tracked by git | Note |
| --- | --- | --- | --- |
| `data/llm/llm_config.json` | yes | no | The team's per-agent setup. Safe to put a key in its `api_key` fields, but environment variables are preferred |
| `unity/Assets/StreamingAssets/llm_config.json` | yes | no | Copy that ships with a build |
| `data/llm/image_config.json` | yes | no | May hold a Kaggle tunnel URL |
| `unity/Assets/StreamingAssets/image_config.json` | yes | no | Copy that ships with a build |

The templates `data/llm/llm_config.example.json` and `data/llm/image_config.example.json` are tracked and must keep
their `api_key` fields empty.

## If a key leaks

Revoke it straight away on the provider's page (the links above), create a new one and update the environment variable.
Deleting the commit is not enough: the repository is on GitHub, and a pushed key must be treated as compromised.
