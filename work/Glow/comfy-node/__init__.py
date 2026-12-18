"""Local mask-only ComfyUI node for the Capture One workbench."""
import json
import sys
from functools import lru_cache
from pathlib import Path

import folder_paths
import numpy as np
import torch
import torch.nn.functional as F
from PIL import Image, ImageChops, ImageDraw, ImageFilter
from scipy.ndimage import label


@lru_cache(maxsize=2)
def load_models(kind):
    from transformers import Sam2Model, Sam2Processor, VitMatteForImageMatting, VitMatteImageProcessor

    root = Path(folder_paths.models_dir) / kind
    if kind == "sam2":
        processor, model = Sam2Processor, Sam2Model
    else:
        processor, model = VitMatteImageProcessor, VitMatteForImageMatting
    return (processor.from_pretrained(root, local_files_only=True),
            model.from_pretrained(root, local_files_only=True).eval().to("cuda" if torch.cuda.is_available() else "cpu"))


def resize(values, size):
    return F.interpolate(values[None, None].float(), size, mode="bilinear", align_corners=False)[0, 0]


def pick_mask(picture, prior, corrections):
    h, w = prior.shape
    clicks = [(round(y * (h - 1)), round(x * (w - 1)), bool(value)) for x, y, value in corrections]
    initial = prior > .5
    if all(bool(initial[y, x]) == value for y, x, value in clicks):
        return prior
    processor, model = load_models("sam2")
    rows, columns = torch.where(prior > .55)
    kwargs = {}
    if rows.numel():
        margin = max(10, round(min(w, h) * .15))
        kwargs["input_boxes"] = [[[max(0, columns.min().item() - margin), max(0, rows.min().item() - margin),
                                   min(w - 1, columns.max().item() + margin), min(h - 1, rows.max().item() + margin)]]]
    kwargs["input_points"] = [[[[x * (w - 1), y * (h - 1)] for x, y, _ in corrections]]]
    kwargs["input_labels"] = [[[int(label) for _, _, label in corrections]]]
    inputs = processor(images=picture, return_tensors="pt", **kwargs).to(model.device)
    result = model(**inputs)
    raw = processor.post_process_masks(result.pred_masks.cpu(), inputs.original_sizes.cpu(), binarize=False)[0][0]
    scores = []
    for mask in raw:
        selected = mask > 0
        click_score = sum(bool(selected[round(y * (h - 1)), round(x * (w - 1))]) == bool(label)
                          for x, y, label in corrections)
        overlap = (selected & initial).sum() / (selected | initial).sum().clamp_min(1)
        scores.append(click_score * 2 + float(overlap))
    candidate = raw[max(range(len(scores)), key=scores.__getitem__)] > 0
    return apply_clicked_components(prior, candidate, clicks)


def apply_clicked_components(prior, candidate, clicks):
    """Keep the current matte outside components explicitly targeted by a correction."""
    initial = prior > .5
    updated = prior.clone()
    h, w = prior.shape
    radius = max(2, round(min(h, w) * .18))
    for value in (True, False):
        relevant = [(y, x) for y, x, positive in clicks if positive == value and bool(initial[y, x]) != value]
        if not relevant:
            continue
        delta = (initial != value) & (candidate == value)
        components, _ = label(delta.numpy(), structure=np.ones((3, 3), dtype=np.uint8))
        for y, x in relevant:
            selected = components[y, x]
            if not selected:
                continue
            left, right = max(0, x - radius), min(w, x + radius + 1)
            top, bottom = max(0, y - radius), min(h, y + radius + 1)
            yy, xx = np.ogrid[top:bottom, left:right]
            nearby = (yy - y) ** 2 + (xx - x) ** 2 <= radius ** 2
            change = (components[top:bottom, left:right] == selected) & nearby
            updated[top:bottom, left:right][torch.from_numpy(change)] = float(value)
    return updated


def refine_edges(picture, prior):
    processor, model = load_models("vitmatte")
    h, w = prior.shape
    ratio = min(1, 1024 / max(w, h))
    nw, nh = max(1, round(w * ratio)), max(1, round(h * ratio))
    coarse = (resize(prior, (nh, nw)) > .5).float()[None, None]
    radius = max(2, round(min(nh, nw) * .012))
    fg = 1 - F.max_pool2d(1 - coarse, radius * 2 + 1, stride=1, padding=radius)[0, 0]
    bg = 1 - F.max_pool2d(coarse, radius * 2 + 1, stride=1, padding=radius)[0, 0]
    trimap = Image.fromarray(torch.where(fg > .5, 255, torch.where(bg > .5, 0, 128)).byte().numpy())
    inputs = processor(images=picture.resize((nw, nh), Image.Resampling.LANCZOS), trimaps=trimap,
                       return_tensors="pt").to(model.device)
    alpha = model(**inputs).alphas[0, 0, :nh, :nw].cpu()
    return resize(torch.where(fg > .5, 1., torch.where(bg > .5, 0., alpha)), (h, w)).clamp(0, 1)


