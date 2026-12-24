"""Seamless fctstyle textures + normal/AO maps into Assets/Art/Textures.

Needs ComfyUI on :8188 with comfy_seamless.py in custom_nodes.
Run with C:/ComfyUI/.venv/Scripts/python.exe  [name ...]
"""
import io
import json
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

import numpy as np
from PIL import Image

API = "http://127.0.0.1:8188"
OUT = Path(__file__).resolve().parents[2] / "Assets" / "Art" / "Textures"
SIZE, PAD = 1024, 4  # PAD is in latent pixels; 1 latent pixel = 16 image pixels for FLUX.2
STYLE = ("Semi-realistic painted game concept art with thin clean linework. Every surface is broken into "
         "hard-edged angular triangular planes, matte, like a low-poly sculpt painted by hand. "
         "Flat even lighting, no shadows from outside, game texture.")

# name: (prompt, seed, relief strength)
TEXTURES = {
    "floor": ("seamless top-down ground of untouched packed snow, smooth and almost flat, only faint small facets, no dunes, no hollows, no rocks, "
              "no stones, no objects, extremely calm and uniform, very low contrast, pale blue-grey white", 5, 0.8),
    "wall": ("seamless front view of a wall of big heavy dark slate blue stone blocks covered in thin frost and pale "
             "ice in the joints, three rows, every stone the same even tone", 23, 4.0),
    "kap_stone": ("seamless front view of a rough dry stone wall of irregular warm grey-brown mountain stones, "
                  "medium sized, even tone, no snow", 41, 3.5),
    "kap_timber": ("seamless front view of vertical weathered brown wooden planks, even tone, subtle grain, no snow", 147, 2.0),
    "kap_roof": ("seamless front view of overlapping dark slate roof shingles in even rows, muted mauve grey, no snow", 53, 2.5),
    "block": ("front view of one square side of a wooden supply crate filling the whole image edge to edge, warm ochre "
              "planks, thick darker plank frame on all four sides, one diagonal brace, iron corner nails", 31, 2.5),
}


def graph(prompt, seed, name):
    tiles = prompt.startswith("seamless")  # a crate face is framed, not tiled
    def node(kind, **inputs):
        return {"class_type": kind, "inputs": inputs}

    return {
        "unet": node("UNETLoader", unet_name="flux-2-klein-4b-fp8.safetensors", weight_dtype="default"),
        "lora": node("LoraLoaderModelOnly", model=["unet", 0], lora_name="fctstyle_klein4b_v2.safetensors",
                     strength_model=1.0),
        "tile": node("SeamlessTile", model=["lora", 0]),
        "clip": node("CLIPLoader", clip_name="qwen_3_4b_fp8_mixed.safetensors", type="flux2", device="default"),
        "vae": node("VAELoader", vae_name="flux2-vae.safetensors"),
        "pos": node("CLIPTextEncode", clip=["clip", 0], text=f"fctstyle, {prompt}. {STYLE}"),
        "neg": node("CLIPTextEncode", clip=["clip", 0], text=""),
        "guider": node("CFGGuider", model=["tile" if tiles else "lora", 0], positive=["pos", 0], negative=["neg", 0], cfg=1.0),
        "noise": node("RandomNoise", noise_seed=seed),
        "sampler": node("KSamplerSelect", sampler_name="euler"),
        "sigmas": node("Flux2Scheduler", steps=4, width=SIZE, height=SIZE),
        "latent": node("EmptyFlux2LatentImage", width=SIZE, height=SIZE, batch_size=1),
        "sample": node("SamplerCustomAdvanced", noise=["noise", 0], guider=["guider", 0], sampler=["sampler", 0],
                       sigmas=["sigmas", 0], latent_image=["latent", 0]),
        "pad": node("SeamlessPad", samples=["sample", 0], pad=PAD if tiles else 0),
        "decode": node("VAEDecode", samples=["pad", 0], vae=["vae", 0]),
        "save": node("SaveImage", images=["decode", 0], filename_prefix=f"breakpoint/{name}"),
    }


def call(path, data=None):
    body = json.dumps(data).encode() if data else None
    with urllib.request.urlopen(urllib.request.Request(API + path, body), timeout=30) as r:
        return r.read()


def generate(name, prompt, seed):
    job = json.loads(call("/prompt", {"prompt": graph(prompt, seed, name)}))["prompt_id"]
    deadline = time.time() + 600
    while time.time() < deadline:
        done = json.loads(call(f"/history/{job}")).get(job)
        if done:
            if done["status"]["status_str"] != "success":
                raise RuntimeError(done["status"]["messages"])
            png = call("/view?" + urllib.parse.urlencode(done["outputs"]["save"]["images"][0]))
            image = Image.open(io.BytesIO(png)).convert("RGB")
            border = (image.width - SIZE) // 2  # 0 when nothing was padded
            return image.crop((border, border, border + SIZE, border + SIZE))
        time.sleep(2)
    raise TimeoutError(name)


def blur(a, sigma):
    """Gaussian blur that wraps around, so the maps tile like the colour does."""
    fy = np.fft.fftfreq(a.shape[0])[:, None]
    fx = np.fft.fftfreq(a.shape[1])[None, :]
    return np.real(np.fft.ifft2(np.fft.fft2(a) * np.exp(-2 * (np.pi * sigma) ** 2 * (fx**2 + fy**2))))


def trim(image):
    """Cut the white margin the model draws around a single framed face."""
    box = Image.fromarray(np.uint8(np.asarray(image).min(axis=2) < 225) * 255).getbbox()
    return image.crop(box).resize(image.size, Image.LANCZOS)


def maps(color, strength):
    # shortcut: height is guessed from brightness (joints are dark); paint stains read as dents too.
    height = blur(np.asarray(color.convert("L"), float) / 255, 2.0)
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * strength * 4
    dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * strength * 4
    n = np.dstack([-dx, dy, np.ones_like(height)])  # image rows go down, Unity's green goes up
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    cavity = np.clip(blur(height, 12) - height, 0, None)
    ao = 1 - np.clip(cavity * 2.5, 0, 0.6)
    return Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)), Image.fromarray((ao * 255).astype(np.uint8))


def seam_ratio(color):
    """Jump across the wrap edge relative to a normal neighbouring-pixel jump; about 1 means no seam."""
    a = np.asarray(color, float)
    edge = (np.abs(a[0] - a[-1]).mean() + np.abs(a[:, 0] - a[:, -1]).mean()) / 2
    inner = (np.abs(np.diff(a, axis=0)).mean() + np.abs(np.diff(a, axis=1)).mean()) / 2
    return edge / inner


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for name in sys.argv[1:] or TEXTURES:
        prompt, seed, strength = TEXTURES[name]
        color = generate(name, prompt, seed)
        if not prompt.startswith("seamless"):
            color = trim(color)
        normal, ao = maps(color, strength)
        color.save(OUT / f"{name}_color.png")
        normal.save(OUT / f"{name}_normal.png")
        ao.save(OUT / f"{name}_ao.png")
        print(f"{name}: seam ratio {seam_ratio(color):.2f}")
