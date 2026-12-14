"""Aggregate Claude Code token usage from local transcripts into a markdown report.

usage: python tokens/claude_code_tokens.py [transcripts_dir] [out.md]
"""
import glob
import json
import os
import sys
from collections import defaultdict
from datetime import datetime, timezone

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser(os.path.join("~", ".claude", "projects", "C--Users-borba-genAIproject"))
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "tokens", "CLAUDE_CODE_TOKENS.md")

msgs = {}  # message id -> record (last line wins: streamed messages repeat their usage)
for path in glob.glob(os.path.join(src, "**", "*.jsonl"), recursive=True):
    sub = os.sep + "subagents" + os.sep in path
    with open(path, encoding="utf-8") as f:
        for line in f:
            try:
                d = json.loads(line)
            except json.JSONDecodeError:
                continue
            if d.get("type") != "assistant":
                continue
            m = d.get("message") or {}
            u = m.get("usage")
            if not u or m.get("model") in (None, "<synthetic>"):
                continue
            key = m.get("id") or d.get("uuid")
            msgs[key] = {
                "session": d.get("sessionId") or os.path.basename(path).split(".")[0],
                "ts": d.get("timestamp"),
                "model": m.get("model"),
                "sub": sub or bool(d.get("isSidechain")),
                "in": u.get("input_tokens") or 0,
                "cw": u.get("cache_creation_input_tokens") or 0,
                "cr": u.get("cache_read_input_tokens") or 0,
                "out": u.get("output_tokens") or 0,
            }

FIELDS = ("in", "cw", "cr", "out")


def agg(records):
    a = defaultdict(int)
    for r in records:
        a["calls"] += 1
        for k in FIELDS:
            a[k] += r[k]
    a["total"] = sum(a[k] for k in FIELDS)
    return a


def n(x):
    return f"{x:,}"


def row(label, a, extra=()):
    return "| " + " | ".join([label, *extra, n(a["calls"]), n(a["in"]), n(a["cw"]), n(a["cr"]), n(a["out"]), n(a["total"])]) + " |"


HEAD = "| Calls | Input | Cache write | Cache read | Output | Total |"
SEP = "| ---: | ---: | ---: | ---: | ---: | ---: |"

recs = sorted(msgs.values(), key=lambda r: r["ts"] or "")
tot = agg(recs)
day = lambda r: (r["ts"] or "")[:10]

by_session = defaultdict(list)
for r in recs:
    by_session[r["session"]].append(r)

L = []
L.append("# Claude Code tokens used to develop the game")
L.append("")
L.append("Tokens spent by Claude Code (the AI coding assistant) while building this project, summed from the local")
L.append("session transcripts in `~/.claude/projects/C--Users-borba-genAIproject/` (every main session and its subagents).")
L.append(f"Period: {day(recs[0])} to {day(recs[-1])}. Generated on {datetime.now(timezone.utc):%Y-%m-%d %H:%M} UTC; the session that")
L.append("wrote this file is still running, so its last calls are not included.")
L.append("")
L.append("This is the assistant used to *develop* the game. The tokens the game itself spends at play time (Groq, Ollama,")
L.append("Cloudflare) are not here.")
L.append("")
L.append("## Totals")
L.append("")
L.append(f"- **{n(tot['total'])} tokens** in **{n(tot['calls'])} model calls** over **{len(by_session)} sessions**.")
L.append(f"- Output (code, text and reasoning written by the model): **{n(tot['out'])}**.")
L.append(f"- New input: {n(tot['in'])}; input written to the prompt cache: {n(tot['cw'])}; input read back from the cache: {n(tot['cr'])}.")
share = tot["cr"] / tot["total"] * 100 if tot["total"] else 0
L.append(f"- {share:.1f}% of all tokens are cache reads: each call re-reads the conversation so far, which the cache makes")
L.append("  much cheaper than new input.")
L.append("")
L.append("Columns: **Input** = new, uncached input; **Cache write** = input stored in the prompt cache; **Cache read** = input")
L.append("served from the cache; **Output** = tokens the model generated (thinking included); **Total** = the four added up.")
L.append("")

L.append("## By model")
L.append("")
L.append("| Model " + HEAD)
L.append("| --- " + SEP)
by_model = defaultdict(list)
for r in recs:
    by_model[r["model"]].append(r)
for mdl, rs in sorted(by_model.items(), key=lambda kv: -agg(kv[1])["total"]):
    L.append(row(f"`{mdl}`", agg(rs)))
L.append("")

L.append("## Main sessions and subagents")
L.append("")
L.append("| Who " + HEAD)
L.append("| --- " + SEP)
L.append(row("Main sessions", agg([r for r in recs if not r["sub"]])))
L.append(row("Subagents", agg([r for r in recs if r["sub"]])))
L.append("")

L.append("## By day")
L.append("")
L.append("| Day " + HEAD)
L.append("| --- " + SEP)
by_day = defaultdict(list)
for r in recs:
    by_day[day(r)].append(r)
for d in sorted(by_day):
    L.append(row(d, agg(by_day[d])))
L.append(row("**Total**", tot))
L.append("")

L.append("## By session")
L.append("")
L.append("| Session | First call | Last call " + HEAD)
L.append("| --- | --- | --- " + SEP)
for sid, rs in sorted(by_session.items(), key=lambda kv: kv[1][0]["ts"] or ""):
    first = (rs[0]["ts"] or "")[:16].replace("T", " ")
    last = (rs[-1]["ts"] or "")[:16].replace("T", " ")
    L.append(row(f"`{sid[:8]}`", agg(rs), (first, last)))
L.append("")
L.append("Times are UTC. To refresh this file, run `python tokens/claude_code_tokens.py`; it only reads token counts, never the conversation text.")

os.makedirs(os.path.dirname(out), exist_ok=True)
with open(out, "w", encoding="utf-8") as f:
    f.write("\n".join(L) + "\n")
print(f"{len(recs)} calls, {len(by_session)} sessions, {tot['total']:,} tokens")
