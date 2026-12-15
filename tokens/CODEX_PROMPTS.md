# OpenAI Codex prompts used to develop the game

Part of the work was done with OpenAI Codex (CLI v0.177.4) instead of Claude Code. Codex keeps no
transcript in this repository, so its sessions are recorded here by hand from the developer's chat.
The Claude Code sessions are in `CLAUDE_CODE_TOKENS.md` (generated); token counts for Codex were
not available, so only the prompts and what came out of them are listed.

## Session 2026-12-15

Model: `gpt-6.3-astra` (reasoning effort xhigh). Working folder: `~\genAIproject`.

**1.** The review:

````text
revisa bugfixes del videojuego, UI y música
````

Codex ran the 202 .NET tests (all passed), then found and fixed:

- **Music:** voices and music changes could play over the intro video when the case finished
  generating. They are now held back and a music choice that arrives meanwhile is applied when the
  video ends. Crossfades no longer cut abruptly when tracks change quickly.
- **Music agent:** at the start of the second case it received the previous case's round and clues.
- **UI:** a skill selected in one round no longer blocks the next; controls come back after a lost turn.
- **Tests:** PlayMode tests reproducing the intro-audio problem; `LowRollUiTests.cs.meta` renamed
  to match the test file.

It also proposed updating the Host prompt, which still said a 1 loses the turn, to match the
"every roll gives at least 2 action points" rule in force since that morning.

**2.** The developer kept the old rule instead:

````text
no, pero quiero que dejes que cuando tirey saque un 1 pierda turno
````

Codex restored it: a 1 gives 0 action points and ends the round (on round 7 the trial starts), in
`DiceRules.cs`, `CaseSession.cs`, `tools/audit_case.py` and the docs, with a lost-turn notice in the UI.

Result reported by Codex: 202 .NET tests and 13 Unity PlayMode tests pass. The audio was checked
by the tests, not by listening. Committed by Claude Code as `be00c37` after re-running the .NET tests.
