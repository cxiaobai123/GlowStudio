using System.Numerics;

namespace CaptureOneGlow;

// Working pixels always stay in the document space. Monitor values never enter AI or export.
internal static class ColorPipeline
{
    // Restore only lost local luminance contrast where colour and edge direction agree.
    internal static void RetainTexture(ScenePlate result,ushort[] input,CancellationToken token)
    {
        var pixels=result.Pixels;
        int w=result.Width,h=result.Height,stride=w*3;
        if(w<5 || h<5 || input.Length!=pixels.Length) return;
        var original=(ushort[])pixels.Clone();
        static int Y(ushort[] a,int p)=>(54*a[p]+183*a[p+1]+19*a[p+2])>>8;
        int Contrast(ushort[] a,int i)=>Y(a,i)-(Y(a,i-6)+Y(a,i+6)+Y(a,i-2*stride)+Y(a,i+2*stride))/4;
        Parallel.For(2,h-2,new ParallelOptions{CancellationToken=token},y=>{
            for(int i=y*stride+6;i<(y+1)*stride-6;i+=3)
            {
                int error=Math.Max(Math.Abs(input[i]-original[i]),Math.Max(Math.Abs(input[i+1]-original[i+1]),Math.Abs(input[i+2]-original[i+2])));
                if(error>=3200) continue;
                int before=Contrast(input,i),after=Contrast(original,i);
                if(Math.Abs(before)<300 || Math.Abs(after)>=Math.Abs(before) || Math.Sign(before)!=Math.Sign(after)) continue;
                var a=new Vector2(Y(input,i+6)-Y(input,i-6),Y(input,i+2*stride)-Y(input,i-2*stride));
                var b=new Vector2(Y(original,i+6)-Y(original,i-6),Y(original,i+2*stride)-Y(original,i-2*stride));
                float dot=Vector2.Dot(a,b);
                if(dot<=0 || dot*dot<.80f*a.LengthSquared()*b.LengthSquared()) continue;
                int shift=(int)(.65f*(1-error/3200f)*Math.Clamp(before-after,-1400,1400));
                for(int c=i;c<i+3;c++) pixels[c]=(ushort)Math.Clamp(original[c]+shift,0,65535);
            }
        });
    }
    internal static Vector3 FitGamut(Vector3 v,float luminance)
    {
        float min=Math.Min(v.X,Math.Min(v.Y,v.Z)), max=Math.Max(v.X,Math.Max(v.Y,v.Z));
        if(min>=0 && max<=1) return v;
        float y=Math.Clamp(luminance,0,1);
        float sat=1;
        if(min<0) sat=Math.Min(sat,y/(y-min));
        if(max>1) sat=Math.Min(sat,(1-y)/(max-y));
        return Vector3.Lerp(new Vector3(y),v,sat);
    }

    internal static Vector3 Read(this RgbSpace space,ushort[] p,int i) =>
        new(space.Decode(0,p[i]),space.Decode(1,p[i+1]),space.Decode(2,p[i+2]));

    private static void Write(this RgbSpace space,ushort[] p,int i,Vector3 color)
    {
        p[i]=space.Encode(0,color.X);
        p[i+1]=space.Encode(1,color.Y);
        p[i+2]=space.Encode(2,color.Z);
    }

    internal static ushort[] ForAi(this RgbSpace space,ushort[] pixels,int w,int h,CancellationToken token)
    {
        if(!space.Native) return pixels;
        var target=new ushort[pixels.Length];
        Parallel.For(0,h,new ParallelOptions{CancellationToken=token},y=>{
            for(int i=y*w*3;i<(y+1)*w*3;i+=3)
            {
                var v=space.Read(pixels,i);
                var s=FitGamut(space.ToDisplayLinear(v),space.Luminance(v.X,v.Y,v.Z));
                RgbSpace.Srgb.Write(target,i,s);
            }
        });
        return target;
    }

