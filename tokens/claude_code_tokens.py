"""Claude Code tokens used to develop the game, and the prompts that drove it, as one markdown report.

usage: python tokens/claude_code_tokens.py [transcripts_dir] [out.md]

Reads the local Claude Code session transcripts (~/.claude/projects/C--Users-borba-genAIproject/). Token counts come
from each model call's usage; the prompts are the messages the developer typed. Left out: background-task
notifications, automatic context summaries and command output (not typed by anyone). Secrets pasted into a prompt
(API keys, tokens, account ids, e-mail addresses) are replaced by [REDACTED] before anything is written.
"""
import glob
import json
import os
import re
import sys
from collections import defaultdict
from datetime import datetime, timezone

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser(os.path.join("~", ".claude", "projects", "C--Users-borba-genAIproject"))
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "tokens", "CLAUDE_CODE_TOKENS.md")

FIELDS = ("in", "cw", "cr", "out")

SECRETS = [
    r"hf_[A-Za-z0-9]{20,}",                 # Hugging Face
    r"gsk_[A-Za-z0-9]{20,}",                # Groq
    r"cfut_[A-Za-z0-9_\-]{10,}",            # Cloudflare user token
    r"AIza[0-9A-Za-z_\-]{30,}",             # Google / Gemini
    r"sk-[A-Za-z0-9_\-]{20,}",              # OpenAI-style
    r"\b[0-9a-f]{32}\b",                    # Cloudflare account id and other 32-hex ids
    r"[\w.+-]+@[\w-]+\.[\w.-]+",            # e-mail addresses
    r"\+\d{1,3}[\s-]?\d{2,4}(?:[\s-]?\d{2,4}){2,4}",  # phone numbers (pasted chat messages)
    r"(?i)(token|api[_ ]?key|secret|password)(\s*(id)?\s*[:=]\s*)\S{8,}",
]


def redact(text):
    for p in SECRETS:
        text = re.sub(p, lambda m: (m.group(1) + m.group(2) + "[REDACTED]") if m.re.groups >= 2 else "[REDACTED]", text)
    return text


def prompt_text(d):
    """The developer's own words in a user line, or None if the line is not a typed prompt."""
    a = d.get("attachment") if d.get("type") == "attachment" else None
    if isinstance(a, dict) and a.get("type") == "queued_command" and (a.get("origin") or {}).get("kind") == "human":
        return (a.get("prompt") or "").strip() or None   # typed while Claude was working, delivered mid-turn
    if d.get("type") != "user" or d.get("isMeta") or d.get("isSidechain") or d.get("isCompactSummary"):
        return None
    c = (d.get("message") or {}).get("content")
    if isinstance(c, list):
        if any(isinstance(b, dict) and b.get("type") == "tool_result" for b in c):
            return None
        c = "\n".join(b.get("text", "") for b in c if isinstance(b, dict) and b.get("type") == "text")
    t = (c or "").strip()
    if not t or t.startswith(("<task-notification>", "<local-command-stdout>", "<local-command-stderr>",
                              "This session is being continued from a previous conversation", "[Request interrupted")):
        return None
    m = re.search(r"<command-name>(.*?)</command-name>", t, re.S)
    if m:
        args = re.search(r"<command-args>(.*?)</command-args>", t, re.S)
        return (m.group(1).strip() + " " + (args.group(1).strip() if args else "")).strip()
    t = re.sub(r"</?pasted_content[^>]*>", "", t)
    return t.strip() or None


# ------------------------------------------------------------------ read every transcript

calls = {}        # message id -> usage record (streamed messages repeat their usage: last line wins)
prompts = []      # {session, ts, text, uuid}
for path in glob.glob(os.path.join(src, "**", "*.jsonl"), recursive=True):
    sub = os.sep + "subagents" + os.sep in path
    with open(path, encoding="utf-8") as f:
        for line in f:
            try:
                d = json.loads(line)
            except json.JSONDecodeError:
                continue
            sid = d.get("sessionId") or os.path.basename(path).split(".")[0]
            if not sub:
                t = prompt_text(d)
                if t is not None:
                    prompts.append({"session": sid, "ts": d.get("timestamp") or "", "text": redact(t), "uuid": d.get("uuid")})
            if d.get("type") != "assistant":
                continue
            m = d.get("message") or {}
            u = m.get("usage")
            if not u or m.get("model") in (None, "<synthetic>"):
                continue
            calls[m.get("id") or d.get("uuid")] = {
                "session": sid, "ts": d.get("timestamp") or "", "model": m.get("model"), "sub": sub or bool(d.get("isSidechain")),
                "in": u.get("input_tokens") or 0, "cw": u.get("cache_creation_input_tokens") or 0,
                "cr": u.get("cache_read_input_tokens") or 0, "out": u.get("output_tokens") or 0,
            }

