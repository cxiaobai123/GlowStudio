"""Local RGB + mask pipe. No user paths, image files or network requests."""
import sys
import os
from pathlib import Path

pipe = sys.stdout.buffer
sys.stdout = sys.stderr
os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1",
                  TOKENIZERS_PARALLELISM="false", HF_HUB_DISABLE_PROGRESS_BARS="1")
mode, folder, comfy, width, height, guide_width, guide_height = sys.argv[1:]
sys.argv = [sys.argv[0]]
import numpy as np
import cv2
import torch
torch.set_num_threads(int(os.getenv("GLOW_THREADS","4")))
from PIL import Image

w, h = int(width), int(height)
data = sys.stdin.buffer.read()
rgb = np.frombuffer(data, "<u2", count=w*h*3).reshape(h,w,3)
prior = np.frombuffer(data, np.uint8, offset=w*h*6, count=w*h).reshape(h,w)
gw, gh = int(guide_width), int(guide_height)
guide = np.frombuffer(data,"<u2",count=gw*gh*3,offset=7*w*h).reshape(gh,gw,3) if gw and gh else None
gw2,gh2 = int(os.getenv("GLOW_SECOND_W","0")),int(os.getenv("GLOW_SECOND_H","0"))
offset=7*w*h+6*gw*gh
second=np.frombuffer(data,"<u2",count=gw2*gh2*3,offset=offset).reshape(gh2,gw2,3) if gw2 and gh2 else None
parameters=data[offset+6*gw2*gh2:]
if mode == "scan":
    rgb = np.rint(rgb.astype(np.float32)/257).astype(np.uint8)
device = "cuda" if torch.cuda.is_available() else "cpu"
root = Path(folder)


def tensor(image, size):
    method = cv2.INTER_AREA if image.shape[1] > size[0] else cv2.INTER_CUBIC
    resized = cv2.resize(image, size, interpolation=method)
    return torch.from_numpy(resized.astype(np.float32)).unsqueeze(0)/65535


def frame16(decoded):
    resized = cv2.resize(decoded[:,:,:3].astype(np.float32), (w,h), interpolation=cv2.INTER_CUBIC)
    return np.clip(resized*65535+.5,0,65535).astype("<u2")


def grow(a, radius):
    return cv2.dilate(a.astype(np.uint8), cv2.getStructuringElement(
        cv2.MORPH_ELLIPSE, (2*radius+1, 2*radius+1))).astype(bool)


def overlap(a, b):
    area = max(0, min(a[2], b[2])-max(a[0], b[0])) * max(0, min(a[3], b[3])-max(a[1], b[1]))
    return area / max(1, (a[2]-a[0])*(a[3]-a[1]) + (b[2]-b[0])*(b[3]-b[1])-area)


def detect(image):
    from transformers import AutoProcessor, AutoModelForZeroShotObjectDetection
    path = root / "grounding-dino-tiny"
    processor = AutoProcessor.from_pretrained(path, local_files_only=True)
    model = AutoModelForZeroShotObjectDetection.from_pretrained(path, local_files_only=True).eval().to(device)
    # Dedicated queries keep thin equipment from competing with the crowd.
    groups = [
        (1, .27, "person. pedestrian. photographer. crowd of people."),
        (2, .21, "photography light stand. camera tripod. flash stand. softbox. studio umbrella. reflector. ring light. camera."),
        (2, .185, "black photography softbox. black rectangular studio softbox. flash light stand. photographic lighting equipment. black light modifier."),
        (1, .22, "background crowd of people. seated audience. spectators. people in the distance."),
        (2, .29, "electrical cable on floor. extension cord. metal ladder. microphone stand. studio lighting equipment."),
        (4, .26, "backpack on floor. camera bag. plastic bag. trash can. water bottle. litter. traffic cone. portable sign. queue barrier. caution tape."),
        (8, .32, "cast shadow of a person on floor. shadow of tripod. reflection of person on floor."),
        (16, .30, "costume wings. cosplay prop held in hand. costume accessory. long wig. flowing cape.")
    ]
    boxes = []
    for bit, threshold, text in groups:
        inputs = processor(images=image, text=text, return_tensors="pt").to(device)
        out = model(**inputs)
        found = processor.post_process_grounded_object_detection(out, inputs.input_ids, threshold=threshold,
                    text_threshold=.2, target_sizes=[(h,w)])[0]
        candidates = sorted(zip(found["scores"].tolist(), found["boxes"].tolist()), reverse=True)
        taken = 0
        for score, box in candidates:
            a,b,c,d = map(round,box)
            a,b,c,d = max(0,a),max(0,b),min(w,c),min(h,d)
            if c-a < 2 or d-b < 2 or (bit != 1 and (c-a)*(d-b) > .59*w*h):
                continue
            rect = [a,b,c,d]
            if any(flag == bit and overlap(rect, other) > .66 for flag,other in boxes):
                continue
            boxes.append((bit, rect))
            taken += 1
            if taken >= (45 if bit == 1 else 20):
                break
    return boxes


