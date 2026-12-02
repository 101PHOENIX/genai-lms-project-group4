"""Compare Cloudflare Workers AI image models for live object images: success, latency, style.

Every prompt goes to every model, interleaved, with the same style prefix as
benchmark_images.py. Writes images, summary.json and index.html (a side-by-side sheet)
to baselines/<date>-images-cloudflare/.

Usage:
  CLOUDFLARE_ACCOUNT_ID=... CLOUDFLARE_API_TOKEN=... python tools/benchmark_cf_images.py
  python tools/benchmark_cf_images.py --models flux-2-klein-4b flux-1-schnell --repeat 3
Standard library only.
"""
from __future__ import annotations

import argparse
import base64
import html
import json
import os
import statistics
import sys
import time
import urllib.error
import urllib.request
import uuid
from datetime import datetime
from pathlib import Path

from benchmark_images import STYLE, SUFFIX

ROOT = Path(__file__).resolve().parent.parent
API = "https://api.cloudflare.com/client/v4/accounts/{account}/ai/run/@cf/black-forest-labs/{model}"

MODELS = {
    "flux-2-klein-4b": "multipart",
    "flux-2-klein-9b": "multipart",
    "flux-1-schnell": "json",
}
ESTIMATED_NEURONS_PER_IMAGE = {
    "flux-2-klein-4b": 26.05,
    "flux-2-klein-9b": 1363.64,
    "flux-1-schnell": 4 * 9.60 + 4 * 4.80,
}
OBJECTS = [
    "a red emergency button on a metal wall panel",
    "a brass dormitory key with a numbered paper tag",
    "a shattered glass vial with drops of neon pink liquid",
    "a smartphone with a cracked screen lying on tiles",
    "a torn handwritten note folded in half",
]


def encode_multipart(fields: dict[str, str]) -> tuple[bytes, str]:
    boundary = uuid.uuid4().hex
    parts = [
        f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n'
        for name, value in fields.items()
    ]
    body = ("".join(parts) + f"--{boundary}--\r\n").encode("utf-8")
    return body, f"multipart/form-data; boundary={boundary}"


def build_request(model: str, prompt: str, size: int, seed: int, account: str, token: str) -> urllib.request.Request:
    if MODELS[model] == "multipart":
        body, ctype = encode_multipart({"prompt": prompt, "width": str(size), "height": str(size), "seed": str(seed)})
    else:
        body, ctype = json.dumps({"prompt": prompt, "steps": 4}).encode("utf-8"), "application/json"
    return urllib.request.Request(
        API.format(account=account, model=model),
        data=body,
        method="POST",
        headers={"Authorization": f"Bearer {token}", "Content-Type": ctype},
    )


def image_from_response(ctype: str, data: bytes) -> bytes:
    """Return the image bytes from a Workers AI response, or raise ValueError with the reason."""
    if ctype.startswith("image/"):
        return data
    payload = json.loads(data)
    if payload.get("success") is False:
        raise ValueError(json.dumps(payload.get("errors"))[:300])
    image = (payload.get("result") or payload).get("image")
    if not image:
        raise ValueError(f"no image field in response: {data[:200]!r}")
    return base64.b64decode(image)


def image_extension(data: bytes) -> str:
    return "png" if data[:8] == b"\x89PNG\r\n\x1a\n" else "jpg"


def run_one(model: str, prompt: str, size: int, seed: int, account: str, token: str, out: Path, name: str) -> dict:
    row = {"model": model, "image": None, "ok": False, "status": None, "latency_s": None, "bytes": 0, "error": None}
    t0 = time.perf_counter()
    try:
        with urllib.request.urlopen(build_request(model, prompt, size, seed, account, token), timeout=120) as r:
            row["status"] = r.status
            img = image_from_response(r.headers.get("Content-Type", ""), r.read())
        path = out / model / f"{name}.{image_extension(img)}"
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(img)
        row.update(ok=len(img) > 5000, bytes=len(img), image=str(path.relative_to(out)))
    except urllib.error.HTTPError as e:
        row["status"] = e.code
        row["error"] = e.read()[:300].decode(errors="replace")
    except (urllib.error.URLError, TimeoutError, ValueError) as e:
        row["error"] = str(e)
    row["latency_s"] = round(time.perf_counter() - t0, 2)
    return row