# A resumed session copies its earlier prompts: keep each prompt once.
seen, unique = set(), []
for p in sorted(prompts, key=lambda p: p["ts"]):
    k = p["uuid"] or (p["session"], p["ts"], p["text"])
    if k not in seen:
        seen.add(k)
        unique.append(p)
prompts = unique
recs = sorted(calls.values(), key=lambda r: r["ts"])


def agg(records):
    a = defaultdict(int)
    for r in records:
        a["calls"] += 1
        for k in FIELDS:
            a[k] += r[k]
    a["total"] = sum(a[k] for k in FIELDS)
    return a


# Tokens per prompt: the main-session calls from that prompt until the developer's next prompt in the same session.
by_session_prompts = defaultdict(list)
for p in prompts:
    by_session_prompts[p["session"]].append(p)
main_calls = defaultdict(list)
for r in recs:
    if not r["sub"]:
        main_calls[r["session"]].append(r)
for sid, ps in by_session_prompts.items():
    ps.sort(key=lambda p: p["ts"])
    for i, p in enumerate(ps):
        end = ps[i + 1]["ts"] if i + 1 < len(ps) else "9999"
        p["usage"] = agg([r for r in main_calls[sid] if p["ts"] <= r["ts"] < end])


def n(x):
    return f"{x:,}"


def row(label, a, extra=()):
    return "| " + " | ".join([label, *extra, n(a["calls"]), n(a["in"]), n(a["cw"]), n(a["cr"]), n(a["out"]), n(a["total"])]) + " |"


HEAD = "| Calls | Input | Cache write | Cache read | Output | Total |"
SEP = "| ---: | ---: | ---: | ---: | ---: | ---: |"
day = lambda ts: ts[:10]
tot = agg(recs)
by_session = defaultdict(list)
for r in recs:
    by_session[r["session"]].append(r)
sessions = sorted(set(by_session) | set(by_session_prompts),
                  key=lambda s: min([r["ts"] for r in by_session.get(s, [])] + [p["ts"] for p in by_session_prompts.get(s, [])] or ["9999"]))

L = []
L += ["# Claude Code tokens and prompts used to develop the game", "",
      "How the game was built with Claude Code (the AI coding assistant): every prompt the developer wrote, in order, and",
      "the tokens each one cost. Taken from the local session transcripts in `~/.claude/projects/C--Users-borba-genAIproject/`.",
      f"Period: {day(recs[0]['ts'])} to {day(recs[-1]['ts'])}. Generated on {datetime.now(timezone.utc):%Y-%m-%d %H:%M} UTC;",
      "the session that wrote this file was still running, so its last calls are not counted.", "",
      "These are the tokens spent *developing* the game. The tokens the game spends at play time (Groq, Ollama, Cloudflare)",
      "are not included.", "",
      "Secrets pasted into prompts (API keys, tokens, account ids, e-mail addresses) are shown as `[REDACTED]`.", "",
      "## Totals", "",
      f"- **{n(tot['total'])} tokens** in **{n(tot['calls'])} model calls**, **{len(prompts)} prompts**, **{len(sessions)} sessions**.",
      f"- Output (code, text and reasoning written by the model): **{n(tot['out'])}**.",
      f"- New input: {n(tot['in'])}; written to the prompt cache: {n(tot['cw'])}; read back from the cache: {n(tot['cr'])}.",
      f"- {tot['cr'] / tot['total'] * 100:.1f}% of all tokens are cache reads: each call re-reads the conversation so far, which the",
      "  cache makes much cheaper than new input.", "",
      "Columns: **Input** = new, uncached input; **Cache write** = input stored in the prompt cache; **Cache read** = input",
      "served from the cache; **Output** = tokens the model generated (thinking included); **Total** = the four added up.", ""]

L += ["## By model", "", "| Model " + HEAD, "| --- " + SEP]
by_model = defaultdict(list)
for r in recs:
    by_model[r["model"]].append(r)
for mdl, rs in sorted(by_model.items(), key=lambda kv: -agg(kv[1])["total"]):
    L.append(row(f"`{mdl}`", agg(rs)))
L += ["", "## Main sessions and subagents", "", "| Who " + HEAD, "| --- " + SEP,
      row("Main sessions", agg([r for r in recs if not r["sub"]])),
      row("Subagents", agg([r for r in recs if r["sub"]])), ""]

L += ["## By day", "", "| Day " + HEAD, "| --- " + SEP]
by_day = defaultdict(list)
for r in recs:
    by_day[day(r["ts"])].append(r)