def refine_corrections(picture, prior, corrected, points):
    base = refine_edges(picture, prior)
    if torch.equal(prior, corrected):
        return base
    result = refine_edges(picture, corrected)
    affected = (prior != corrected).float()[None, None]
    influence = F.avg_pool2d(F.max_pool2d(affected, 9, 1, 4), 9, 1, 4)[0, 0]
    blended = torch.lerp(base, result, influence)
    h, w = prior.shape
    for x, y, value in points:
        row, col = round(y * (h - 1)), round(x * (w - 1))
        if prior[row, col] != corrected[row, col]:
            blended[row, col] = float(value)
    return blended


class GlowMaskRefinement:
    @classmethod
    def INPUT_TYPES(cls):
        return {"required": {"image": ("IMAGE",), "mask": ("MASK",),
                             "refine": ("BOOLEAN", {"default": False}),
                             "corrections": ("STRING", {"default": "[]"})}}

    RETURN_TYPES = ("MASK",)
    FUNCTION = "run"
    CATEGORY = "Capture One Glow"

    @torch.inference_mode()
    def run(self, image, mask, refine, corrections):
        points = json.loads(corrections)
        if len(points) > 32 or any(not (0 <= x <= 1 and 0 <= y <= 1 and label in (0, 1)) for x, y, label in points):
            raise ValueError("Invalid mask correction points")
        pixels = (image[0, ..., :3].cpu().clamp(0, 1).numpy() * 255 + .5).astype(np.uint8)
        picture = Image.fromarray(pixels, "RGB")
        prior = resize(mask[0].cpu(), pixels.shape[:2])
        corrected = pick_mask(picture, prior, points) if points else prior
        if refine:
            corrected = refine_corrections(picture, prior, corrected, points)
        return (corrected[None],)


@lru_cache(maxsize=1)
def face_landmarker():
    deps = Path(folder_paths.models_dir).parent / "face-deps"
    if deps.is_dir() and str(deps) not in sys.path:
        sys.path.append(str(deps))
    import mediapipe as mp
    vision = mp.tasks.vision
    asset = Path(folder_paths.models_dir) / "face" / "face_landmarker.task"
    options = vision.FaceLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_buffer=asset.read_bytes()), num_faces=5)
    return mp, vision.FaceLandmarker.create_from_options(options)


class GlowFaceMask:
    @classmethod
    def INPUT_TYPES(cls):
        return {"required": {"image": ("IMAGE",)}}

    RETURN_TYPES = ("MASK",)
    FUNCTION = "run"
    CATEGORY = "Capture One Glow"

    def run(self, image):
        mp, model = face_landmarker()
        rgb = (image[0, ..., :3].cpu().clamp(0, 1).numpy() * 255 + .5).astype(np.uint8)
        h, w = rgb.shape[:2]
        landmarks = model.detect(mp.Image(image_format=mp.ImageFormat.SRGB, data=np.ascontiguousarray(rgb)))
        outline = [10, 338, 297, 332, 284, 251, 389, 356, 454, 323, 361, 288, 397, 365, 379, 378,
                   400, 377, 152, 148, 176, 149, 150, 136, 172, 58, 132, 93, 234, 127, 162, 21, 54, 103, 67, 109]
        mask = Image.new("L", (w, h))
        for mesh in landmarks.face_landmarks:
            polygon = [(min(w - 1, max(0, p.x * w)), min(h - 1, max(0, p.y * h))) for p in (mesh[i] for i in outline)]
            left, right = min(x for x, _ in polygon), max(x for x, _ in polygon)
            if right - left < 6:
                continue
            edge = max(1, min(9, round((right - left) * .015)))
            face = Image.new("L", (w, h))
            ImageDraw.Draw(face).polygon(polygon, fill=255)
            face = face.filter(ImageFilter.MaxFilter(2 * edge + 1)).filter(ImageFilter.GaussianBlur(edge * .65))
            mask = ImageChops.lighter(face, mask)
        return (torch.from_numpy(np.asarray(mask).copy()).float()[None] / 255,)


NODE_CLASS_MAPPINGS = {"GlowMaskRefinement": GlowMaskRefinement, "GlowFaceMask": GlowFaceMask}
