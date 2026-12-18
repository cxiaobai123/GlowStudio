using System.Numerics;

namespace CaptureOneGlow;

// One immutable matte per original candidate. Its super-res variants follow the same lighting.
internal sealed record SceneLighting(int Index,int Width,int Height,byte[]? Person,byte[]? Face,
    float Strength=.65f,float Lift=0,float Warmth=0,float Spill=.5f,float Skin=.85f);

internal static partial class PhotoEffects
{
    // Sample the *current* composited plate in linear working RGB. A small soft irradiance
    // grid keeps warm and cool light on their own side of the subject.
    private static void Harmonize(ushort[] rgb,int w,int h,SceneLayer layer,byte[] area,RegionMask r,
        RgbSpace space,byte[]? protection,CancellationToken token)
    {
        if(layer.Crop!=null || layer.LightForChoice() is not {Strength:>0} light) return;
        byte[] person;
        byte[]? face;
        if(layer.Background)
        {
            person=new byte[area.Length];
            for(int i=0;i<area.Length;i++)person[i]=(byte)(255-area[i]);
            face=r.SampleArea(GlowArea.Face,w,h,token,layer.Target.Owner);
        }
        else
        {
            if(light.Person==null || light.Width<1 || light.Height<1 ||
                (long)light.Width*light.Height!=light.Person.Length)return;
            byte[] Expand(byte[] m)=>new RegionMask(m,light.Width,light.Height,default,default).Sample(w,h,1,token);
            person=Expand(light.Person);
            face=light.Face?.Length==light.Person.Length?Expand(light.Face):null;
        }
        const int size=12;
        var samples=new Vector4[size*size];
        Vector3 Read(int p)=>new(space.Decode(0,rgb[p*3]),space.Decode(1,rgb[p*3+1]),space.Decode(2,rgb[p*3+2]));
        float Y(Vector3 v)=>space.Luminance(v.X,v.Y,v.Z);
        int step=Math.Max(1,Math.Max(w,h)/360);
        float sum=0,weight=0;
        for(int y=0;y<h;y+=step)
        {
            token.ThrowIfCancellationRequested();
            for(int x=0;x<w;x+=step)
            {
                int p=y*w+x;
                var v=Read(p);
                float l=Y(v);
                if(l<.002f || l>.96f)continue;
                float k=1/(.12f+l);
                if(person[p]>200){ sum+=l*k;weight+=k; }
                if(person[p]<32)samples[(y*size/h)*size+x*size/w]+=new Vector4(v,1)*k;
            }
        }
        if(weight<=0)return;
        float average=sum/weight;
        var field=new Vector3[samples.Length];
        float lift=Math.Clamp(light.Lift,-1,1);
        float warm=Math.Clamp(light.Warmth,-1,1);
        float spill=Math.Clamp(light.Spill,0,1);
        for(int i=0;i<field.Length;i++)
        {
            Vector4 energy=default;
            for(int j=0;j<samples.Length;j++){
                int dx=i%size-j%size,dy=i/size-j/size;
                float distance=1+.32f*(dx*dx+dy*dy);
                energy+=samples[j]/(distance*distance);
            }
            var ambient=energy.W>0?new Vector3(energy.X,energy.Y,energy.Z)/energy.W:new Vector3(average);
            float luminance=Y(ambient);
            float exposure=Math.Clamp(MathF.Log2((luminance+.04f)/(average+.04f))*.34f,-.5f,.5f)+lift;
            var chroma=(ambient-new Vector3(luminance))/(luminance+.07f);
            var tint=Vector3.Clamp(chroma,new(-.6f),new(.6f))*(.57f*spill)+new Vector3(.28f,0,-.32f)*warm;
            field[i]=(Vector3.One+tint)*MathF.Pow(2,exposure);
        }
        var edge=(byte[])person.Clone();
        new PartFix([],0,Math.Max(1,Math.Min(w,h)/100)).Apply(edge,w,h,token);
        float amount=Math.Min(layer.Amount,1)*Math.Min(light.Strength,1);
        float skin=Math.Clamp(light.Skin,0,1);
        Parallel.For(0,h,new ParallelOptions{CancellationToken=token},y=>{
            float fy=(y+.5f)*(size-1)/h;
            int row=(int)fy;
            fy-=row;
            for(int x=0;x<w;x++)
            {
                int p=y*w+x;
                if(person[p]==0)continue;
                float fx=(x+.5f)*(size-1)/w;
                int pos=row*size+(int)fx;
                fx-=(int)fx;
                var gain=Vector3.Lerp(Vector3.Lerp(field[pos],field[pos+1],fx),
                    Vector3.Lerp(field[pos+size],field[pos+size+1],fx),fy);
                var old=Read(p);
                var screen=space.ToDisplayLinear(old);
                float likelySkin=screen.X>screen.Y && screen.Y>screen.Z && screen.X<2.45f*(screen.Y+.012f)
                    ? Math.Clamp((screen.X-screen.Z)*8,0,1)*.55f : 0;
                float shield=Math.Max(likelySkin,(face?[p]??0)/255f)*skin;
                float a=amount*Weight(protection,p)*person[p]/255f*(1-shield);
                if(a<=0)continue;
                float rim=Math.Max(0,person[p]-edge[p])/255f;
                var lit=old*gain+gain*(rim*.08f*spill);
                float peak=Math.Max(old.X,Math.Max(old.Y,old.Z));
                if(Y(lit)>Y(old))a*=Math.Clamp((1-peak)*4f,0,1);
                var v=Vector3.Lerp(old,lit,a);
                v=ColorPipeline.FitGamut(v,Y(v));
                for(int c=0;c<3;c++)rgb[p*3+c]=space.Encode(c,v[c]);
            }
        });
    }
}