def scan():
    from transformers import Sam2Model, Sam2Processor
    image = Image.fromarray(rgb)
    boxes = detect(image)
    if device == "cuda":
        torch.cuda.empty_cache()
    result = np.zeros((h,w),np.uint8)
    if not boxes:
        return result
    processor = Sam2Processor.from_pretrained(root/"sam2", local_files_only=True)
    model = Sam2Model.from_pretrained(root/"sam2", local_files_only=True).eval().to(device)
    encoded = processor(images=image, return_tensors="pt")
    embeddings = model.get_image_embeddings(encoded.pixel_values.to(device))
    hero = prior > 100
    near = grow(hero, max(4, min(w,h)//45))
    effects = []
    for i in range(0, len(boxes), 6):
        batch = boxes[i:i+6]
        prompts = processor(original_sizes=[[h,w]], input_boxes=[[box for _,box in batch]], return_tensors="pt")
        out = model(image_embeddings=embeddings, input_boxes=prompts.input_boxes.to(device), multimask_output=False)
        masks = processor.post_process_masks(out.pred_masks.cpu(), encoded.original_sizes.cpu(), binarize=False)[0]
        for ((bit, (l,t,r,b)), logits) in zip(batch, masks):
            mask = logits[0].numpy() > 0
            mask[:max(0,t-5)] = False
            mask[b+5:] = False
            mask[:,:max(0,l-5)] = False
            mask[:,r+5:] = False
            size = mask.sum()
            if size < 12:
                continue
            contact = (mask & hero).sum()
            if bit == 16:
                if (near & mask).sum() > 12 and size < .34*w*h:
                    result[mask] |= 16
                continue
            if bit == 1 and contact > .45*size:
                # Extend protection to the subject's outline without accepting a crowd box.
                if contact > .45*hero.sum() and size < 1.6*hero.sum():
                    result[mask & near] |= 16
                continue
            if contact > .24*size:
                continue
            if bit == 8:
                effects.append(mask)
                continue
            if bit == 2:
                # A clipped flash head attached to a stand often segments as just the pole.
                if b-t>3*(r-l):
                    radius=max(4,min((b-t)//8,min(w,h)//13))
                    cx=(l+r)//2
                    ys,xs=np.ogrid[:h,:w]
                    bright=(rgb.min(axis=2)>238) & ((xs-cx)**2+(ys-t)**2<radius**2)
                    if bright.sum()>.035*radius**2:
                        yy,xx=np.nonzero(bright)
                        mask |= (xs-xx.mean())**2+(ys-yy.mean())**2 < radius**2
                # Join broken legs of stands, only inside the detected object.
                mask = cv2.morphologyEx(mask.astype(np.uint8), cv2.MORPH_CLOSE, np.ones((7,3),np.uint8)).astype(bool)
            result[mask] |= bit
    adjacent = grow((result & 7) != 0, max(5,min(w,h)//35))
    for mask in effects:
        if (mask & adjacent).sum() >= 10 and (mask & near).sum() < .05*mask.sum():
            result[mask] |= 8
    return result


def refine():
    # Use the existing ComfyUI core directly. No server, plugins or task queue changes.
    sys.path.insert(0,comfy)
    import nodes
    from comfy.cli_args import args
    args.offline = True
    model, clip, vae = nodes.CheckpointLoaderSimple().load_checkpoint("RealVisXL_V5.0_fp16.safetensors")
    cond = nodes.CLIPTextEncode()
    pos = cond.encode(clip, "photograph, empty unobstructed space, continuation of surrounding surfaces, matching perspective, seamless floor and wall textures, realistic ambient light")[0]
    neg = cond.encode(clip, "person, people, silhouette, face, limbs, crowd, tripod, lamp, softbox, cable, signs, bags, objects, text, repeated texture, seams, artifacts")[0]
    scale = min(1.5,1152/max(w,h))
    size = (max(64,round(w*scale/8)*8), max(64,round(h*scale/8)*8))
    pixels = tensor(rgb,size)
    mask = torch.from_numpy(cv2.resize(prior,size)).float().unsqueeze(0)/255
    latent = nodes.VAEEncode().encode(vae,pixels)[0]
    latent = nodes.SetLatentNoiseMask().set_mask(latent,mask)[0]
    sampled = nodes.KSampler().sample(model, 423194, 18, 4.2, "dpmpp_2m", "karras", pos, neg, latent, denoise=.28)[0]
    decoded = nodes.VAEDecode().decode(vae,sampled)[0][0].float().cpu().numpy()
    return frame16(decoded)


def generate():
    import json
    recipe = json.loads(parameters)
    sys.path.insert(0, comfy)
    import nodes
    from comfy.cli_args import args
    args.offline = True
    model, clip, vae = nodes.CheckpointLoaderSimple().load_checkpoint("RealVisXL_V5.0_fp16.safetensors")
    task = recipe["mode"]
    cond = nodes.CLIPTextEncode()
    pos = cond.encode(clip, recipe["prompt"])[0]
    negative = "watermark, text, blurry, jpeg artifacts, cartoon, plastic skin, distorted anatomy"
    if task not in (2,5):
        negative += ", people, model, human figure, silhouette, crowd, tripod, studio equipment"
    neg = cond.encode(clip, negative)[0]
    scale = min(1408/max(w,h), (1048576/(w*h))**.5)
    size = tuple(max(128, round(k*scale/64)*64) for k in (w,h))
    if task == 0:
        latent = nodes.EmptyLatentImage().generate(*size,1)[0]
        strength = 1.
    else:
        ref = tensor(rgb,size)
        latent = nodes.VAEEncode().encode(vae,ref)[0]
        strength = recipe["strength"]
        if task in (2,3):
            noise = torch.from_numpy(cv2.resize(prior,size)).float().unsqueeze(0)/255
            latent = nodes.SetLatentNoiseMask().set_mask(latent,noise)[0]
    for offset in range(recipe["count"]):
        sampled = nodes.KSampler().sample(model, recipe["seed"]+offset, 24, 5.2, "dpmpp_2m", "karras",
                                          pos, neg, latent, denoise=strength)[0]
        decoded = nodes.VAEDecode().decode(vae,sampled)[0][0].float().cpu().numpy()
        frame = frame16(decoded)
        if task == 3:
            alpha = prior[:,:,None].astype(np.float32)/255
            frame = np.rint(frame*alpha + rgb*(1-alpha)).astype("<u2")
        pipe.write(frame.tobytes())


def qwen_generate():
    import gc
    import json
    sys.path.insert(0, comfy)
    import nodes
    from comfy.cli_args import args
    from comfy import model_management as mm
    flux = mode == "flux"
    low = os.getenv("GLOW_LOW") == "1"
    if flux:
        from comfy_extras.nodes_flux import Flux2Scheduler, EmptyFlux2LatentImage
        from comfy_extras.nodes_edit_model import ReferenceLatent
        from comfy_extras.nodes_custom_sampler import SamplerCustom
        from comfy import samplers as samplers_lib
    else:
        from comfy_extras.nodes_qwen import TextEncodeQwenImage21
    args.offline = True

    def stage(message):
        print("GLOW_STAGE:" + ("FLUX.2 Klein 4B Base · " if flux else "千问 2.1 · ") + message, file=sys.stderr, flush=True)

    def release():
        mm.unload_all_models()
        gc.collect()
        mm.soft_empty_cache()

    recipe = json.loads(parameters)
    task = recipe["mode"]
    prompt = recipe["prompt"]
    if not recipe.get("compiled"):
        instructions = {
            4: "仅修复已清场的区域，延续周围场馆结构、地砖和光影，禁止增加人、灯架或杂物。",
            6: "编辑原照片，移除待清理区域中的路人及摄影器材，延续相邻墙面、地面和光影。保持原场馆编号、建筑结构、透视和色调，禁止换景。"
        }
        prompt = instructions[task] + "输出不透明的真实照片。\n" + prompt
    uhd = recipe.get("exact",False)
    if uhd:
        # Only pad the far edges for the 32px latent grid. Crop, never rescale, after decoding.
        size = tuple(((k+31)//32)*32 for k in (w,h))
        def padded(a):
            return cv2.copyMakeBorder(a,0,size[1]-h,0,size[0]-w,cv2.BORDER_REFLECT_101)
        stage(f"采样 {size[0]} × {size[1]}，成图 {w} × {h}")
    else:
        scale = min(1792/max(w,h), recipe["resolution"]/(w*h)**.5)
        size = tuple(max(128,round(k*scale/32)*32) for k in (w,h))
    stage("正在读取提示词和参考图…")
    vae = nodes.VAELoader().load_vae("flux2-vae.safetensors" if flux else "qwen_image_2.1_vae_bf16.safetensors")[0]
    clip = nodes.CLIPLoader().load_clip("qwen_3_4b.safetensors","flux2")[0] if flux else nodes.CLIPLoader().load_clip("qwen3vl_8b_w4a8.safetensors","qwen_image")[0]
    class TiledEncoder:
        def encode(self,pixels):
            if low and max(pixels.shape[1:3])>1280:
                return vae.encode_tiled(pixels,tile_x=512,tile_y=512,overlap=96)
            return vae.encode(pixels)
    encoder = TiledEncoder()
    refs = {}
    if task:
        refs["image_1"] = tensor(padded(rgb) if uhd else rgb,size)
    if guide is not None:
        if task != 5:
            raise ValueError("A guide requires an edit input")
        factor = min(1., 1280/max(gw,gh),768/(gw*gh)**.5)
        refs["image_2"] = tensor(guide,tuple(max(32,round(k*factor/32)*32) for k in (gw,gh)))
    if second is not None:
        factor = min(1.,1280/max(gw2,gh2),768/(gw2*gh2)**.5)
        refs["image_3"] = tensor(second,tuple(max(32,round(k*factor/32)*32) for k in (gw2,gh2)))
    if flux:
        pos = nodes.CLIPTextEncode().encode(clip,prompt)[0]
        neg = nodes.CLIPTextEncode().encode(clip,"")[0]
        del clip
        release()
        for ref in refs.values():
            ref_latent = {"samples":encoder.encode(ref)}
            pos = ReferenceLatent.execute(pos,ref_latent)[0]
            neg = ReferenceLatent.execute(neg,ref_latent)[0]
        empty = EmptyFlux2LatentImage.execute(*size,1)[0]
    else:
        encoded = TextEncodeQwenImage21.execute(clip,prompt,"",vae=encoder,resolution=0,images=refs)
        pos, neg, empty = encoded[0], encoded[1], encoded[2]
        del clip
    release()
    del refs,encoder
    if task:
        latent = {"samples":pos[0][1]["reference_latents"][0].clone()}
        strength = recipe["strength"]
        if task == 5 and strength >= .999:
            # The reference is already in the conditioning. Start from the edit node's
            # empty latent so the original obstruction isn't duplicated in the sampler.
            latent = empty
        if task in (2,3,4,6):
            noise = torch.from_numpy(padded(prior) if uhd else cv2.resize(prior,size)).float().unsqueeze(0)/255
            if task in (2,6):
                # Keep thin light stands in the sampler mask even at 16x latent compression.
                noise = torch.from_numpy(padded(prior) if uhd else prior.copy()).float()[None,None]/255
                noise = torch.nn.functional.adaptive_max_pool2d(noise,latent["samples"].shape[-2:])[:,0]
            latent = nodes.SetLatentNoiseMask().set_mask(latent,noise)[0]
        if task == 3:
            strength = .8 + .2*strength
    else:
        latent = empty if flux else {"samples":torch.zeros([1,64,size[1]//16,size[0]//16])}
        strength = 1.
    if uhd and tuple(latent["samples"].shape[-2:]) != (size[1]//16,size[0]//16):
        raise ValueError("generation grid mismatch: latent")
    stage("正在加载生成模型…")
    model = nodes.UNETLoader().load_unet("flux-2-klein-base-4b.safetensors" if flux else "qwen_image_2.1_int8_convrot.safetensors","default")[0]
    results = []
    from comfy import utils as progress_utils
    def report_step(value, total, *args, **kwargs):
        if total and total == steps:
            stage(f"第 {i+1} / {recipe['count']} 张 · 采样 {value} / {total} 步")
    for i in range(recipe["count"]):
        stage(f"正在生成 {i+1} / {recipe['count']}…")
        steps = recipe.get("steps",25)
        progress_utils.set_progress_bar_global_hook(report_step)
        if flux:
            schedule = Flux2Scheduler.execute(max(steps,round(steps/max(.10,strength))),*size)[0]
            sigmas = schedule[-(steps+1):]
            sample = SamplerCustom.execute(model,True,recipe["seed"]+i,recipe.get("cfg",4.0),pos,neg,
                                          samplers_lib.sampler_object("euler"),sigmas,latent)[0]
        else:
            sample = nodes.KSampler().sample(model,recipe["seed"]+i,steps,1.0,"euler","simple",
                                             pos,neg,latent,denoise=strength)[0]
        progress_utils.set_progress_bar_global_hook(None)
        results.append(sample)
    del model
    release()
    stage("正在还原画面…")
    for result in results:
        if uhd:
            decoded = nodes.VAEDecodeTiled().decode(vae,result,512 if low else 1024,96 if low else 128)[0][0,:,:,:3]
            if tuple(decoded.shape[:2]) != (size[1],size[0]):
                raise ValueError("generation grid mismatch: decode")
            frame = np.clip(decoded[:h,:w].float().cpu().numpy()*65535+.5,0,65535).astype("<u2")
            del decoded
        else:
            decoded = nodes.VAEDecode().decode(vae,result)[0][0,:,:,:3].float().cpu().numpy()
            frame = frame16(decoded)
        if task in (2,6) and uhd:
            # Estimate small decoder shifts from known context only. Reject uncertain edits.
            s = min(1., 1024/max(w,h))
            dims = (max(1,round(w*s)),max(1,round(h*s)))
            def gray(pic):
                return cv2.cvtColor(cv2.resize(pic,dims,interpolation=cv2.INTER_AREA),cv2.COLOR_RGB2GRAY).astype(np.float32)/65535
            a,b=gray(rgb),gray(frame)
            known=(~grow(cv2.resize(prior,dims,interpolation=cv2.INTER_AREA)>0,6)).astype(np.uint8)
            if known.mean()>.12 and a[known>0].std()>.025:
                try:
                    score,warp=cv2.findTransformECC(a,b,np.eye(2,3,dtype=np.float32),cv2.MOTION_TRANSLATION,
                        (cv2.TERM_CRITERIA_COUNT|cv2.TERM_CRITERIA_EPS,32,1e-5),known)
                    offset=warp[:,2]/s
                    if score>.90 and .45<float(np.linalg.norm(offset))<min(14,min(w,h)*.02):
                        flags=cv2.INTER_LINEAR|cv2.WARP_INVERSE_MAP
                        aligned=cv2.warpAffine(b,warp,dims,flags=flags,borderMode=cv2.BORDER_REFLECT_101)
                        def err(arr):
                            diff=(a-arr)[known>0]
                            return np.mean(np.abs(diff-np.median(diff)))
                        if err(aligned)<.96*err(b):
                            warp[:,2]=offset
                            frame=cv2.warpAffine(frame,warp,(w,h),flags=cv2.INTER_CUBIC|cv2.WARP_INVERSE_MAP,borderMode=cv2.BORDER_REFLECT_101)
                            stage("已按周边纹理微调位置")
                except cv2.error:
                    pass
        if task == 6 or (task == 2 and uhd):
            # Match decoder colour drift from known pixels just outside the hole.
            rim = grow(prior > 0,max(6,min(w,h)//50)) & (prior == 0)
            if rim.sum() >= 64:
                delta = np.median(rgb[rim].astype(np.float32)-frame[rim],axis=0)
                frame = np.clip(frame.astype(np.float32)+np.clip(delta,-3084,3084),0,65535).astype("<u2")
        if task == 3:
            alpha = prior[:,:,None].astype(np.float32)/255
            frame = np.rint(frame*alpha + rgb*(1-alpha)).astype("<u2")
        pipe.write(frame.tobytes())


with torch.inference_mode():
    if mode in ("qwen","flux"):
        qwen_generate()
    elif mode == "generate":
        generate()
    else:
        result = scan() if mode == "scan" else refine()
        pipe.write(result.tobytes())
pipe.flush()
