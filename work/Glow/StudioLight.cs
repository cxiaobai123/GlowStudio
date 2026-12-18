using System.Numerics;
using System.Runtime.CompilerServices;
using static System.MathF;

namespace CaptureOneGlow;

// Coordinates are in displayed pixels. A finite emitter softens the direction near its centre.
internal readonly record struct StudioLight(Vector2 Center,float Radius,float Power,Vector3 Tint)
{
    internal static StudioLight Create(LensSettings lens,double amount,int w,int h,RgbSpace space)
    {
        var at=lens.LightAt??new MaskPoint(.5,.35);
        float warm=Math.Clamp(lens.Temperature,-100,100)*.0063f;
        return new(new((float)at.X*w,(float)at.Y*h),Min(w,h)*Math.Clamp(lens.Spread==0?45:lens.Spread,5,100)*.01f,
            Math.Clamp(lens.Fill,0,100)*.018f*(float)amount,
            Vector3.Clamp(space.FromDisplay(new(1+warm,1,1-warm)),new(.25f),new(2)));
    }
    internal float Sample(float x,float y,out Vector2 direction)
    {
        var d=(Center-new Vector2(x,y))/Radius;
        float r2=d.LengthSquared();
        direction=d/Sqrt(.065f+r2);
        return Power*Exp(-1.4f*r2);
    }
}

internal static partial class PhotoEffects
{
    // Weak keys keep the draft and full preview independent. Moving a lamp only changes its incident field.
    private static readonly ConditionalWeakTable<ushort[],ReliefCache> ReliefMaps=new();
    private sealed class ReliefCache
    {
        internal Relief? Map;
        internal RegionMask? Region;
        internal RgbSpace? Space;
        internal int Width,Height;
    }
    private sealed record Relief(int W,int H,Vector4[] Normal,Vector4[] Parts,float[] Depth);

    private static Relief Surface(ushort[] source,int w,int h,RgbSpace space,PhotoDepth depth,RegionMask? region,ParallelOptions options)
    {
        var cache=ReliefMaps.GetOrCreateValue(source);
        lock(cache){
            if(cache.Map!=null && ReferenceEquals(region,cache.Region) && cache.Space==space && cache.Width==w && cache.Height==h)
                return cache.Map;
        }
        var token=options.CancellationToken;
        var grid=MainWindow.BuildDraft((source,w,h),960);
        int gw=grid.Width,gh=grid.Height,n=gw*gh;
        var normals=new Vector4[n];
        var near=new float[n];
        var parts=new Vector4[n];
        var detail=new Vector4[n];
        byte[]? Area(GlowArea area)=>region?.SampleArea(area,gw,gh,token);
        var person=Area(GlowArea.Person);
        var face=Area(GlowArea.Face);
        var hair=Area(GlowArea.Hair);
        var cloth=Area(GlowArea.Clothes);
        Parallel.For(0,gh,options,y=>{
            for(int x=0;x<gw;x++){
                int p=y*gw+x;
                var c=space.Read(grid.Pixels,3*p);
                float lum=Sqrt(Max(0,space.Luminance(c.X,c.Y,c.Z)));
                var m=new Vector4(person?[p]??0,face?[p]??0,hair?[p]??0,cloth?[p]??0)/255f;
                parts[p]=m;
                near[p]=depth.At((x+.5f)/gw,(y+.5f)/gh);
                detail[p]=new(near[p],lum,m.X,m.Z);
            }
        });
        int step=Math.Max(1,Math.Min(gw,gh)/110);
        int Pos(int x,int y)=>Math.Clamp(y,0,gh-1)*gw+Math.Clamp(x,0,gw-1);
        var material=new Vector4[n];
        Parallel.For(0,gh,options,y=>{
            for(int x=0;x<gw;x++){
                int p=y*gw+x;
                var m=parts[p]*4;
                m+=parts[Pos(x-1,y)]+parts[Pos(x+1,y)]+parts[Pos(x,y-1)]+parts[Pos(x,y+1)];
                m*=.125f;
                material[p]=m;
                float Slope(int dx,int dy){
                    var broad=detail[Pos(x-dx*step,y-dy*step)]-detail[Pos(x+dx*step,y+dy*step)];
                    var fine=detail[Pos(x-dx,y-dy)]-detail[Pos(x+dx,y+dy)];
                    // Limit albedo gradients so dark makeup and fabric prints do not become hard ridges.
                    float relief=Math.Clamp(fine.Y,-.14f,.14f)*(.20f+.95f*m.W+.52f*m.Z);
                    return Math.Clamp(5*broad.X+.48f*broad.Z+relief,-1.2f,1.2f);
                }
                var normal=Vector3.Normalize(new Vector3(Slope(1,0),Slope(0,1),1));
                float edge=Max(0,m.X-Min(Min(detail[Pos(x-step,y)].Z,detail[Pos(x+step,y)].Z),
                    Min(detail[Pos(x,y-step)].Z,detail[Pos(x,y+step)].Z)));
                normals[p]=new(normal,edge);
            }
        });
        var map=new Relief(gw,gh,normals,material,near);
        lock(cache){cache.Region=region;cache.Space=space;cache.Width=w;cache.Height=h;cache.Map=map;}
        return map;
    }

