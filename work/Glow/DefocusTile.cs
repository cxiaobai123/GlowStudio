using System.Numerics;
namespace CaptureOneGlow;

internal static partial class PhotoEffects
{
    // Blur premultiplied intensity and coverage together, before clipping against the subject.
    private sealed class DefocusTile
    {
        private const int N=192;
        private readonly Vector2[] data=new Vector2[N*N];
        internal readonly float Extent;
        private static readonly Dictionary<(SpaceEffect,int,float,int),DefocusTile> Cache=new();
        internal static DefocusTile Get(SpaceEffect mode,int variant,float light,int step,CancellationToken token){
            var key=(mode,variant,light,step);
            lock(Cache)if(Cache.TryGetValue(key,out var result))return result;
            var tile=new DefocusTile(mode,variant,light,step*.05f,token);
            lock(Cache){
                if(Cache.Count>=64)Cache.Remove(Cache.Keys.First());
                Cache[key]=tile;
            }
            return tile;
        }
        private DefocusTile(SpaceEffect mode,int variant,float light,float blur,CancellationToken token){
            Extent=1+2*blur;
            float step=2*Extent/(N-1);
            for(int y=0;y<N;y++){
                token.ThrowIfCancellationRequested();
                for(int x=0;x<N;x++){
                    float u=x*step-Extent,v=y*step-Extent;
                    if(u*u+v*v>1)continue;
                    float a=ParticleShape(mode,u,v,step*1.2f,light,variant,out float shade);
                    data[y*N+x]=new(a,a*shade);
                }
            }
            int radius=Math.Max(1,(int)Math.Round(blur/step*.65));
            var temp=new Vector2[data.Length];
            for(int pass=0;pass<3;pass++){Pass(data,temp);Pass(temp,data);}
            void Pass(Vector2[] src,Vector2[] dst){
                for(int row=0;row<N;row++){
                    var sum=Vector2.Zero;
                    for(int i=-radius;i<N;i++){
                        if(i+radius<N)sum+=src[row*N+i+radius];
                        if(i-radius-1>=0)sum-=src[row*N+i-radius-1];
                        if(i>=0)dst[i*N+row]=sum/(2*radius+1);
                    }
                }
            }
        }
        internal float At(float u,float v,out float shade){
            float x=(u/Extent+1)*(.5f*(N-1)),y=(v/Extent+1)*(.5f*(N-1));
            int i=(int)x,j=(int)y;
            shade=0;
            if(x<0||y<0||i>=N-1||j>=N-1)return 0;
            int p=j*N+i;
            var a=Vector2.Lerp(Vector2.Lerp(data[p],data[p+1],x-i),Vector2.Lerp(data[p+N],data[p+N+1],x-i),y-j);
            if(a.X<.0001f)return 0;
            shade=a.Y/a.X;
            return a.X;
        }
    }
}
