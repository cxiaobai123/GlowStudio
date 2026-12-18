"""Render mask comparisons from explicitly supplied image copies against local ComfyUI."""
import argparse
import json
import time
import uuid
from pathlib import Path

import numpy as np
import requests
from PIL import Image, ImageOps


def run(client, picture, refine, corrections):
    from io import BytesIO
    data = BytesIO()
    picture.save(data, format="PNG")
    uploaded = client.post("http://127.0.0.1:8191/upload/image",
                           files={"image": (f"compare-{uuid.uuid4().hex}.png", data.getvalue(), "image/png")}, timeout=20)
    uploaded.raise_for_status()
    graph = {}

    def node(kind, **inputs):
        key = str(len(graph) + 1)
        graph[key] = {"class_type": kind, "inputs": inputs}
        return [key, 0]

    image = node("LoadImage", image=uploaded.json()["name"])
    model = node("LoadBackgroundRemovalModel", bg_removal_name="birefnet.safetensors")
    mask = node("RemoveBackground", image=image, bg_removal_model=model)
    mask = node("GlowMaskRefinement", image=image, mask=mask, refine=refine, corrections=json.dumps(corrections))
    output, _ = node("SaveImage", images=node("MaskToImage", mask=mask), filename_prefix="comparison")
    queued = client.post("http://127.0.0.1:8191/prompt", json={"prompt": graph}, timeout=20)
    if not queued.ok:
        raise RuntimeError(queued.text)
    job = queued.json()["prompt_id"]
    end = time.monotonic() + 240
    while time.monotonic() < end:
        time.sleep(.4)
        state = client.get(f"http://127.0.0.1:8191/history/{job}", timeout=20).json().get(job)
        if state:
            break
    else:
        raise TimeoutError(job)
    if output not in state["outputs"]:
        raise RuntimeError(state["status"])
    payload = client.get("http://127.0.0.1:8191/view", params=state["outputs"][output]["images"][0], timeout=20)
    payload.raise_for_status()
    return Image.open(BytesIO(payload.content)).convert("L")


def adjusted(picture, matte):
    signal = np.asarray(picture, dtype=np.float32) / 255
    linear = np.where(signal <= .04045, signal / 12.92, ((signal + .055) / 1.055) ** 2.4)
    alpha = np.asarray(matte, dtype=np.float32)[..., None] / 255

    def expose(stops):
        values = linear * 2 ** stops
        return np.clip(np.where(values <= .0031308, values * 12.92, 1.055 * values ** (1 / 2.4) - .055), 0, 1)

    return Image.fromarray(((expose(.35) * alpha + expose(-1.1) * (1 - alpha)) * 255 + .5).astype(np.uint8))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    parser.add_argument("images", nargs="+", type=Path)
    parser.add_argument("--points", default="[]")
    parser.add_argument("--coarse-only", action="store_true")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with requests.Session() as client:
        client.trust_env = False
        for path in args.images:
            with Image.open(path) as image:
                picture = ImageOps.exif_transpose(image).convert("RGB")
            picture.thumbnail((1700, 1700))
            picture.save(args.output / f"{path.stem}-input.png")
            for name, refine in [("coarse", False)] if args.coarse_only else [("coarse", False), ("refined", True)]:
                alpha = run(client, picture, refine, json.loads(args.points) if refine else [])
                alpha.save(args.output / f"{path.stem}-{name}-mask.png")
                adjusted(picture, alpha).save(args.output / f"{path.stem}-{name}.png")
                print(path.name, name, flush=True)


if __name__ == "__main__":
    main()
