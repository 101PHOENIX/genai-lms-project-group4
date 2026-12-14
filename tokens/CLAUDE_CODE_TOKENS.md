# Claude Code tokens used to develop the game

Tokens spent by Claude Code (the AI coding assistant) while building this project, summed from the local
session transcripts in `~/.claude/projects/C--Users-borba-genAIproject/` (every main session and its subagents).
Period: 2026-11-23 to 2026-12-14. Generated on 2026-12-14 21:48 UTC; the session that
wrote this file is still running, so its last calls are not included.

This is the assistant used to *develop* the game. The tokens the game itself spends at play time (Groq, Ollama,
Cloudflare) are not here.

## Totals

- **241,183,905 tokens** in **1,209 model calls** over **9 sessions**.
- Output (code, text and reasoning written by the model): **1,204,316**.
- New input: 2,630; input written to the prompt cache: 3,629,845; input read back from the cache: 236,347,114.
- 98.0% of all tokens are cache reads: each call re-reads the conversation so far, which the cache makes
  much cheaper than new input.

Columns: **Input** = new, uncached input; **Cache write** = input stored in the prompt cache; **Cache read** = input
served from the cache; **Output** = tokens the model generated (thinking included); **Total** = the four added up.

## By model

| Model | Calls | Input | Cache write | Cache read | Output | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `claude-opus-5-5` | 1,207 | 2,626 | 3,612,221 | 236,343,206 | 1,202,129 | 241,160,182 |
| `claude-haiku-5-5` | 2 | 4 | 17,624 | 3,908 | 2,187 | 23,723 |

## Main sessions and subagents

| Who | Calls | Input | Cache write | Cache read | Output | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Main sessions | 1,161 | 2,534 | 3,304,554 | 232,962,445 | 1,178,366 | 237,447,899 |
| Subagents | 48 | 96 | 325,291 | 3,384,669 | 25,950 | 3,736,006 |

## By day

| Day | Calls | Input | Cache write | Cache read | Output | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 2026-11-23 | 48 | 100 | 133,928 | 5,968,494 | 52,237 | 6,154,759 |
| 2026-11-25 | 154 | 326 | 454,419 | 23,440,413 | 210,782 | 24,105,940 |
| 2026-11-26 | 87 | 186 | 309,524 | 20,904,465 | 144,835 | 21,359,010 |
| 2026-12-02 | 287 | 624 | 784,778 | 66,646,016 | 320,942 | 67,752,360 |
| 2026-12-10 | 438 | 968 | 1,483,511 | 84,099,467 | 329,358 | 85,913,304 |
| 2026-12-11 | 132 | 286 | 274,821 | 26,351,825 | 85,639 | 26,712,571 |
| 2026-12-14 | 63 | 140 | 188,864 | 8,936,434 | 60,523 | 9,185,961 |
| **Total** | 1,209 | 2,630 | 3,629,845 | 236,347,114 | 1,204,316 | 241,183,905 |

## By session

| Session | First call | Last call | Calls | Input | Cache write | Cache read | Output | Total |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `a7450236` | 2026-11-23 18:58 | 2026-11-23 20:07 | 48 | 100 | 133,928 | 5,968,494 | 52,237 | 6,154,759 |
| `5c1eb357` | 2026-11-25 11:55 | 2026-11-25 12:32 | 38 | 80 | 125,231 | 4,095,153 | 58,884 | 4,279,348 |
| `b5baa200` | 2026-11-25 12:40 | 2026-11-25 12:45 | 23 | 46 | 99,416 | 2,191,121 | 23,811 | 2,314,394 |
| `ec9f2019` | 2026-11-25 16:26 | 2026-11-25 17:40 | 93 | 200 | 229,772 | 17,154,139 | 128,087 | 17,512,198 |
| `76aaaab1` | 2026-11-26 17:24 | 2026-11-26 17:52 | 87 | 186 | 309,524 | 20,904,465 | 144,835 | 21,359,010 |
| `a7141d91` | 2026-12-02 15:22 | 2026-12-02 17:36 | 287 | 624 | 784,778 | 66,646,016 | 320,942 | 67,752,360 |
| `b5b6dbb2` | 2026-12-10 11:44 | 2026-12-10 21:20 | 438 | 968 | 1,483,511 | 84,099,467 | 329,358 | 85,913,304 |
| `cd1af530` | 2026-12-11 15:06 | 2026-12-11 15:38 | 132 | 286 | 274,821 | 26,351,825 | 85,639 | 26,712,571 |
| `e20ea188` | 2026-12-14 21:25 | 2026-12-14 21:48 | 63 | 140 | 188,864 | 8,936,434 | 60,523 | 9,185,961 |

Times are UTC. To refresh this file, run `python tokens/claude_code_tokens.py`; it only reads token counts, never the conversation text.
