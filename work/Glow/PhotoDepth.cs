using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace CaptureOneGlow;

// Depth Anything V2 Small (Apache-2.0), relative inverse depth: higher is closer.
internal static partial class PartParser
{
    private static readonly Lazy<InferenceSession> DepthSession=new(()=>Load("Glow.Depth.onnx"));
    internal static InferenceSession DepthModel=>DepthSession.Value;
}

internal sealed class PhotoDepth
{
    private readonly float[] near;
    private readonly int width,height;
    private static readonly SemaphoreSlim Gate=new(1);
    private sealed record Entry(WeakReference<ushort[]> Pixels,int W,int H,RgbSpace Space,string Key,PhotoDepth Map);
    private static readonly List<Entry> Cache=[];
    internal static PhotoDepth Get(ushort[] pixels,int w,int h,RgbSpace space,CancellationToken token)
    {
        Gate.Wait(token);
        try{
            int hit=Cache.FindIndex(e=>e.W==w && e.H==h && e.Space==space && e.Pixels.TryGetTarget(out var p) && p==pixels);
            if(hit>=0)return Touch(hit);
            var model=PartParser.DepthModel;
            var dims=model.InputMetadata.First().Value.Dimensions;
            float scale=Math.Min(518f/Math.Min(w,h),840f/Math.Max(w,h));
            int Size(int n)=>Math.Max(14,14*(int)MathF.Round(n*scale/14));
            int tw=dims[3]>0?dims[3]:Size(w),th=dims[2]>0?dims[2]:Size(h);
            token.ThrowIfCancellationRequested();
            var input=space.ForAi(GenerationGrid.Resize(pixels,w,h,tw,th),tw,th,token);
            var key=$"{tw}x{th}"+Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(input.AsSpan())));
            hit=Cache.FindIndex(e=>e.Key==key);
            if(hit>=0){
                var cached=Cache[hit].Map;
                Cache.RemoveAt(hit);
                Cache.Insert(0,new(new(pixels),w,h,space,key,cached));
                if(Cache.Count>6)Cache.RemoveAt(Cache.Count-1);
                return cached;
            }
            var map=new PhotoDepth(model,input,tw,th,token);
            Cache.Insert(0,new(new(pixels),w,h,space,key,map));
            if(Cache.Count>6)Cache.RemoveAt(Cache.Count-1);
            token.ThrowIfCancellationRequested();
            return map;
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){throw new InvalidOperationException("深度估算失败，可关闭影棚的「立体受光」并将特效 AI 空间感调至 0。"+ex.Message,ex);}
        finally{Gate.Release();}
        PhotoDepth Touch(int i){
            var entry=Cache[i];Cache.RemoveAt(i);Cache.Insert(0,entry);return entry.Map;
        }
    }

    private PhotoDepth(InferenceSession model,ushort[] rgb,int w,int h,CancellationToken token){
        var input=new DenseTensor<float>(new[]{1,3,h,w});
        float[] mean=[.485f,.456f,.406f],std=[.229f,.224f,.225f];
        for(int i=0;i<w*h;i++)for(int c=0;c<3;c++)
            input.Buffer.Span[c*w*h+i]=(rgb[i*3+c]/65535f-mean[c])/std[c];
        token.ThrowIfCancellationRequested();
        using var result=model.Run(new[]{NamedOnnxValue.CreateFromTensor(model.InputMetadata.First().Key,input)});
        var tensor=result.First().AsTensor<float>();
        width=tensor.Dimensions[^1];height=tensor.Dimensions[^2];
        near=tensor.ToArray();
        if(width<2||height<2||near.Length!=width*height || near.Any(v=>!float.IsFinite(v)))
            throw new InvalidOperationException("深度图数据异常");
        var sorted=(float[])near.Clone();Array.Sort(sorted);
        float lo=sorted[sorted.Length/100],hi=sorted[sorted.Length*99/100];
        for(int i=0;i<near.Length;i++)near[i]=hi-lo<.0001f?.5f:Math.Clamp((near[i]-lo)/(hi-lo),0,1);
    }

    internal float At(float x,float y){
        float u=Math.Clamp(x*width-.5f,0,width-1),v=Math.Clamp(y*height-.5f,0,height-1);
        int i=Math.Min((int)u,width-2),j=Math.Min((int)v,height-2),p=j*width+i;
        return float.Lerp(float.Lerp(near[p],near[p+1],u-i),float.Lerp(near[p+width],near[p+width+1],u-i),v-j);
    }
    internal float Focus(RegionMask? region,MaskPoint? point){
        if(point is {} pick)return At((float)pick.X,(float)pick.Y);
        var samples=new List<float>();
        var subject=region?.ParsedFaces??region?.Face;
        foreach(var mask in new[]{subject,region,null}){
            for(int y=0;y<80;y++)for(int x=0;x<80;x++){
                float u=(x+.5f)/80,v=(y+.5f)/80;
                if(mask==null){if(Math.Abs(u-.5f)>.12f||Math.Abs(v-.5f)>.17f)continue;}
                else if(mask.Coverage[(int)(v*mask.Height)*mask.Width+(int)(u*mask.Width)]<170)continue;
                samples.Add(At(u,v));
            }
            if(samples.Count>=6)break;
            samples.Clear();
        }
        samples.Sort();return samples[samples.Count/2];
    }
}