    // Screen-space light visibility. Only attenuate added light, never burn a shadow into the original.
    private static float VisibilityAt(Relief map,int x,int y,Vector2 direction,float reach)
    {
        float z=map.Depth[y*map.W+x],block=0;
        for(int j=1;j<=5;j++){
            float t=j*j*.04f;
            var q=direction*(reach*t);
            float fx=Math.Clamp(x+q.X,0,map.W-1),fy=Math.Clamp(y+q.Y,0,map.H-1);
            int l=(int)fx,r=Math.Min(l+1,map.W-1),top=(int)fy*map.W,bot=Math.Min(top+map.W,(map.H-1)*map.W);
            float d=Mix(Mix(map.Depth[top+l],map.Depth[top+r],fx-l),
                Mix(map.Depth[bot+l],map.Depth[bot+r],fx-l),fy-(int)fy);
            block=Max(block,Smooth((d-z-.012f-.09f*t)/(.065f+.14f*t))*(1-.48f*t));
        }
        return 1-.68f*block;
    }

    private static ushort[] Illuminate(ushort[] input,ushort[] basis,int w,int h,StudioLight lamp,
        PhotoDepth depth,RegionMask? region,byte[]? mask,RgbSpace space,ParallelOptions options)
    {
        var map=Surface(basis,w,h,space,depth,region,options);
        int gw=map.W,gh=map.H;
        float sx=(float)w/gw,sy=(float)h/gh;
        var field=new Vector3[gw*gh];
        float reach=Min(.062f*Min(gw,gh),.24f*lamp.Radius/sx);
        Parallel.For(0,gh,options,y=>{
            for(int x=0;x<gw;x++){
                int p=y*gw+x;
                float intensity=lamp.Sample((x+.5f)*sx,(y+.5f)*sy,out var dir);
                if(intensity<.0001f)continue;
                var n=map.Normal[p];
                var parts=map.Parts[p];
                float side=n.X*dir.X+n.Y*dir.Y;
                float grazing=Max(0,side);
                float skin=parts.Y,wig=parts.Z,fabric=parts.W;
                float diffuse=.72f*n.Z+side*(.93f+.22f*fabric-.30f*skin);
                float sheen=wig*(.52f*grazing+1.32f*n.W*grazing)+fabric*.23f*grazing*grazing;
                float response=Mix(.38f,Math.Clamp(diffuse+sheen,-.16f,1.8f),parts.X);
                var tint=Vector3.Lerp(lamp.Tint,Vector3.One,.65f*skin);
                float visibility=VisibilityAt(map,x,y,dir,reach);
                field[p]=tint*(response*intensity*visibility*(1-.23f*skin));
            }
        });
        var result=new ushort[input.Length];
        Parallel.For(0,h,options,y=>{
            float gy=Max(0,(y+.5f)/sy-.5f);
            int top=(int)gy*gw,bottom=Math.Min(top+gw,(gh-1)*gw);
            float fy=gy-(int)gy;
            for(int x=0;x<w;x++){
                float gx=Max(0,(x+.5f)/sx-.5f);
                int l=(int)gx,r=Math.Min(gw-1,l+1);
                var gain=Vector3.Lerp(Vector3.Lerp(field[top+l],field[top+r],gx-l),
                    Vector3.Lerp(field[bottom+l],field[bottom+r],gx-l),fy);
                int pixel=y*w+x,i=3*pixel;
                gain*=Weight(mask,pixel);
                for(int c=0;c<3;c++){
                    float g=Math.Clamp(gain[c],-.45f,6);
                    ushort code=input[i+c];
                    float v=space.Decode(c,code);
                    result[i+c]=Abs(g)<.00001f?code:space.Encode(c,v*(1+g)/(1+v*g));
                }
            }
        });
        return result;
    }
}