    // Return only the missing wide-gamut component in matching areas. When AI replaces
    // an object the source colour is unrelated and must not tint the new background.
    internal static ScenePlate RestoreColor(this ScenePlate plate,ScenePlate source,ushort[] mapped,
        CancellationToken token)
    {
        if(!source.Space.Native || plate.Space.Native) return plate;
        var space=source.Space;
        var output=new ushort[plate.Pixels.Length];
        int w=plate.Width,h=plate.Height;
        bool scaled=w!=source.Width || h!=source.Height;
        var options=new ParallelOptions {CancellationToken=token};
        Vector3 Residual(int offset)=>space.Read(source.Pixels,offset)-space.FromDisplay(RgbSpace.Srgb.Read(mapped,offset));
        // Reconstruct the missing chroma on the same pixel centres as the upscaler.
        // Nearest-neighbour corrections would show as 2x2 or 4x4 blocks in saturated hair.
        Vector3[] residuals=scaled ? new Vector3[source.Width*source.Height] : [];
        if(scaled)
            Parallel.For(0,source.Height,options,row=>{
                for(int p=row*source.Width;p<(row+1)*source.Width;p++) residuals[p]=Residual(3*p);
            });
        Parallel.For(0,h,options,y=>{
            float v=Math.Clamp((y+.5f)*source.Height/h-.5f,0,source.Height-1);
            int top=(int)v*source.Width,bottom=Math.Min((int)v+1,source.Height-1)*source.Width;
            for(int x=0;x<w;x++)
            {
                int i=3*(y*w+x);
                var ai=RgbSpace.Srgb.Read(plate.Pixels,i);
                var linear=space.FromDisplay(ai);
                if(scaled)
                {
                    float u=Math.Clamp((x+.5f)*source.Width/w-.5f,0,source.Width-1);
                    int left=(int)u,right=Math.Min(left+1,source.Width-1);
                    linear+=Vector3.Lerp(Vector3.Lerp(residuals[top+left],residuals[top+right],u-left),
                        Vector3.Lerp(residuals[bottom+left],residuals[bottom+right],u-left),v-(int)v);
                    space.Write(output,i,FitGamut(linear,space.Luminance(linear.X,linear.Y,linear.Z)));
                    continue;
                }
                int j=i;
                int diff=Math.Max(Math.Abs(plate.Pixels[i]-mapped[j]),Math.Max(
                    Math.Abs(plate.Pixels[i+1]-mapped[j+1]),Math.Abs(plate.Pixels[i+2]-mapped[j+2])));
                if(diff==0)
                {
                    source.Pixels.AsSpan(j,3).CopyTo(output.AsSpan(i,3));
                    continue;
                }
                if(diff<8192)
                {
                    float a=Math.Clamp((8192-diff)/7168f,0,1);
                    linear+=Residual(j)*(a*a*(3-2*a));
                }
                space.Write(output,i,FitGamut(linear,space.Luminance(linear.X,linear.Y,linear.Z)));
            }
        });
        return plate with {Pixels=output,Space=space};
    }

    internal static ushort[] ForMonitor(this RgbSpace source,ushort[] pixels,int width,int height,
        DisplayTransform transform,CancellationToken token=default,bool warn=false)
    {
        if(!transform.Proof && !transform.Monitor.Native && !transform.Fit) return source.ForDisplay(pixels,width,height,warn,token);
        if(!transform.Proof && source==transform.Monitor && !warn) return pixels;
        var monitor=transform.Monitor;
        var display=new ushort[pixels.Length];
        Parallel.For(0,height,new ParallelOptions{CancellationToken=token},y=>{
            for(int i=y*width*3;i<(y+1)*width*3;i+=3)
            {
                var v=source.Read(pixels,i);
                var s=source.ToDisplayLinear(v);
                if(warn && (s.X is < -.0005f or >1.0005f || s.Y is < -.0005f or >1.0005f || s.Z is < -.0005f or >1.0005f))
                {
                    display[i]=display[i+2]=65535;
                    continue;
                }
                if(transform.Proof) s=Vector3.Clamp(s,Vector3.Zero,Vector3.One);
                var monitorValue=monitor.FromDisplay(s);
                if(transform.Fit) monitorValue=FitGamut(monitorValue,source.Luminance(v.X,v.Y,v.Z));
                monitor.Write(display,i,monitorValue);
            }
        });
        return display;
    }
}

internal sealed record DisplayTransform(RgbSpace Monitor,bool Fit,bool Proof=false);