for d in sorted(by_day):
    L.append(row(d, agg(by_day[d])))
L += [row("**Total**", tot), ""]

L += ["## By session", "", "| Session | First call | Last call | Prompts " + HEAD, "| --- | --- | --- | ---: " + SEP]
for sid in sessions:
    rs = by_session.get(sid, [])
    if not rs:
        continue
    L.append(row(f"[`{sid[:8]}`](#session-{sid[:8]})", agg(rs),
                 (rs[0]["ts"][:16].replace("T", " "), rs[-1]["ts"][:16].replace("T", " "), str(len(by_session_prompts.get(sid, []))))))
L.append("")

L += ["## Prompts", "",
      "Every prompt in the order it was written. *Tokens* = what the main session spent answering it, until the next prompt",
      "(subagents are counted only in the session totals). Times are UTC.", ""]
for sid in sessions:
    ps = by_session_prompts.get(sid, [])
    if not ps:
        continue
    s = agg(by_session.get(sid, []))
    L += [f"### Session {sid[:8]}", "", f"{ps[0]['ts'][:10]} · {len(ps)} prompts · {n(s['total'])} tokens ({n(s['out'])} output)", ""]
    for i, p in enumerate(ps, 1):
        u = p["usage"]
        L.append(f"**{i}.** {p['ts'][11:16]} · {n(u['total'])} tokens, {n(u['out'])} output, {u['calls']} calls")
        L += ["", "````text", p["text"], "````", ""]

L.append("To refresh this file, run `python tokens/claude_code_tokens.py`.")

os.makedirs(os.path.dirname(out), exist_ok=True)
with open(out, "w", encoding="utf-8") as f:
    f.write("\n".join(L) + "\n")
print(f"{len(recs)} calls, {len(prompts)} prompts, {len(sessions)} sessions, {tot['total']:,} tokens")


# ------------------------------------------------------------------ every prompt, in ITERATION_LOG.md

def codex_prompts():
    """Prompts recorded by hand in tokens/CODEX_PROMPTS.md: '## Session <date>' headings, then ````text blocks."""
    path = os.path.join(ROOT, "tokens", "CODEX_PROMPTS.md")
    if not os.path.exists(path):
        return []
    found, date = [], ""
    for part in re.split(r"(?m)^(## Session \d{4}-\d{2}-\d{2}.*)$", open(path, encoding="utf-8").read()):
        m = re.match(r"## Session (\d{4}-\d{2}-\d{2})", part)
        if m:
            date = m.group(1)
            continue
        for text in re.findall(r"````text\n(.*?)\n````", part, re.S):
            found.append({"ts": date, "time": "", "tool": "OpenAI Codex", "text": redact(text.strip())})
    return found


everything = [{"ts": p["ts"], "time": p["ts"][11:16], "tool": "Claude Code", "text": p["text"]} for p in prompts] + codex_prompts()
everything.sort(key=lambda p: (p["ts"][:10], p["time"] or "99:99"))   # Codex has no time: last of its day
START, END = "<!-- prompts:start -->", "<!-- prompts:end -->"
P = [START, "## Development prompts", "",
     f"Every prompt typed to an AI coding assistant to build the game, in order: "
     f"{sum(p['tool'] == 'Claude Code' for p in everything)} with Claude Code and "
     f"{sum(p['tool'] == 'OpenAI Codex' for p in everything)} with OpenAI Codex. Times are UTC (Codex sessions have only a date). "
     "Tokens per Claude Code prompt: `tokens/CLAUDE_CODE_TOKENS.md`; what each Codex prompt changed: `tokens/CODEX_PROMPTS.md`. "
     "Secrets and phone numbers are shown as `[REDACTED]`. Generated by `python tokens/claude_code_tokens.py`: do not edit by hand.", ""]
current = None
for i, p in enumerate(everything, 1):
    if p["ts"][:10] != current:
        current = p["ts"][:10]
        P += [f"### {current}", ""]
    P += [f"**{i}.** {(p['time'] + ' · ') if p['time'] else ''}{p['tool']}", "", "````text", p["text"], "````", ""]
P.append(END)
log_path = os.path.join(ROOT, "ITERATION_LOG.md")
log = open(log_path, encoding="utf-8").read()
block = "\n".join(P)
if START in log and END in log:
    log = log[:log.index(START)] + block + log[log.index(END) + len(END):]
else:
    log = log.rstrip("\n") + "\n\n" + block + "\n"
with open(log_path, "w", encoding="utf-8", newline="") as f:
    f.write(log)
print(f"ITERATION_LOG.md: {len(everything)} prompts")
