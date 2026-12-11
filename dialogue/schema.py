"""
The contract between the dialogue agent (NPCs and narrator) and the game, as the game uses it.

Mirrors `unity/Assets/Scripts/Core/Services.cs` (ActionResult) and the "Return" section of
`narrative/action_system_prompt.md`. The C# side is authoritative; keep the three in step.

Design rule: **the LLM proposes, the game decides.** The model returns a suggestion; the engine
(`LlmGameMaster.Sanitize`) keeps only the clue ids the rules allow for this action (`ClueAccess`),
at most 2, clamps `trust_change` to -1..+1, maps an unknown expression to "neutral" and replaces
any reply that names the culprit or has the killer confess (`Leaks`).

Usage (tools / tests):  NPCReply.model_validate_json(text)      Requires: pydantic >= 2
"""

from typing import List, Literal

from pydantic import BaseModel, Field

Expression = Literal["neutral", "angry", "sad", "nervous", "surprised"]  # sprite to show; "surprised" uses "nervous" art


class NPCReply(BaseModel):
    """One answer to one player action (talk to an NPC or inspect a room)."""

    speaker: str = Field(description='NPC id for "talk", "narrator" for "inspect". The engine overwrites it.')
    reply: str = Field(description="What the player reads, in the player's language. In character; never names the culprit.")
    trust_change: int = Field(default=0, ge=-1, le=1, description="-1, 0 or +1. Always 0 for inspect.")
    revealed_clues: List[str] = Field(
        default_factory=list, max_length=2,
        description="Ids from the request's `revealable` list only (k*, m*, f*). Anything else is dropped by the engine.")
    expression: Expression = Field(default="neutral", description="Sprite for the NPC's line.")


class ActionRequest(BaseModel):
    """What the dialogue agent receives (Core/Llm/Prompts.Action). Never the whole case file."""

    action: Literal["inspect", "talk"]
    dice_tier: Literal["Basic", "Targeted", "Master"]
    player_text: str
    revealable: list = Field(description="The only clues this action may reveal, chosen by the engine's rules.")
    locked_here: list = Field(default_factory=list, description="Clues here that need a Special Skill nobody used.")
    npc: dict | None = Field(default=None, description="talk only: role, alibi, is_lying, secret, trust (-2..+2).")