def summarize(rows: list[dict], models: list[str]) -> dict:
    per_model = {}
    for m in models:
        mine = [r for r in rows if r["model"] == m]
        lat = sorted(r["latency_s"] for r in mine if r["ok"])
        per_model[m] = {
            "runs": len(mine),
            "success_rate": sum(r["ok"] for r in mine) / len(mine),
            "latency_p50_s": round(statistics.median(lat), 2) if lat else None,
            "latency_min_s": lat[0] if lat else None,
            "latency_max_s": lat[-1] if lat else None,
        }
    return per_model


def write_sheet(out: Path, rows: list[dict], models: list[str], per_model: dict) -> None:
    head = "".join(
        f"<th>{html.escape(m)}<br><small>p50 {per_model[m]['latency_p50_s'] or '–'} s · ok {per_model[m]['success_rate']:.0%}</small></th>"
        for m in models
    )
    body = []
    for obj in dict.fromkeys(r["object"] for r in rows):
        cells = []
        for m in models:
            hits = [r for r in rows if r["object"] == obj and r["model"] == m]
            cells.append("<td>" + "".join(
                f'<img src="{html.escape(r["image"])}"><br><small>{r["latency_s"]} s</small>' if r["ok"]
                else f'<div class="err">{html.escape(r["error"] or "failed")[:160]}</div>'
                for r in hits
            ) + "</td>")
        body.append(f"<tr><th class='obj'>{html.escape(obj)}</th>{''.join(cells)}</tr>")
    (out / "index.html").write_text(
        "<!doctype html><meta charset='utf-8'><title>Cloudflare image models</title>"
        "<style>body{font:14px system-ui;margin:16px}table{border-collapse:collapse}"
        "td,th{border:1px solid #ccc;padding:6px;vertical-align:top;text-align:center}"
        "img{width:256px;display:block;margin:auto}.obj{max-width:160px;text-align:left}"
        ".err{width:256px;color:#b00;font-size:12px}</style>"
        f"<table><tr><th>object</th>{head}</tr>{''.join(body)}</table>",
        encoding="utf-8",
    )


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--models", nargs="+", choices=list(MODELS), default=list(MODELS))
    ap.add_argument("--repeat", type=int, default=1)
    ap.add_argument("--size", type=int, default=512)
    a = ap.parse_args()

    account, token = os.environ.get("CLOUDFLARE_ACCOUNT_ID"), os.environ.get("CLOUDFLARE_API_TOKEN")
    if not account or not token:
        print("Set CLOUDFLARE_ACCOUNT_ID and CLOUDFLARE_API_TOKEN.", file=sys.stderr)
        return 2

    calls = len(OBJECTS) * a.repeat
    estimate = sum(ESTIMATED_NEURONS_PER_IMAGE[m] * calls for m in a.models)
    print(f"{calls * len(a.models)} images, about {estimate:.0f} of the 10,000 free daily neurons", flush=True)

    out = ROOT / "baselines" / f"{datetime.now():%Y%m%d-%H%M}-images-cloudflare"
    out.mkdir(parents=True, exist_ok=True)
    rows = []
    for rep in range(a.repeat):
        for i, obj in enumerate(OBJECTS):
            for m in a.models:
                row = run_one(m, STYLE + obj + SUFFIX, a.size, 1000 + i, account, token, out, f"obj{i + 1:02d}_r{rep + 1}")
                row["object"] = obj
                rows.append(row)
                print(f"{m:16} obj{i + 1} r{rep + 1} ok={row['ok']} status={row['status']} {row['latency_s']}s {row['error'] or ''}"[:220], flush=True)

    per_model = summarize(rows, a.models)
    summary = {"size": a.size, "repeat": a.repeat, "estimated_neurons": round(estimate), "models": per_model, "rows": rows}
    (out / "summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    write_sheet(out, rows, a.models, per_model)
    print(json.dumps(per_model, indent=2))
    print(f"saved -> {out / 'index.html'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
