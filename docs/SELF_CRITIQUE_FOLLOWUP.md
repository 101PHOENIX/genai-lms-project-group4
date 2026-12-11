# Jury self-critique (25 Nov): what we did with each point

Annex for the Moodle PDF. The source is `docs/self_critique_jury.pdf`, four jurors with High,
Medium and Low objections. Status as of 11 Dec 2026: **Done** (fixed, with evidence),
**Partly** (reduced, still visible) or **Open** (not addressed).

| Juror | Objection | Priority | Status | What changed · evidence |
| --- | --- | --- | --- | --- |
| 1 Game design | Luck decides more than deduction | High | Partly | Action points instead of one action per roll: a roll of 2–6 gives 3–8 AP; talking costs 1, inspecting 2 and a skill 3 (`DiceRules.cs`). A 1 still wastes the round |
| 1 | No climax | High | Done | The Host agent writes a class-trial debate before the vote (P-009, `host_system_prompt.md`) |
| 1 | A wrong vote is total defeat | High | Open | A wrong vote still ends the run |
| 1 | Asking for an NPC's skill is almost impossible | Medium | Partly | Needs a roll of 4+ and trust > 0. Since 11 Dec the skill owner waits in the room of the clue their skill opens (`Whereabouts.SkillOwnersAtClues`) |
| 1 | How does Unity know the text uses a skill? | Medium | Done | Explicit "use my skill" and "ask for their skill" toggles (`uses_own_skill`, `asks_npc_skill`) |
| 1 | Movement is undefined | Medium | Done | Moving is free; NPCs stay in one room for the whole case, shown on the map |
| 2 Narrative | Nobody checks that the case is solvable | High | Done | `audit_case.py` solver; the validator requires ≥ 2 key clues pointing at the culprit and repairs or regenerates the case (`CaseValidator.cs`) |
| 2 | No thread between cases, no final twist | High | Done | Plot agent: one arc per playthrough, a thread per case, a final twist and an ending (P-008) |
| 2 | Sample case too easy | Medium | Partly | Master System Prompt v3 adds the DANGAN PROMPT rules: no obvious clues, at least 3 clues needed, skill-locked clues |
| 2 | NPC lies with negative trust can break the case | Medium | Done | NPCs only reveal what the engine allows (`ClueAccess`); lies come from the case file's `is_lying` and `secret` |
| 2 | Suicide is hard to write | Medium | Partly | Its own validator rules (killer and accomplice must be empty); its quality is not measured separately |
| 2 | The accomplice goes unpunished | Medium | Open | Only the killer is punished, as the brief says |
| 3 AI systems | The generator does not work (logic 0/5) | High | See P-013 | Generator and validator were rewritten in C#, with repair and retry; new measurement in `PROMPT_LOG.md` P-013 |
| 3 | The dialogue LLM does not exist | High | Done | Dialogue agent (P-007); prompt-injection results in P-014 |
| 3 | Unity trusts whatever the LLM says | High | Done | The engine filters clue ids, clamps trust and replaces leaking replies (`Sanitize`, `Leaks`) |
| 3 | Images do not arrive in time | Medium | Done | Cloudflare FLUX.2 klein 4B, p50 5.3 s (P-006). Room art shows after at most 10 s and the real image swaps in later |
| 3 | API keys inside the client | Medium | Done | Keys come from environment variables; `llm_config.json` and `image_config.json` are git-ignored |
| 3 | No text fallback | Medium | Done | Every agent has an offline version; the game runs with no keys |
| 4 Art, audio, UX | Almost nothing is produced | High | Done | 10 characters × 4 expressions, every room and dorm, the Host, 7 music loops, 8 SFX, an intro trailer |
| 4 | The image pipeline cannot be consistent | High | Partly | Static art for everything that must match (cast, rooms); live images only for clues and the crime scene, with a fixed style prefix |
| 4 | Style lives in two places | Medium | Open | Not reviewed |
| 4 | Too many systems on screen | Medium | Open | Not reviewed with players |
| 4 | Audio by phase, not by tension | Medium | Done | Music agent picks the loop from rounds left, clues found and hostility (P-010) |

Low-priority points (trust farming, a single difficulty, the lexical word filter, accessibility,
only 4 expressions) are still open. Exception: a fifth "surprised" expression now reuses the
"nervous" art.
