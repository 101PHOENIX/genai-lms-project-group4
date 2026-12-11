"""
Free GPU image server for the game: any Hugging Face text-to-image model (diffusers format) on Kaggle's free T4,
behind the AUTOMATIC1111 API the game already speaks (POST /sdapi/v1/txt2img) and a public cloudflared tunnel.
No Hugging Face Inference Providers, so no HF credits are used.

How to run it (once per play session, the quota is ~30 GPU hours a week):
  1. kaggle.com -> Create -> New Notebook.
     Settings: Accelerator = "GPU T4 x2" (or P100), Internet = On (needs a phone-verified account).
  2. Paste this whole file into one cell and run it. The first run downloads the model (~7 GB for SDXL models).
  3. It prints a https://....trycloudflare.com URL and a token. In data/llm/image_config.json put the URL in the
     "Kaggle" provider's base_url and set the environment variable IMAGE_SERVER_TOKEN to the token
     (or paste it in that provider's api_key). Restart Play.
  4. Leave the cell running while you play. Stop the session when you finish to save GPU hours.
     The URL changes every session.

Change MODEL below for another Hugging Face model, e.g.
  cagliostrolab/animagine-xl-4.0          anime SDXL (tag prompts, 28 steps, cfg 5)  <- default, matches the game's art
  stabilityai/sdxl-turbo                  fast general SDXL (4 steps, cfg 0)
  stabilityai/stable-diffusion-xl-base-1.0
"""
import base64
import io
import os
import re
import secrets
import subprocess
import sys
import threading
import time

MODEL = os.environ.get("IMAGE_MODEL", "cagliostrolab/animagine-xl-4.0")
PORT = 7860
TOKEN = os.environ.get("IMAGE_SERVER_TOKEN") or secrets.token_urlsafe(16)

subprocess.run([sys.executable, "-m", "pip", "install", "-q", "-U",
                "diffusers", "transformers", "accelerate", "safetensors", "fastapi", "uvicorn"], check=True)

import torch  # noqa: E402
import uvicorn  # noqa: E402
from diffusers import (AutoPipelineForText2Image, DPMSolverMultistepScheduler,  # noqa: E402
                       EulerAncestralDiscreteScheduler, EulerDiscreteScheduler)
from fastapi import FastAPI, Header, HTTPException  # noqa: E402
from pydantic import BaseModel  # noqa: E402

print(f"Loading {MODEL} ...")
# T4 has no bfloat16: always float16.
pipe = AutoPipelineForText2Image.from_pretrained(MODEL, torch_dtype=torch.float16, use_safetensors=True).to("cuda:0")
pipe.set_progress_bar_config(disable=True)
SCHEDULERS = {
    "euler a": EulerAncestralDiscreteScheduler,
    "euler": EulerDiscreteScheduler,
    "dpm++ 2m": DPMSolverMultistepScheduler,
}
DEFAULT_SCHEDULER = pipe.scheduler
lock = threading.Lock()  # one GPU, one image at a time


class Txt2Img(BaseModel):
    prompt: str
    negative_prompt: str = ""
    width: int = 1024
    height: int = 1024
    steps: int = 20
    cfg_scale: float = 7.0
    seed: int = -1
    sampler_name: str = ""
    batch_size: int = 1
    n_iter: int = 1


app = FastAPI()


@app.get("/")
def health():
    return {"ok": True, "model": MODEL}


@app.post("/sdapi/v1/txt2img")
def txt2img(req: Txt2Img, authorization: str = Header(default="")):
    if authorization != f"Bearer {TOKEN}":
        raise HTTPException(status_code=401, detail="bad token")
    w = max(256, min(1536, req.width // 8 * 8))
    h = max(256, min(1536, req.height // 8 * 8))
    with lock:
        sched = SCHEDULERS.get(req.sampler_name.strip().lower())
        pipe.scheduler = sched.from_config(DEFAULT_SCHEDULER.config) if sched else DEFAULT_SCHEDULER
        gen = torch.Generator("cuda:0").manual_seed(req.seed) if req.seed >= 0 else None
        t0 = time.time()
        image = pipe(prompt=req.prompt, negative_prompt=req.negative_prompt or None, width=w, height=h,
                     num_inference_steps=max(1, min(60, req.steps)), guidance_scale=req.cfg_scale,
                     generator=gen).images[0]
        print(f"{w}x{h} {req.steps} steps in {time.time() - t0:.1f}s: {req.prompt[:80]}")
    buf = io.BytesIO()
    image.save(buf, format="PNG")  # PNG: Unity cannot decode WebP
    return {"images": [base64.b64encode(buf.getvalue()).decode()], "parameters": {}, "info": MODEL}


threading.Thread(target=lambda: uvicorn.run(app, host="127.0.0.1", port=PORT, log_level="warning"), daemon=True).start()

# Public HTTPS tunnel (no account needed).
if not os.path.exists("cloudflared"):
    subprocess.run(["wget", "-q", "-O", "cloudflared",
                    "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-linux-amd64"], check=True)
    os.chmod("cloudflared", 0o755)
tunnel = subprocess.Popen(["./cloudflared", "tunnel", "--url", f"http://127.0.0.1:{PORT}", "--no-autoupdate"],
                          stderr=subprocess.PIPE, text=True)
url = None
for line in tunnel.stderr:
    m = re.search(r"https://[a-z0-9-]+\.trycloudflare\.com", line)
    if m:
        url = m.group(0)
        break
# Keep reading cloudflared's log, or its pipe fills up and the tunnel stalls.
threading.Thread(target=lambda: [None for _ in tunnel.stderr], daemon=True).start()

print("\n" + "=" * 70)
print("Image server ready. In data/llm/image_config.json, Kaggle provider:")
print(f'  "base_url": "{url}"')
print(f"and set IMAGE_SERVER_TOKEN={TOKEN}  (or paste it as that provider's \"api_key\")")
print("=" * 70 + "\nKeep this cell running while you play.")

try:
    while True:
        time.sleep(60)
except KeyboardInterrupt:
    tunnel.terminate()
