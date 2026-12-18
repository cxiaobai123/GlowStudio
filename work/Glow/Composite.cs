using System.Numerics;
using System.Runtime.CompilerServices;

namespace CaptureOneGlow;

internal sealed record ScenePlate(ushort[] Pixels, int Width, int Height, RgbSpace Space,
    string VersionName="",int BaseChoice=-1);
internal sealed record SceneRecipe(int Mode,int Engine,int Resolution,int Steps,int Seed,string Input,
    string Request,string Prompt,string GuideName,int Preset,double Variation,bool FromOriginal,int Edge=0,double Cfg=0,int Context=0,bool Freehand=false);
internal sealed record SceneLayer(string Label, ScenePlate[] Choices, PartKey Target, int Choice = 0,
    bool Visible = true, bool Relight = true, float Amount = 1, float Blur = .60f,
    float Match = .75f, float Wrap = .65f, float Grain = .65f, float Shadow = .55f,
    float FaceLock = 1, float Detail = .3f, float Scale = 1, float X = 0, float Y = 0, bool Venue=false,
    SceneRecipe? Recipe=null,int RoundId=0,SceneCrop? Crop=null,byte[]? Painted=null,bool LinkMask=false,SceneCrop? MaskGrid=null,
    SceneLighting[]? Relights=null)
{
    internal bool Background => Target.Area == GlowArea.Background;
    internal int LightIndex => Choices[Choice].BaseChoice is >=0 and var i ? i : Choice;
    internal SceneLighting? LightForChoice() => Relights?.FirstOrDefault(v=>v.Index==LightIndex);
}

internal sealed partial class SceneDraft
{
    internal ScenePlate? Reference,Second;
    internal string SecondName="";
    internal SceneRecipe? Restored;
    internal string FileName = "", Prompt = "";
    internal int Mode = 5, Subject = -1, Preset, Count = 1, Selected = -1;
    internal int Engine, Resolution;
    internal bool Fast,DefaultsApplied,FromOriginal,UseGuide;
    internal int? FixedSeed;
    internal double Variation = .45;
    internal readonly List<(SceneLayer[] Layers,int Index,(double Strength,double? Amount)? Glow)> Undo = [], Redo = [];
    internal void Remember(SceneLayer[] layers,(double Strength,double? Amount)? glow=null)
    {
        Redo.Clear();
        Undo.Add((layers,Selected,glow));
        if(Undo.Count>16) Undo.RemoveAt(0);
    }
}

internal static partial class PhotoEffects
{
    // Cache only while the immutable candidate is alive. Large SR plates are never blurred
    // at 4x resolution for a small preview. Merge in linear light to avoid dark fringe pixels.
    private static readonly ConditionalWeakTable<ScenePlate,ScenePlate> HalfPlates=new();

    private static ScenePlate ForCanvas(ScenePlate src,int w,int h,float scale,CancellationToken token)
    {
        while(src.Width%2==0 && src.Height%2==0 && src.Width>=2*w*scale && src.Height>=2*h*scale)
        {
            token.ThrowIfCancellationRequested();
            src=HalfPlates.GetValue(src,original=>
            {
                int width=original.Width/2,height=original.Height/2,row=original.Width*3;
                var output=new ushort[width*height*3];
                var pixels=original.Pixels;
                var space=original.Space;
                Parallel.For(0,height,new ParallelOptions{CancellationToken=token},y=>
                {
                    int i=y*2*row, j=y*width*3;
                    for(int x=0;x<width;x++,i+=6,j+=3)
                    for(int c=0;c<3;c++)
                    {
                        int k=i+c;
                        float sum=space.Decode(c,pixels[k])+space.Decode(c,pixels[k+3])+
                            space.Decode(c,pixels[k+row])+space.Decode(c,pixels[k+row+3]);
                        output[j+c]=space.Encode(c,sum*.25f);
                    }
                });
                return new ScenePlate(output,width,height,space);
            });
        }
        return src;
    }

