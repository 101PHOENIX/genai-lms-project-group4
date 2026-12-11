# Style references for generated images

The main style is fixed by the brief (Team 2): **2.5D stylized anime visual novel, bold black ink outlines, sharp cel shading
with subtle halftone dots, vibrant high-contrast colors**. Everything below is a *secondary* influence that is blended in.

## Rules
- References inspire generic traits only. Prompts never contain another game's name, characters, logos or UI, and
  never ask to imitate it (brief §1: names, school and Host are 100% original; image filters also reject brand names).
- Write each reference as plain visual traits, so it can be switched on and off in one place.

## Image model

Live images ask Pollinations for **FLUX.2 klein 4B** (`black-forest-labs/flux.2-klein-4b`, `model: "klein"` in `image_config.json`). It needs a Pollinations API key
(Inspector field or env `POLLINATIONS_API_KEY`); without one the game uses the free default model (`sana`, lower quality, watermark).

## References

| Reference | Added | What we take from it (generic traits) | Where it is used |
| --- | --- | --- | --- |
| [Space Savory (Steam)](https://store.steampowered.com/app/3760770/Space_Savory/) | 2026-12-02 | Store tags: *2D, Hand-drawn, Retro, Dark Humor, Funny*. Use: a hand-drawn 2D illustration feel, a slightly retro grainy texture, and playful darkly humorous details in the props (fits the Host's tone). **Not used:** its sci-fi diner setting, aliens and characters. | `LiveImageQueue.referenceStyle` (crime scene + key clue images), toggle `useReferenceStyle` in the Inspector |

The store page shows no screenshot text, so these traits come from the tags and the description only.
Team 2: check the screenshots on the page and tune `referenceStyle` if the look differs (palette, line weight).
Record each change in `data/gamemaster_narrative/ITERATION_LOG.md` together with the image KPI (`tools/benchmark_images.py`).
