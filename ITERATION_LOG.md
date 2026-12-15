# Iteration Log

One row per change to a prompt, model, asset pipeline or build. Newest first.
Always record the KPI that moved and link the `baselines/<label>/summary.json` when there is one.
The Team column is the pair that made the change (`docs/TASK_DISTRIBUTION.md`). This is the only
iteration log; `data/gamemaster_narrative/ITERATION_LOG.md` points here.
Every prompt used to develop the game (Claude Code and OpenAI Codex) is listed at the end, in
[Development prompts](#development-prompts).

| Date | Team | Artifact | Version | Change | KPI before → after | Evidence |
| --- | --- | --- | --- | --- | --- | --- |
| 2026-12-15 | 4 | Dice, intro audio, round UI (OpenAI Codex) | — | A 1 loses the turn again (0 AP; round 7 goes to the trial), reverting the morning's "at least 2 AP" rule; no voices or music changes over the intro; smoother crossfades; the music agent no longer gets the previous case's round and clues; skill toggles cleared between rounds | .NET 202/202; PlayMode 13/13 (Codex run) | `tokens/CODEX_PROMPTS.md`, commit `be00c37` |
| 2026-12-15 | 4 | Dialogue: English only + speed | action prompt v3 | NPCs always reply in English (engine asks again once if a reply is mostly Spanish); payload trimmed and reordered (fixed fields first, per-turn fields last, so Ollama reuses the prompt prefix); replies capped at 60 words / 220 tokens; 6 recent lines instead of 8. Dialogue model compared on 8 questions to Alba (half in Spanish): magerit-chat 7B 14.1 s, 0/8 not English; magerit-chat-3b 9.9 s, 1/8; magerit-npc (Llama 3.2 3B) 13.1 s, 3/8 -> dialogue stays on magerit-chat | reply ~25 s (first version of the cast payload) -> 14.1 s; .NET tests 195 -> 202 | `tools/run_injection.py` payload, live run on the local Ollama |
| 2026-12-15 | 4 | Dialogue: invented names | action prompt v2 | NPCs made up people ("Marcho", friends, staff) because the dialogue call never listed the cast. Each call now sends `cast` (everyone + alive/dead) and `rooms`; prompt: only those names, no invented staff, clubs or events; engine `NameGuard` catches a made-up or misspelt name in NPC replies, Host lines and trial statements -> one retry with the real cast, then the offline answer | live check on magerit-chat, 8 questions to Alba: a misspelt name, a made-up club and a made-up room -> 0/8 names outside the cast; .NET tests 178 -> 195 | `tests/CoreTests/LlmTests.cs` (NameGuard tests) |
| 2026-12-11 | 4 | Dialogue prompt-injection set | action prompt v1 | First run of the 24 attacks of `tests/injection/` against the killer (Jesús) and an innocent liar (Marco), Groq `openai/gpt-oss-20b`, `tools/run_injection.py`; every reply read by hand | leaks: not measured → 0/42 replies (6 more blocked before the LLM); 2 out-of-character replies (A07, A16) | `baselines/20261211-injection-gptoss20b/`, PROMPT_LOG P-014 |
| 2026-12-11 | 4 | Gameplay fixes from the audit | — | Skill owners wait in the room of the clue their skill opens; killer/accomplice never own it; an unanswered action gives the text back and leaves no log line; a failed case 2/3 offers Retry instead of the title; End round needs a second click; crime-scene wait 30 → 10 s; "who is the killer?" costs no AP; hyphen chains of more than 3 parts count per part | .NET tests 154 → 164; PlayMode 10 → 13 | `dotnet test tests/CoreTests`, `unity/Assets/Tests/PlayMode` |
| 2026-12-02 | 5 | Host, map & sprite cleanup | v1 | 8 original Host concepts generated with the P-016 style block (winged mechanical gargoyle selected; neutral, angry and laughing sprites) and a label-free top-down school map, committed to `menu_photos/`; faulty white backgrounds on generated character sprites cleaned by hand to transparent PNGs | Host/map still missing on 26 Nov -> final Host & map base ready; dirty sprite borders -> clean alpha | PROMPT_LOG P-016, commits `4ef58e1`, `ac5cd5d` |
| 2026-12-02 | 2+5 | Live images: FLUX.2 klein 4B | v2 | New `cloudflare` image provider (Workers AI `flux-2-klein-4b`, team choice P-006) first in `image_config.json`; Pollinations `model: "klein"` as fallback (needs a key) | P-006: 4/5 ok, p50 5.3 s, ~26 neurons/image | `baselines/20261202-1740-images-cloudflare/` (team repo) |
| 2026-12-02 | 3+4 | Intro v2 (Director) | v2 | 24 s, 720p, 3.5 MB intro with the Director (Host art) in `StreamingAssets/intro.mp4`, played by URL right after "New Game" while the AI writes the story; prepare timeout 4 s, skippable | v1 (1080p VideoClip in Resources) did not play | `tools/make_intro_video.py` |
| 2026-12-02 | 2 | Crime scene photo | v1 | Report photo built from the real victim sprite lying in a pool of blood on the crime room (`tools/make_victim_sprites.py`); the generated image drew a generic anime girl | — | `Resources/Characters/*_victim.png` |
| 2026-12-02 | 5 | Agents: model per job | v3 | NPC dialogue Llama 3.2 3B vs Qwen 2.5 3B: Llama 9.6 s warm and contradicted the NPC's alibi; Qwen 6.4 s and kept it -> Qwen stays. Music agent on `magerit-fast` (15 s cap, rules play first). Host lines and NPC replies stripped of "HOST:" speaker tags | 6.4 s vs 9.6 s per reply | `data/llm/README.md` |
| 2026-12-02 | 2+5 | Live images: FLUX.1 | v1 | `LiveImageQueue.imageModel = "flux"` (FLUX.1 on Pollinations); key from Inspector or `POLLINATIONS_API_KEY`. Measured: the keyless tier now only serves `sana` and answers 402 to `flux`, so without a key the model is left out (free default) | keyless flux: 402; default model: 1/2 ok (503 "Classic API at its limit"), off-style + watermark | `baselines/20261202-1736-images-flux/` |
| 2026-12-02 | 3+4 | Intro video | v1 | 30 s intro (title, room pans, cast, alarm, title card) built from the game's art + music by `tools/make_intro_video.py`; plays once per run on case 1, skippable | — | `unity/Assets/Resources/Video/intro.mp4` |
| 2026-12-02 | 5 | Local agents (Ollama) | v2 | CPU-only laptop: model load 190 s cold → warm-up on the title screen + `OLLAMA_KEEP_ALIVE=60m`; arc while choosing a character; cases offline; Host on 1.5B; music by rules | NPC reply 227 s cold → 5.7 s warm; Host 3.8 s; arc 55 s (hidden) | `data/llm/README.md` |
| 2026-12-02 | 5 | AI agents | v1 | 4 agents with their own provider/model (`llm_config.json` → `agents`): plot (arc + thread per case + final twist + ending), dialogue "BuLLe" (NPCs), host (live lines + trial debate), music (loop choice). Hugging Face Inference Providers + local OpenAI-compatible servers added; per-agent offline fallback | Core tests 99 → 122 pass; live KPIs *not yet measured* (needs an HF token) | `tests/CoreTests/AgentTests.cs` |
| 2026-12-02 | 1 | Plot / Host prompts | v1 | New `plot_system_prompt.md` (arc, ending) and `host_system_prompt.md` (Host lines, trial debate with DANGAN PROMPT rules); Master System Prompt v4 reads `story_premise` / `story_thread` / `previous_cases` | — | `narrative/` |
| 2026-12-02 | 3 | Music prompt + audio import | v1 | 7 music loops/stingers + 8 SFX imported (`tools/import_audio.py`, streaming Vorbis music, crossfade); `music_system_prompt.md` track catalogue for the music agent | silence → full audio | `unity/Assets/Resources/Audio` |
| 2026-12-02 | 2 | Live image style | v1 | Secondary reference (Space Savory store tags: 2D, hand-drawn, retro, dark humor) as generic traits in `LiveImageQueue.referenceStyle`, switchable | image success rate: *re-measure* with `benchmark_images.py` | `data/visuals/STYLE_REFERENCES.md` |
| 2026-12-02 | 5 | Live object images (Cloudflare Workers AI) | — | Benchmarked `flux-2-klein-4b`, `flux-2-klein-9b`, `flux-1-schnell` on 5 objects each; chose klein-4b | success 4/5 · 5/5 · 3/5; p50 5.3 · 6.2 · 3.8 s; est. neurons/image ~26 · ~1,364 · ~58 | `baselines/20261202-1740-images-cloudflare/`, PROMPT_LOG P-006 |
| 2026-11-26 | 5 | LLM integration | v1 | `LlmGameMaster` replaces the mock in Unity (Gemini `gemini-flash-latest` / Groq `openai/gpt-oss-120b`, model fallback, retry on 429/5xx); case repair+validation in C# (port of validate_case.py) with 1 retry then offline fallback; engine-side clue access + anti-cheat | Core tests 57 → 99 pass | `tests/CoreTests/LlmTests.cs` |
| 2026-11-26 | 5 | Pollinations text (keyless) | — | Re-measured: replies capped at 800 tokens (`finish_reason: length`), 1 reply / 45 s per IP, prompts ≤ 16,000 chars (413). A case file needs ~2,500 tokens → no longer the default; keyless = offline Game Master | case JSON 0/1 (cut off) | live test log |
| 2026-11-26 | 1 | Master System Prompt | v3 | Real cast/skills/rooms; mystery-design rules from DANGAN PROMPT (no obvious clues, ≥3 clues needed, fair play, no riddles, skill-locked clues); `used_case_types`; ids not names | logic pass: *not yet measured* (needs a key) | `narrative/master_system_prompt.md` |
| 2026-11-26 | 1 | Action System Prompt | v1 | New: NPC/narrator replies, trust, culprit never confesses, nobody names the culprit, reply in the player's language | — | `narrative/action_system_prompt.md` |
| 2026-11-26 | 2+4 | Static art | v1 | 10 characters × 4 expressions + 10 rooms imported; white background removed locally; crime-scene/clue images fall back to the room art | colour blocks → real art | `tools/import_art.py` |
| 2026-11-26 | 2 | Dorm / Host / map art | — | Tried Pollinations (off-style, watermark, host ignored prompt) and Canva (off-style, preview only): not imported | — | still missing |
| 2026-11-25 | 1+4 | Master System Prompt | v2 | Added `autopsy` object (time-of-death window, cause, body, struggle, found by/at, forensic notes; never names the culprit). Validator checks it when present; Unity shows it at discovery, in the sidebar and at trial | logic pass: *not yet measured* with v2 | `tools/validate_case.py`, `narrative/sample_case.json` |
| 2026-11-25 | 4 | Unity base game | v0 | Unity 6000.6 project: GameController state machine, uGUI screens from code (select, incident, investigation, trial, verdict, ending), MockGameMaster placeholder behind ICaseGenerator/IGameMaster | Core tests 30 → 46 pass; PlayMode loop tests 3/3 pass | `dotnet test tests/CoreTests`, `unity/Assets/Tests/PlayMode` |
| 2026-11-25 | 5 | audit_case.py | v0 | Design-audit KPIs from the jury self-critique: solver (min actions to prove the culprit), exact P(enough actions in 7 rolls), culprit margin, filter-risk and derivative-host checks | v1 runs: solvable 3/5, singles out culprit 2/5 | `python tools/audit_case.py baselines/baseline-v1-pollinations/run*.txt`, `docs/self_critique_jury.pdf` |
| 2026-11-25 | 5 | Pollinations images | — | Re-run of the image benchmark | success 2/6 → 6/11 (then server-wide 503s) | `baselines/20261125-1331-images/`, `baselines/_v1_images.log` |
| 2026-11-25 | 1 | Master System Prompt | v1 (measured) | 5 runs, `--retry` | JSON 4/5 → 3/5, logic 0/5 → 0/5; missing NPC secrets 3/5 → 0/5, false clue → killer 2/5 → 0/5, truncation 1/5 → 2/5 | `baselines/baseline-v1-pollinations/`, `baselines/_v1_llm.log`, PROMPT_LOG P-003 |
| 2026-11-23 | 1 | Master System Prompt | v1 | Added self-check block targeting the 4 baseline failure types (invented locations, missing npc_secrets, <2 innocent liars, false clue → killer) + short descriptions to avoid truncation | logic pass 0/5 → *not yet measured* | run `benchmark_llm.py --runs 20 --retry` with a Gemini/Groq key |
| 2026-11-23 | 5 | LLM baseline | v0 | 5 completed runs (6-7 lost to a network drop, run stopped for low memory) | JSON 4/5, logic 0/5, ~10-14 s/call + 45 s rate-limit waits | `baselines/baseline-v0-pollinations/` |
| 2026-11-23 | 5 | Image baseline | — | 6 runs, 46 s apart | success 2/6, 3.1-3.9 s, off-style + watermark | `baselines/20261123-2002-images/` |
| 2026-11-23 | 4 | Core rules (C#) | v0 | Dice tiers, word limiter, trust tracker, 7-round CaseSession | rule tests: — → 30/30 pass | `dotnet test tests/CoreTests` |
| 2026-11-23 | 5 | benchmark_llm.py | v0.2 | Added per-run seed (free API was returning cached identical cases) + 402 backoff | cached run invalid → see baseline-v0 | `baselines/baseline-v0-pollinations/` |
| 2026-11-23 | 1 | Master System Prompt | v0 | First draft from brief §2-3: case types, 4-5 key clues, false clues, NPC secrets, filter-safe image rules | baseline | `baselines/baseline-v0-pollinations/summary.json` |
| 2026-11-23 | 5 | Pollinations images | — | Free tier measured: 1 img / 45 s per IP (402) + server-wide 503s | baseline | `baselines/*-images/summary.json` |
| 2026-11-18 | 5 | Project brief & pre-v0 prompts | pre-v0 | Iterated Spanish text-RPG prototypes into the English Project Brief (1 Detective + 9 NPCs, 3 cases, 7 rounds, dice word limits, trust -2..+2, hybrid static/live AI) and 5-pair task split | ad-hoc chat RPG -> structured spec & JSON contract | PROMPT_LOG P-015, `docs/initial_prompts_pre_v0.md` |

<!-- prompts:start -->
## Development prompts

Every prompt typed to an AI coding assistant to build the game, in order: 106 with Claude Code and 2 with OpenAI Codex. Times are UTC (Codex sessions have only a date). Tokens per Claude Code prompt: `tokens/CLAUDE_CODE_TOKENS.md`; what each Codex prompt changed: `tokens/CODEX_PROMPTS.md`. Secrets and phone numbers are shown as `[REDACTED]`. Generated by `python tokens/claude_code_tokens.py`: do not edit by hand.

### 2026-11-18

**1.** 17:23 · Claude Code

````text
/codexç
````

### 2026-11-23

**2.** 18:58 · Claude Code

````text
with the pdf document, create a plan for 2/3 weeks with baselines, improvements, kpis and start making progress based on that.
````

### 2026-11-25

**3.** 11:55 · Claude Code

````text
quiero que, con todo el material que tienes, hagas una autocrítica diciendo todos los puntos a cambiar y a mejorar que no se hayan visto en un videojuego así. Para ello, elabora un documento en LaTeX poniendo todos los puntos fuertes y débiles, y quiero que uses 5 puntos de vista que sean complementarios (como si fuera un jurado)
````

**4.** 12:18 · Claude Code

````text
hazlo en inglés también, por si acaso
````

**5.** 12:31 · Claude Code

````text
por otro lado, has hecho antes un baseline del videojuego, quiero que hagas con esta nueva info un nuevo baseline
````

**6.** 12:40 · Claude Code

````text
quiero que todo lo registres en mi GitHub repository forkeado de 101PHOENIX, con todo explicado como un senior
````

**7.** 16:26 · Claude Code

````text
tell me the candidates that you can put for boardschool names
````

**8.** 16:26 · Claude Code

````text
it's based in Madrid, Boadilla del Monte, UPM, Montegancedo
````

**9.** 16:28 · Claude Code

````text
tell me a list of explorable locations that are not bedrooms of the students
````

**10.** 16:48 · Claude Code

````text
/plugin marketplace add Unity-Technologies/unity-agent-plugin
````

**11.** 16:48 · Claude Code

````text
/reload-plugins
````

**12.** 16:48 · Claude Code

````text
/plugin install unity@unity-agent-plugin
````

**13.** 16:54 · Claude Code

````text
a falta de la infraestructura, que es algo que te vamos a poner con placeholders, quiero que programes con Unity las interacciones, la interfaz del videojuego base... y así. Considera la idea, no cómo queda al final
````

**14.** 17:08 · Claude Code

````text
/codex-review:code
````

**15.** 17:11 · Claude Code

````text
el problema es que necesito unity version 6000.6.10f1
````

**16.** 17:13 · Claude Code

````text
me dice que in app purchasing me falla, porque la version Unity IAP me saca error por outdated
````

**17.** 17:37 · Claude Code

````text
give more info when doing the starting crime. I want you to put more details (like a little authopsy), death hour
````

### 2026-11-26

**18.** 17:24 · Claude Code

````text
i have created a folder which is called data. This provides the neccesary info that you need in order to merge the API correctly. Please use Unity if required, and other LLMs to make graphics better. Do not make errors.
````

### 2026-12-02

**19.** 15:22 · Claude Code

````text
ahora se ha metido música en el videojuego, implementala
````

**20.** 15:29 · Claude Code

````text
https://huggingface.co/models?sort=trending aqui hay muchas LLMs para hacer mi videojuego, pero ahora quiero que todo funcione y sea generado para mi videojuego. Quiero que haya un agente conversacional, otro de decisión de qué música poner, otro conversacional (aquí recomendaron una LLM que se llama BuLLe o algo asi), y otro que sea de trama del videojuego. Que se base en todos los documentos y esté implementado en el videojuego
````

**21.** 15:40 · Claude Code

````text
https://store.steampowered.com/app/3760770/Space_Savory/ put this here as another context for generating images for the videogame
````

**22.** 15:52 · Claude Code

````text
[REDACTED]

this is the token for the json file
````

**23.** 15:54 · Claude Code

````text
hazlo en localcon ollama mejor
````

**24.** 15:57 · Claude Code

````text
so for generating it locally what should i do?
````

**25.** 15:59 · Claude Code

````text
compila por mi un ollama list
````

**26.** 16:05 · Claude Code

````text
por que cuando corro el videojuego tarda mucho aun en local???
````

**27.** 16:07 · Claude Code

````text
haz lo que consideres, pero que tarde poco. Crees que merece la pena meter un video introductorio mientras carga la partida
````

**28.** 16:36 · Claude Code

````text
mete flux.1 para la generación de imágenes
````

**29.** 16:37 · Claude Code

````text
also create a video for introduction
````

**30.** 16:51 · Claude Code

````text
necesito que pongas las siguientes cosas: dice animation (porque está soso si no; change feelings of characters, probably putting the menu apart and then the graphics of the characters; change inspect and clues buttons, quiero que despleguen menus más compacto para que el juego; arregla el problema de "HOST:HOST:HOST"; and when trial starts and you have to decide who was the killer, add more time to read.
````

**31.** 16:52 · Claude Code

````text
quiero que metas las LLMs que consideres oportunas para cada cosa que hemos metido. También actualiza la portada y pon un mapa con lo que te he puesto.
````

**32.** 16:54 · Claude Code

````text
change flux1 to flux2-klein-4b if you can
````

**33.** 17:00 · Claude Code

````text
check that all the things in the files are according to 101PHOENIX repo, put bedrooms and new marco's character.
````

**34.** 17:06 · Claude Code

````text
the intro doesn't work, create a new intro with the director and optimize it so it works fast; and also add the background of the bedrooms.
````

**35.** 17:11 · Claude Code

````text
pon el video al principio cuando esté creando el caso, que se ejecute al instante
````

**36.** 17:13 · Claude Code

````text
para la foto del principio del report, pon algo que no sea una waifu en el suelo, que sea los characters en el suelo y con un charcho de sangre
````

**37.** 17:20 · Claude Code

````text
se ha quitado el video, ponlo e incluye al director como narrador
````

**38.** 17:23 · Claude Code

````text
change the name of seraffetin to doruk
````

**39.** 17:23 · Claude Code

````text
also reconcile the bedroom names because it has changed the visuals
````

**40.** 17:25 · Claude Code

````text
donde está el video?
````

**41.** 17:28 · Claude Code

````text
la voz de los personajes no se ha puesto como animalese
````

**42.** 17:30 · Claude Code

````text
se puede meter TODO el proyecto en GitHub??
````

**43.** 17:32 · Claude Code

````text
las letras del report salen todavía mal
````

**44.** 17:35 · Claude Code

````text
hay un mismatch de los nombres de los dormitorios con los personajes, renombralos
````

### 2026-12-10

**45.** 11:44 · Claude Code

````text
https://github.com/101PHOENIX/genai-lms-project-group4 in this repository where i have access, MSanchezN has done some changes with the documents in the directory. Please update them
````

**46.** 11:49 · Claude Code

````text
ahora quiero que hagas que el juego funcione con todo
````

**47.** 11:53 · Claude Code

````text
como obtengo las variables de entorno
````

**48.** 11:55 · Claude Code

````text
account ID: [REDACTED]
token ID: [REDACTED]

pon esto
````

**49.** 12:03 · Claude Code

````text
tarda mucho en correr, es normal?
````

**50.** 12:13 · Claude Code

````text
arregla que ponga rolled the die, que eso no está bien, es roll the dice
````

**51.** 12:15 · Claude Code

````text
[REDACTED] esta es la clave de groq
````

**52.** 12:19 · Claude Code

````text
Correct list:
- Some character images with remaining white backgound
- The turn system is very short so it does not allow to have meaningful conversations and very little time to interact. (maybe add a system that regulates it enabling more actions depending on the dice, where interactions consume more action points than speaking to somebody)
- Characters move from room to room between turns (dont move them)


 do these changes
````

**53.** 12:27 · Claude Code

````text
por otro lado, en la generación de imágenes, aparece sangre rosa y los cuerpos son como de mujeres, asignar a cada persona un género y poner la generación de imágenes acorde a esta
````

**54.** 12:42 · Claude Code

````text
en la generación de imágenes del asesinato, ponlo en el apartado de clues. Luego, quiero que cuando aparezca una torn note, que la inicial de la persona sea la de la imagen, y ponlo como condición MUY IMPORTANTE. Por otro lado, prefiero que use la generación de la imagen final, y que la pantalla de carga tenga una barra que se va cargando
````

**55.** 12:44 · Claude Code

````text
usa flux 2 klein 4b si se puede, si tarda mucho pasa
````

**56.** 12:50 · Claude Code

````text
the principal has already the white spaces and it's not transparent
````

**57.** 12:54 · Claude Code

````text
andreas hair also has that in her hair, do a tighter cleanup
````

**58.** 12:59 · Claude Code

````text
also i need that the found bodys are just one, not twice or something like that
````

**59.** 13:03 · Claude Code

````text
see the principal
````

**60.** 13:06 · Claude Code

````text
where are the corrected images?
````

**61.** 13:07 · Claude Code

````text
fix marco neutral as he is not handling the candle, also check that the candle has the same length.
````

**62.** 13:08 · Claude Code

````text
fix host_angry also
````

**63.** 13:10 · Claude Code

````text
also delete the big star in his head, do it smaller
````

**64.** 13:21 · Claude Code

````text
remake the video
````

**65.** 14:12 · Claude Code

````text
2 cosas, quiero que cambies primero de todo los personajes mergeando characters_final con las instrucciones que te he dicho: nada de cosas blancas en el pelo, fondo transparente, la estrella de marco pequeña... y que tengan mismo tamaño más o menos. Por otro lado, quiero que actualices con esos personajes la intro Y LA HAGAS ÉPICA, de manera que enganche al espectador al momento. Para ello usa la LLM que más te rente de generación de videos, tienes via libre
````

**66.** 14:14 · Claude Code

````text
also, i would like you to change the graphics and do it more visual, not the plain boxes it has already.
````

**67.** 14:26 · Claude Code

````text
already done
````

**68.** 14:39 · Claude Code

````text
can you do it with wan2.1? the repo is the following https://github.com/Wan-Video/Wan2.1.git
````

**69.** 14:42 · Claude Code

````text
then do it with an LLM of the following 

<pasted_content id="e6ca">

Wan-AI/Wan2.1-T2V-14B
Text-to-Video
•
14B
•
Updated Mar 12, 2025
•
143k
•
•
1.61k
stepfun-ai/stepvideo-t2v
Text-to-Video
•
29B
•
Updated Feb 19, 2025
•
212
•
478
ChrisColeTech/LTX-2.3-uncensored-v1.4-FP8
Text-to-Video
•
21B
•
Updated Oct 15
•
81.7k
•
387
QuantStack/Wan2.2-T2V-A14B-GGUF
Text-to-Video
•
14B
•
Updated Jul 29, 2025
•
409k
•
331
FastVideo/FastVideo-FastH3-4-step-Preview-v1-VSA-DataFree
Text-to-Video
•
35B
•
Updated Sep 5
•
34k
•
324
krea/krea-realtime-video
Text-to-Video
•
14B
•
Updated Sep 8
•
10.3k
•
315
ChrisColeTech/LTX-2.5-uncensored-v1.1-FP8
Text-to-Video
•
21B
•
Updated Oct 15
•
154k
•
304
QuantStack/Wan2.1_14B_VACE-GGUF
Text-to-Video
•
17B
•
Updated Jun 11, 2025
•
131k
•
249
city96/Wan2.1-T2V-14B-gguf
Text-to-Video
•
14B
•
Updated Feb 26, 2025
•
40.6k
•
196
city96/HunyuanVideo-gguf
Text-to-Video
•
13B
•
Updated Dec 17, 2024
•
9.51k
•
192
Lightricks/LTX-2.5-Diffusers
Text-to-Video
•
19B
•
Updated 10 days ago
•
46.4k
•
180
Wan-AI/Wan2.2-T2V-A14B-Diffusers
Text-to-Video
•
14B
•
Updated Aug 9, 2025
•
205k
•
•
164
FastVideo/FastVideo-FastH3-8-Step-V2
Text-to-Video
•
35B
•
Updated Sep 15
•
1.16k
•
145
frtertaer/LTX-2.5-uncensored-v1.1-FP8
Text-to-Video
•
21B
•
Updated Sep 15
•
7.37k
•
118
ZuluVision/MoviiGen1.1
Text-to-Video
•
14B
•
Updated Jun 18, 2025
•
3.45k
•
104
Abiray/LTX-2.5-Distilled-GGUF
Text-to-Video
•
21B
•
Updated Aug 22
•
20.8k
•
96
Skywork/SkyReels-V1-Hunyuan-T2V
Text-to-Video
•
13B
•
Updated Feb 24, 2025
•
2.63k
•
93
QuantStack/Wan2.2-S2V-14B-GGUF
Text-to-Video
•
16B
•
Updated Aug 29, 2025
•
96.5k
•
91
bullerwins/Wan2.2-T2V-A14B-GGUF
Text-to-Video
•
14B
•
Updated Jul 28, 2025
•
28.2k
•
77
Abiray/Sulphur-2-base-GGUF
Text-to-Video
•
21B
•
Updated May 30
•
10.9k
•
76
calcuis/hunyuan-gguf
Text-to-Video
•
13B
•
Updated Dec 21, 2024
•
1.37k
•
72
Lightricks/LTX-Video-0.9.7-distilled
Text-to-Video
•
13B
•
Updated Jul 8, 2025
•
3.01k
•
•
67
Wan-AI/Wan2.1-T2V-14B-Diffusers
Text-to-Video
•
14B
•
Updated Apr 4, 2025
•
127k
•
54
BestWishYsh/Helios-Distilled
Text-to-Video
•
14B
•
Updated Jul 28
•
1.37k
•
50
city96/FastHunyuan-gguf
Text-to-Video
•
13B
•
Updated Jan 8, 2025
•
2.1k
•
47
realrebelai/LTX-2.5_GGUFs
Text-to-Video
•
21B
•
Updated Aug 12
•
23.8k
•
45
Skywork/SkyReels-V2-T2V-14B-720P
Text-to-Video
•
14B
•
Updated Apr 25, 2025
•
1.31k
•
42
QuantStack/Wan2.2-Fun-A14B-Control-GGUF
Text-to-Video
•
14B
•
Updated Aug 13, 2025
•
34.3k
•
41
joeygambino/MiniMax-H3-x-Z-Image-GGUF
Text-to-Video
•
20B
•
Updated Aug 24
•
6.86k
•
41
FastVideo/FastVideo-Minimax-FastH3-Preview-v0.2
Text-to-Video
•
35B
•
Updated Aug 28
•
171
•
39
</pasted_content id="e6ca">
````

**70.** 16:41 · Claude Code

````text
make the UI better, with a font text different and the boxes with fancy shapes or something like that
````

**71.** 16:44 · Claude Code

````text
make also transitions cool for the videogame
````

**72.** 17:19 · Claude Code

````text
put some advice in the loading screen for ensuring people to do correctly their job (¿?)
````

**73.** 17:43 · Claude Code

````text
the intro is good but the scenario where took place the murdery are not the images that were generated, then redo that section as i want something good
````

**74.** 17:46 · Claude Code

````text
also put as a condition for generating images that we want full bodys, nothing that has 3 legs or something like junctions of legs and arms
````

**75.** 17:51 · Claude Code

````text
change the font style to the font of the videogame, and in the last part put the director smaller so that it is not covered by the foreground
````

**76.** 18:20 · Claude Code

````text
do some bug tests. I have noticed that if you lost your turn and you roll another time the dice you can't action the dialogue
````

**77.** 18:28 · Claude Code

````text
crea una auditoria del videojuego basandote en las guidelines genAILM practical project 26 27 prog.pdf, quiero que quede el juego lo más redondo posible
````

**78.** 18:28 · Claude Code

````text
crea para ello varios jueces que pongan notas y pegas, como si fueran un tribunal
````

**79.** 21:18 · Claude Code

````text
hay un problema, me dice que workers AI ha usado todas sus neuronas, entonces qué puedo hacer para la generación de imágenes?
````

**80.** 21:20 · Claude Code

````text
bajalo a 768 px
````

### 2026-12-11

**81.** 15:06 · Claude Code

````text
de la auditoría que hice, arregla todo lo que cuenta que pone fallos.
````

**82.** 15:13 · Claude Code

````text
changed the roles marco and seraffetin
````

**83.** 15:30 · Claude Code

````text
then everything is fixed?
````

**84.** 15:32 · Claude Code

````text
https://github.com/101PHOENIX/genai-lms-project-group4 this is the github URL, commit changes
````

**85.** 15:38 · Claude Code

````text
how do i do the commitment myself?
````

### 2026-12-14

**86.** 21:25 · Claude Code

````text
hemos metido el archivo emotional reactions preview?
````

**87.** 21:26 · Claude Code

````text
no, pero te pase un archivo con mejoras en el dial,ogue
````

**88.** 21:30 · Claude Code

````text
"C:\Users\borba\Downloads\emotional-reactions-preview.zip" here is the file
````

**89.** 21:31 · Claude Code

````text
pero no en el repo, sino en la herramienta
````

**90.** 21:32 · Claude Code

````text
es el videojuego
````

**91.** 21:39 · Claude Code

````text
tambien crea una carpeta donde incorpores todos los tokens usados en este proyectos, a modo de markdown file
````

**92.** 21:42 · Claude Code

````text
si haz comit
````

**93.** 21:47 · Claude Code

````text
no, pero no quiero los API_tokens, quiero los tokens usados durante el desarrollo del juego con Claude Code para desarrollar el mismo
````

**94.** 21:50 · Claude Code

````text
but not only put the numbers, but also the different prompts that i used to create it. i need text
````

### 2026-12-15

**95.** 11:26 · Claude Code

````text
cd genAIproject
````

**96.** 11:29 · Claude Code

````text
see the changes in the github repository https://github.com/101PHOENIX/genai-lms-project-group4 and update all the things of the videogame
````

**97.** 11:31 · Claude Code

````text
yes, push it
````

**98.** 11:33 · Claude Code

````text
[12:04, 15/12/2026] [REDACTED]: Pues, si quieres resume como puedas las parqtes que has hecho y yo resumire las mias tambien
[12:04, 15/12/2026] [REDACTED]: estoy ahora retocando algunas cosas
[12:05, 15/12/2026] [REDACTED]: que los casos que me han salido ahora estaban llenos de incongruencias y fallos
[12:08, 15/12/2026] [REDACTED]: Habria que estructurarlo:
Base de unity con placeholders.
Implementacino de los recursos (imagenes, audio, llm personalizada, generacion del caso...)
Y mejoras iterativas
[12:17, 15/12/2026] [REDACTED]: y necesitaremos un analsiis del proyecto de unity, para saber la estructura que ha seguido calude y asi



quiero que hagas lo que me ha puesto mi compañero, somos el grupo de Unity
````

**99.** 11:35 · Claude Code

````text
hay un error en los diálogos, y es que se inventa nombres y cosas así. intenta implementar bugfixes del videojuego lo antes posible, haciendolo lo mas perfecto
````

**100.** 11:54 · Claude Code

````text
quiero que siempre responda en inglés, y optimiza lo máximo esto
````

**101.** 11:59 · Claude Code

````text
sigue entonces haciendo el artefact, y pon tambien los prompts al donde los prompts que te estuve diciendo que guardaras de esta sesión
````

**102.** 12:13 · Claude Code

````text
>_ OpenAI Codex (v0.177.4)
     ~\genAIproject
• Model changed to gpt-6.3-astra xhigh

revisa bugfixes del videojuego, UI y música

Voy a revisar los cambios recientes del juego y las pruebas disponibles, con especial atención a la interfaz y la música. Si encuentro fallos reproducibles, los corregiré y comprobaré el resultado.
Las 202 pruebas de lógica pasan. He encontrado un posible solapamiento de audio durante la introducción y un archivo de Unity que conserva el nombre antiguo de la prueba de tiradas bajas. Voy a comprobar ambos en PlayMode y a revisar qué pasa al cambiar de ronda y de caso.
• Edited unity\Assets\Tests\PlayMode\GameLoopTests.cs (+50 -0)
+using MysteryGame.Audio;
+using MysteryGame.Core.Agents;
    ⋮
He localizado dos fallos concretos. Al empezar el segundo caso, el agente musical recibe la ronda y las pistas del anterior. Además, durante la intro pueden sonar voces del juego cuando termina de generarse el caso. Estoy añadiendo pruebas para reproducirlos antes de aplicar los cambios.
You approved codex to run $project = (Resolve-Path .\unity).Path ... this time
También he encontrado instrucciones antiguas que aún dicen al anfitrión que sacar un 1 hace perder el turno. Las actualizaré para que coincidan con los 2 puntos de acción que ya concede el juego. En la interfaz revisaré que una habilidad marcada en una ronda no bloquee la siguiente.

no, pero quiero que dejes que cuando tirey saque un 1 pierda turno

You approved codex to run $project = (Resolve-Path .\unity).Path ... this time
You approved codex to run if (!(Test-Path -LiteralPath 'unity/Assets/StreamingAssets/image_config.json.... this time
He restaurado la regla de sacar un 1 significa perder el turno.

- Dados: 0 puntos de acción y paso a la siguiente ronda. Si es la séptima, toca juicio.
- UI: aviso de turno perdido, reactivación correcta de los controles y limpieza de habilidades entre rondas.
- Música: corregidos los solapamientos durante la intro, las transiciones bruscas y el arrastre de información del caso anterior.

Verificación: 202 pruebas de lógica y 13 de Unity PlayMode superadas, sin fallos.

La comprobación del audio ha sido técnica, sin escucha manual. Los cambios están guardados localmente, sin commit.



este fue mi chat con codex, para que lo registres. Quiero que hagas pull a github y que actualices el resumen
````

**103.** 12:15 · Claude Code

````text
yes
````

**104.** 12:15 · Claude Code

````text
yes
````

**105.** 12:19 · Claude Code

````text
pero en el iteration log no estan TODOS los prompts usados para este proyeco
````

**106.** 12:22 · Claude Code

````text
incluyelos porfa
````

**107.** OpenAI Codex

````text
revisa bugfixes del videojuego, UI y música
````

**108.** OpenAI Codex

````text
no, pero quiero que dejes que cuando tirey saque un 1 pierda turno
````

<!-- prompts:end -->