    // The same live per-person edit masks drive the preview, filmstrip, and full-size export.
    internal static byte[] SceneMask(RegionMask r, PartKey target, int w, int h, CancellationToken token)
    {
        if (target.Area == GlowArea.Whole)
        {
            var full = new byte[checked(w*h)];
            Array.Fill(full,byte.MaxValue);
            return full;
        }
        if (target.Area != GlowArea.Background) return r.SampleArea(target.Area,w,h,token,target.Owner)!;
        var alpha = r.SampleArea(GlowArea.Person,w,h,token,target.Owner)!;
        foreach (var key in r.Fixes.Keys)
        {
            if (key.Area is not (GlowArea.Hair or GlowArea.Clothes or GlowArea.Face or GlowArea.Person) ||
                (target.Owner > 0 && target.Owner != key.Owner) || key.Owner == target.Owner && key.Area == GlowArea.Person) continue;
            var add = r.SampleArea(key.Area,w,h,token,key.Owner)!;
            for (int i=0; i<alpha.Length; i++)
            {
                int id = r.Owners?[(int)((i/w+.5)*r.Height/h)*r.Width+(int)((i%w+.5)*r.Width/w)] ?? 0;
                alpha[i] = key.Area==GlowArea.Person && id==key.Owner ? add[i] : Math.Max(alpha[i],add[i]);
            }
        }
        for (int i=0; i<alpha.Length; i++) alpha[i] = (byte)(255-alpha[i]);
        if (r.Fixes.ContainsKey(new(0,GlowArea.Background)))
        {
            var background = r.SampleArea(GlowArea.Background,w,h,token)!;
            for (int i=0; i<alpha.Length; i++) alpha[i] = Math.Min(alpha[i],background[i]);
        }
        return alpha;
    }

