"""Local 16-bit upscaling. RGB rows are sent back in display order."""
import sys
import os
import json
from pathlib import Path

pipe = sys.stdout.buffer
sys.stdout = sys.stderr
os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1")
_, _, home, width, height, _, _ = sys.argv[1:]
sys.argv = [sys.argv[0]]
import cv2
import numpy as np
import torch
torch.set_num_threads(int(os.getenv("GLOW_THREADS","4")))
from spandrel import ModelLoader, ImageModelDescriptor


def stage(message):
    print("GLOW_STAGE:超分 · "+message, file=sys.stderr, flush=True)


def predict(net, pixels, device):
    tensor = torch.from_numpy(pixels.astype(np.float32)).permute(2,0,1).unsqueeze(0).to(device)/65535
    return net(tensor)[0].float().permute(1,2,0).contiguous().cpu().numpy()


def adaptive_tile(net, pixels, device):
    # Only retry the failed tile. Previously streamed rows must never be sent twice.
    try:
        return predict(net,pixels,device)
    except torch.cuda.OutOfMemoryError:
        if device.type!="cuda" or max(pixels.shape[:2])<=112:
            raise
    torch.cuda.empty_cache()
    stage("显存紧张，正在分小块继续处理…")
    axis = int(pixels.shape[1]>pixels.shape[0])
    mid = pixels.shape[axis]//2
    pad = min(32,mid//2)
    first = [slice(None),slice(None)]
    last = first.copy()
    first[axis] = slice(None,mid+pad)
    last[axis] = slice(mid-pad,None)
    a = adaptive_tile(net,pixels[tuple(first)],device)
    b = adaptive_tile(net,pixels[tuple(last)],device)
    first[axis] = slice(None,mid*net.scale)
    last[axis] = slice(pad*net.scale,None)
    return np.concatenate((a[tuple(first)],b[tuple(last)]),axis=axis)


def render(net, source, target, mix, lock, device, tile, face, sharp):
    h,w = source.shape[:2]
    tw,th = target
    pad = 40
    total = ((h+tile-1)//tile)*((w+tile-1)//tile)
    done = 0
    for y in range(0,h,tile):
        y0,y1 = max(0,y-pad),min(h,y+tile+pad)
        top,bottom = round(y*th/h),round(min(h,y+tile)*th/h)
        strip = np.empty((bottom-top,tw,3),dtype="<u2")
        for x in range(0,w,tile):
            x0,x1 = max(0,x-pad),min(w,x+tile+pad)
            left,right = round(x*tw/w),round(min(w,x+tile)*tw/w)
            small = source[y0:y1,x0:x1]
            hi = adaptive_tile(net,small,device)
            # Same global pixel centres for every tile, including fractional scales.
            u,v = np.meshgrid((np.arange(left,right,dtype=np.float32)+.5)*w/tw-x0,
                              (np.arange(top,bottom,dtype=np.float32)+.5)*h/th-y0)
            def sample(a,k):
                return cv2.remap(a,u*k-.5,v*k-.5,cv2.INTER_CUBIC,borderMode=cv2.BORDER_REPLICATE)
            base = sample(small.astype(np.float32)/65535,1)
            if tw < 3*w:
                hi = cv2.GaussianBlur(hi,(0,0),.4*4*w/tw)
            delta = sample(hi,4)-base
            if lock:
                dy = delta[:,:,0]*.2126+delta[:,:,1]*.7152+delta[:,:,2]*.0722
                delta = (dy-cv2.GaussianBlur(dy,(0,0),tw/w*1.4))[:,:,None]
            keep = 1-np.clip(sample(face[y0:y1,x0:x1],1)/255.,0,1)[:,:,None]
            out = base+mix*delta*keep
            if sharp:
                out += (out-cv2.GaussianBlur(out,(0,0),.85))*sharp*keep
            strip[:,left:right]=np.clip(out*65535+.5,0,65535).astype("<u2")
            done+=1
            stage(f"细节处理 {done}/{total}")
        pipe.write(memoryview(strip).cast("B"))


with torch.inference_mode():
    w,h = int(width),int(height)
    data = sys.stdin.buffer.read()
    original = np.frombuffer(data,"<u2",count=w*h*3).reshape(h,w,3)
    options = json.loads(data[7*w*h:])
    tw,th = options["tw"],options["th"]
    face=np.frombuffer(data,np.uint8,count=w*h,offset=6*w*h).reshape(h,w)
    if not (w<=tw<=10000 and h<=th<=10000 and tw*th<=48000000) or options["model"] not in (
            "4x_foolhardy_Remacri.pth","4x-UltraSharp.pth","4x-AnimeSharp.pth"):
        raise ValueError("Invalid upscale configuration")
    stage("加载本机模型…")
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    path = Path(home)/"models"/"upscale_models"/options["model"]
    state = torch.load(path,map_location="cpu",weights_only=True)
    net = ModelLoader().load_from_state_dict(state).eval()
    del state
    if not isinstance(net,ImageModelDescriptor) or net.scale != 4:
        raise ValueError("Expected a 4x RGB model")
    net.to(device)
    tile = 128 if os.getenv("GLOW_LOW")=="1" or device.type=="cpu" or torch.cuda.mem_get_info()[0] < 3*1024**3 else 256
    render(net,original,(tw,th),options["amount"],options["lockColor"],device,tile,face,options["sharp"])
    pipe.flush()