    internal static ushort[] Compose(ushort[] input, int w, int h, RegionMask r, RgbSpace space,
        byte[]? protection, CancellationToken token)
    {
        var options = new ParallelOptions { CancellationToken = token };
        var output = input;
        foreach (var layer in r.Layers)
        {
            if (!layer.Visible || layer.Amount <= 0) continue;
            var region = !layer.LinkMask && layer.Painted!=null && (layer.MaskGrid??layer.Crop) is {} paintedCrop
                ? GenerationGrid.Place(layer.Painted,paintedCrop,w,h,token)
                : SceneMask(r,layer.Target,w,h,token);
            if (ReferenceEquals(input,output)) output = (ushort[])input.Clone();
            var crop=layer.Crop;
            var src = crop!=null ? layer.Choices[layer.Choice] : ForCanvas(layer.Choices[layer.Choice],w,h,layer.Scale,token);
            if(layer.Target.Area==GlowArea.Whole && layer.Detail==0 && layer.Scale==1 && layer.Blur==0
                && layer.FaceLock==0 && layer.Match==0 && layer.Grain==0 &&
                crop==null && src.Width==w && src.Height==h && space==src.Space)
            {
                // The generated plate is immutable. Brush edits only recompose its mask.
                float opacity=Math.Min(1,layer.Amount);
                Parallel.For(0,h,options,y=>{
                    for(int p=y*w;p<(y+1)*w;p++)
                    {
                        float a=region[p]/255f*opacity*Weight(protection,p);
                        if(a<=0) continue;
                        for(int i=p*3;i<p*3+3;i++)
                            output[i]=a>=1 ? src.Pixels[i] : space.Encode(i%3,float.Lerp(
                                space.Decode(i%3,output[i]),space.Decode(i%3,src.Pixels[i]),a));
                    }
                });
                Harmonize(output,w,h,layer,region,r,space,protection,token);
                continue;
            }
            byte[]? face = null;
            if (layer.FaceLock > 0)
            {
                if (layer.Target.Owner > 0 || r.People == 0)
                    face = r.SampleArea(GlowArea.Face,w,h,token,layer.Target.Owner);
                else
                {
                    face = r.SampleArea(GlowArea.Face,w,h,token)!;
                    foreach (var k in r.Fixes.Keys.Where(k => k.Area == GlowArea.Face && k.Owner > 0))
                    {
                        var part = r.SampleArea(k.Area,w,h,token,k.Owner)!;
                        for (int p=0; p<part.Length; p++) face[p]=Math.Max(face[p],part[p]);
                    }
                }
            }
            byte[]? edge = null;
            if (layer.Background && layer.Relight && layer.Wrap > 0)
            {
                edge = (byte[])region.Clone();
                new PartFix([],0,Math.Max(1,(int)(Math.Min(w,h)*.006))).Apply(edge,w,h,token);
            }
            int sw = src.Width, sh = src.Height;
            float ratio = Math.Min(sw/(float)w, sh/(float)h)/layer.Scale;
            float dx = (sw - w*ratio)*(.5f-layer.X*.5f);
            float dy = (sh - h*ratio)*(.5f-layer.Y*.5f);
            int radius = (int)(layer.Blur * layer.Blur * Math.Min(sw,sh)*.018);
            ushort[] plate = src.Pixels;
            if (radius > 0)
            {
                var packed = new ushort[plate.Length];
                Parallel.For(0,sh,options,y =>
                {
                    for (int i=y*sw*3;i<(y+1)*sw*3;i++) packed[i]=Q(src.Space.Decode(i%3,plate[i])*65535);
                });
                plate = Blur(Blur(packed,sw,sh,radius,options),sw,sh,radius,options);
            }
            Vector3 Back(int x,int y)
            {
                float u=(x+.5f)*ratio+dx-.5f, v=(y+.5f)*ratio+dy-.5f;
                if(crop!=null)
                {
                    u=((x+.5f)*crop.FullW/w-crop.X)*sw/crop.W-.5f;
                    v=((y+.5f)*crop.FullH/h-crop.Y)*sh/crop.H-.5f;
                }
                float Read(int c)
                {
                    if (radius > 0) return Sample(plate,sw,sh,u,v,c,null)/65535;
                    float code = Sample(plate,sw,sh,u,v,c,src.Space);
                    return src.Space.Native ? code : src.Space.Decode(c,Q(code));
                }
                var native=new Vector3(Read(0),Read(1),Read(2));
                return space==src.Space ? native : space.FromDisplay(src.Space.ToDisplayLinear(native));
            }
            Vector3 Front(int p) => new(space.Decode(0,output[p*3]),space.Decode(1,output[p*3+1]),space.Decode(2,output[p*3+2]));
            Vector3 fg = Vector3.Zero, bg = Vector3.Zero;
            int n=0, bottom=-1, left=w, right=0;
            int step=Math.Max(1,Math.Min(w,h)/160);
            for (int y=0;y<h;y+=step)
            for (int x=0;x<w;x+=step)
            {
                int p=y*w+x;
                if (layer.Background ? region[p]>80 : region[p]<128) continue;
                fg+=Front(p); bg+=Back(x,y); n++;
                bottom=y;
            }
            if (bottom>=0 && bottom<h-2*step)
                for (int y=Math.Max(0,bottom-4*step);y<=bottom;y++)
                for (int x=0;x<w;x++)
                    if (region[y*w+x]<85) { left=Math.Min(left,x);right=Math.Max(right,x); }
            var bias=new Vector3(.035f*Math.Max(1,n));
            Vector3 gain=Vector3.Clamp((fg+bias)/(bg+bias),new(.5f),new(2f));
            float cx=(left+right)*.5f, rx=Math.Max(w*.04f,(right-left)*.65f), ry=Math.Max(1,h*.013f);
            var smooth = !layer.Background && layer.Detail>0 ? Blur(output,w,h,Math.Max(1,Math.Min(w,h)/650),options) : null;
            float mix=Math.Min(1,layer.Amount);
            Parallel.For(0,h,options,y =>
            {
                for(int x=0;x<w;x++)
                {
                    int p=y*w+x;
                    float a=region[p]/255f, allowed=mix*Weight(protection,p)*(1-layer.FaceLock*(face?[p]??0)/255f);
                    if(crop!=null && ((x+.5)*crop.FullW/w<crop.X || (x+.5)*crop.FullW/w>=crop.X+crop.W ||
                        (y+.5)*crop.FullH/h<crop.Y || (y+.5)*crop.FullH/h>=crop.Y+crop.H)) continue;
                    if (allowed<=0 || (a<=0 && (!layer.Background || !layer.Relight))) continue;
                    var original=Front(p);
                    var background=Back(x,y);
                    var person=original;
                    if (layer.Background && layer.Relight)
                    {
                        person *= Vector3.Lerp(Vector3.One,Vector3.One/gain,.46f*layer.Match);
                        float wrap=Math.Max(0,(edge?[p]??0)/255f-a);
                        person+=Vector3.Max(Vector3.Zero,background-person*.3f)*(wrap*layer.Wrap);
                    }
                    else background*=Vector3.Lerp(Vector3.One,gain,layer.Match*.7f);
                    if (layer.Background && left<=right && layer.Shadow>0 && Math.Abs(y-bottom)<4*ry)
                    {
                        float u=(x-cx)/rx,v=(y-bottom)/ry;
                        background*=1-layer.Shadow*MathF.Exp(-u*u-v*v);
                    }
                    if (smooth != null)
                    {
                        var low=new Vector3(space.Decode(0,smooth[p*3]),space.Decode(1,smooth[p*3+1]),space.Decode(2,smooth[p*3+2]));
                        background+=(original-low)*layer.Detail;
                    }
                    if (layer.Grain>0) background+=new Vector3(Noise(x,y,419)*layer.Grain*.009f);
                    var result=Vector3.Lerp(original,Vector3.Lerp(person,background,a),allowed);
                    for (int c=0;c<3;c++)
                        if (result[c]!=original[c]) output[3*p+c]=space.Encode(c,result[c]);
                }
            });
            Harmonize(output,w,h,layer,region,r,space,protection,token);
        }
        return output;
    }
}
