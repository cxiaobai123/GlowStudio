using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static CaptureOneGlow.SpaceEffect;

namespace CaptureOneGlow;

// Matting is done at first use. Store premultiplied linear RGB, so translucent edges
// pick up neither the JPEG background nor black from an empty neighbouring texel.
internal sealed partial class PhotoMotif
{
    private sealed record Level(int W,int H,Vector4[] Pixels){
        internal Vector4 At(float x,float y){
            x=x*W-.5f;y=y*H-.5f;
            if(x<0||y<0||x>=W-1||y>=H-1)return default;
            int i=(int)x,j=(int)y,p=j*W+i;
            return Vector4.Lerp(Vector4.Lerp(Pixels[p],Pixels[p+1],x-i),
                Vector4.Lerp(Pixels[p+W],Pixels[p+W+1],x-i),y-j);
        }
    }
    private readonly List<Level> levels=[];
    private readonly float sx,sy;
    private PhotoMotif(int w,int h,Vector4[] pixels){
        int side=Math.Max(w,h);
        sx=side/(2.16f*w);sy=side/(2.16f*h);
        while(true){
            if(Math.Max(w,h)<=576)levels.Add(new(w,h,pixels));
            if(Math.Min(w,h)<6)break;
            int nx=w/2,ny=h/2;
            var smaller=new Vector4[nx*ny];
            for(int j=0;j<ny;j++)for(int i=0;i<nx;i++){
                int p=2*j*w+2*i;
                smaller[j*nx+i]=(pixels[p]+pixels[p+1]+pixels[p+w]+pixels[p+w+1])*.25f;
            }
            pixels=smaller;w=nx;h=ny;
        }
        if(levels.Count==0)throw new InvalidDataException("素材过窄");
    }
    internal float LevelFor(float radius,float blur){
        float density=levels[0].W*sx;
        return Math.Clamp(MathF.Log2(density*Math.Max(1/radius,blur*1.6f)),0,levels.Count-1);
    }
    internal Vector4 Read(float u,float v,float level){
        float x=u*sx+.5f,y=v*sy+.5f;
        int i=(int)level;
        static Vector4 Filter(Level l,float u,float v){
            if(Math.Max(l.W,l.H)>64)return l.At(u,v);
            float du=.34f/l.W,dv=.34f/l.H;
            var diagonal=l.At(u-du,v-dv)+l.At(u+du,v-dv)+l.At(u-du,v+dv)+l.At(u+du,v+dv);
            var axial=l.At(u-1.6f*du,v)+l.At(u+1.6f*du,v)+l.At(u,v-1.6f*dv)+l.At(u,v+1.6f*dv);
            // Gaussian-like 3x3 weights sum to 16; normalise so edges keep their colour and coverage.
            return (4*l.At(u,v)+diagonal+2*axial)*(1f/16);
        }
        return Vector4.Lerp(Filter(levels[i],x,y),Filter(levels[Math.Min(i+1,levels.Count-1)],x,y),level-i);
    }
    private sealed class Source
    {
        private readonly int w,h;
        private readonly byte[] data;
        private readonly bool custom;
        internal Source(string name,bool png=false){
            custom=png;
            using var stream=png?File.OpenRead(name):typeof(PhotoMotif).Assembly.GetManifestResourceStream("Glow.Photos."+name+".jpg")
                ??typeof(PhotoMotif).Assembly.GetManifestResourceStream("Glow.Photos."+name+".png")
                ??throw new FileNotFoundException(name);
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            w=frame.PixelWidth;h=frame.PixelHeight;
            if(w<8||h<8||(long)w*h>24000000)throw new InvalidDataException("请使用 8 像素以上、2400 万像素以内的透明 PNG。");
            var bitmap=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
            data=new byte[w*h*4];bitmap.CopyPixels(data,w*4,0);
        }
        internal PhotoMotif Cut(int x0,int y0,int x1,int y1,Source? alpha=null,int method=0,int[]? polygon=null){
            int width=x1-x0,height=y1-y0;
            int pad=Math.Max(4,Math.Max(width,height)/4);
            int dw=width+2*pad,dh=height+2*pad;
            var pixels=new Vector4[dw*dh];
            var boundaries=new List<float>();
            bool visible=false;
            for(int y=y0;y<y1;y++){
                boundaries.Clear();
                if(polygon!=null){
                    int a=polygon.Length-2;
                    for(int b=0;b<polygon.Length;b+=2){
                        float v=y+.5f;
                        if((polygon[a+1]>v)!=(polygon[b+1]>v))
                            boundaries.Add(polygon[a]+(v-polygon[a+1])*(polygon[b]-polygon[a])/(polygon[b+1]-polygon[a+1]));
                        a=b;
                    }
                    boundaries.Sort();
                }
                for(int x=x0;x<x1;x++){
                    int i=(y*w+x)*4;
                    float coverage=(alpha?.data[i]??data[i+3])/255f;
                    if(polygon!=null){
                        coverage=0;
                        for(int k=1;k<boundaries.Count;k+=2)
                            coverage=Math.Max(coverage,Math.Clamp(Math.Min(x+.5f-boundaries[k-1],boundaries[k]-x-.5f)/2,0,1));
                    }
                    float r=data[i+2],g=data[i+1],b=data[i];
                    if(method==1)coverage=Math.Clamp((g-28)/185,0,1);
                    if(method==2)coverage=Math.Clamp((201-(r*.38f+g*.43f+b*.19f))/60,0,1);
                    // Bright subject on a black studio background (feathers, light scans).
                    if(method==5)coverage=Math.Clamp((r*.25f+g*.55f+b*.20f-16f)/135f,0,1);

                    if(method is 3 or 4){
                        float px=2f*(x-x0)/width-1,py=2f*(y-y0)/height-1;
                        float dist=MathF.Sqrt(px*px+py*py);
                        float edge=Math.Clamp((1-dist)*40,0,1);
                        float chroma=method==3?Math.Min(r,b)-.54f*g:Math.Min(r-g*.75f,r-b)-12;
                        float threshold=method==3?43:13;
                        float petals=Math.Clamp((chroma-threshold)/26,0,1);
                        float core=Math.Clamp(((method==3?.29f:.51f)-dist)*36,0,1);
                        coverage=edge*Math.Max(petals,core);
                    }
                    if(coverage<.035f)continue;
                    visible=true;
                    var linear=method==1?new Vector3(.67f,.83f,.99f)*(.46f+g*.0022f):
                        new Vector3(Bloom.Decode((ushort)(r*257)),Bloom.Decode((ushort)(g*257)),Bloom.Decode((ushort)(b*257)));
                    pixels[(y-y0+pad)*dw+x-x0+pad]=new(linear*coverage,coverage);
                }
            }
            if(!visible)throw new InvalidDataException("素材为空。");
            // Pull clean colours from opaque neighbours, never from the matte background.
            var original=(Vector4[])pixels.Clone();
            for(int y=pad;y<pad+height;y++)for(int x=pad;x<pad+width;x++){
                int p=y*dw+x;float coverageAtEdge=original[p].W;
                if(coverageAtEdge==0 && original[p-1].W==0 && original[p+1].W==0 && original[p-dw].W==0 && original[p+dw].W==0)continue;
                Vector4 sum=default;
                for(int j=-1;j<=1;j++)for(int k=-1;k<=1;k++){
                    var q=original[p+j*dw+k];
                    sum+=q*(q.W*q.W);
                }
                float surrounding=(original[p-1].W+original[p+1].W+original[p-dw].W+original[p+dw].W)*.25f;
                if(coverageAtEdge==0 && surrounding<.05f)continue;
                float a=coverageAtEdge>=1?1:coverageAtEdge*.72f+surrounding*.28f;
                if(sum.W>.00001f){
                    var clean=sum/sum.W;
                    pixels[p]=Vector4.Lerp(original[p]/Math.Max(.001f,coverageAtEdge),clean,1-coverageAtEdge)*a;
                }
            }
            return new(dw,dh,pixels);
        }
        internal PhotoMotif Flower(float x,float y,float rx,float ry,int key){
            float k=w/250f;
            return Cut(Math.Max(0,(int)((x-rx)*k)),Math.Max(0,(int)((y-ry)*k)),
                Math.Min(w,(int)((x+rx)*k)),Math.Min(h,(int)((y+ry)*k)),method:key);
        }
        internal PhotoMotif Photo(params int[] poly){
            for(int i=0;i<poly.Length;i++)poly[i]*=2;
            var xs=poly.Where((_,i)=>i%2==0);var ys=poly.Where((_,i)=>i%2!=0);
            return Cut(xs.Min(),ys.Min(),xs.Max(),ys.Max(),polygon:poly);
        }
        internal PhotoMotif Png(){
            if(!custom)throw new InvalidOperationException();
            int l=w,t=h,r=0,b=0;bool transparent=false;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                if(data[(y*w+x)*4+3]<15){transparent=true;continue;}
                l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);
            }
            if(!transparent||l>=r||t>=b)throw new InvalidDataException("请使用有透明背景且包含主体的 PNG。");
            if(Math.Max(r-l,b-t)>2048)throw new InvalidDataException("请将单个 PNG 主体的长边缩至 2048 像素以内。");
            return Cut(l,t,r,b);
        }
    }
    internal static string Folder=>Path.Combine(PresetLibrary.Home,"PhotoMotifs");
    private static readonly Dictionary<string,PhotoMotif[]> Cache=[];
    internal static bool Has(SpaceEffect mode)=>mode is Pine or Grass or Bamboo or Willow or Maple or Sakura or Ginkgo or Butterfly or Snow or Ice or Feather or Lotus or Peach or Crown or Heart or Music or Rune or Clover or Dandelion or Sigil or Pentagram or Lantern or Balloon or Streamer or Aurora or Cloud or Sunflower or Daisy or Rose or Rain or Firefly or Ember or Twinkle or Foil or Bokeh or Bubble or Meteor or Diamond or Crescent or Prism or Confetti or Ring or Galaxy or CrossSpark or StarDust or Flare or Halo or Beam or Comet or Sparkle or Orb or Sleet or Hail or Drizzle or Dew or Dragonfly or Moth or Fairy or Hex or Lightning or Portal or Crystal or Orbit or Firework;
    internal static bool Own(SpaceEffect mode,string? id)=>id!=null && id.StartsWith(mode+"-") && id.Length<100 &&
        id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-');
    // Where there is only one sprite, use the actual alternate geometry for branches 2 and 3.
    internal static bool Procedural(SpaceEffect mode,int variant) =>
        mode is Bokeh or Lightning or Rain or Galaxy ||
        variant!=0 && mode is not (Sakura or Grass or Daisy or Sunflower or Butterfly or Ginkgo or Snow or Maple or Pine);
    internal static string Caption(SpaceEffect mode,string? id,int variant)=>id=="draw"?"程序绘制":Own(mode,id)?"个人素材":
        id!="sprite" && Procedural(mode,variant)?"按形状绘制":
        mode switch{Pine=>"实拍 · 3 枝松枝",Grass=>"实拍 · 15 组草叶",Bamboo=>"实拍 · 细长叶片（替代竹叶）",Willow=>"实拍 · 细长叶片（替代柳叶）",Peach=>"实拍 · 桃花",Crown=>"绘制精灵 · 王冠",Heart=>"绘制精灵 · 爱心",Music=>"绘制精灵 · 音符",Rune=>"绘制精灵 · 魔法阵",Clover=>"绘制精灵 · 四叶草",Dandelion=>"绘制精灵 · 蒲公英",Sigil=>"绘制精灵 · 六芒星",Pentagram=>"绘制精灵 · 五角星",Lantern=>"绘制精灵 · 天灯",Balloon=>"绘制精灵 · 气球",Streamer=>"绘制精灵 · 彩带",Aurora=>"绘制精灵 · 极光",Cloud=>"绘制精灵 · 云雾",Rain=>"绘制精灵 · 雨丝",Firefly=>"绘制精灵 · 萤火",Ember=>"绘制精灵 · 火星",Twinkle=>"绘制精灵 · 星光",Foil=>"绘制精灵 · 金箔",Bokeh=>"绘制精灵 · 散景",Bubble=>"绘制精灵 · 泡泡",Meteor=>"绘制精灵 · 流星",Diamond=>"绘制精灵 · 钻石",Crescent=>"绘制精灵 · 月牙",Prism=>"绘制精灵 · 三棱镜",Confetti=>"绘制精灵 · 彩纸",Ring=>"绘制精灵 · 光环",Galaxy=>"绘制精灵 · 星系",CrossSpark=>"绘制精灵 · 十字星芒",StarDust=>"绘制精灵 · 星尘",Flare=>"绘制精灵 · 耀斑",Halo=>"绘制精灵 · 日晕",Beam=>"绘制精灵 · 光柱",Comet=>"绘制精灵 · 彗星",Sparkle=>"绘制精灵 · 闪烁",Orb=>"绘制精灵 · 光球",Sleet=>"绘制精灵 · 雨雪",Hail=>"绘制精灵 · 冰雹",Drizzle=>"绘制精灵 · 细雨",Dew=>"绘制精灵 · 露珠",Dragonfly=>"绘制精灵 · 蜻蜓",Moth=>"绘制精灵 · 光蛾",Fairy=>"绘制精灵 · 精灵",Hex=>"绘制精灵 · 六边护盾",Lightning=>"绘制精灵 · 闪电",Portal=>"绘制精灵 · 传送门",Crystal=>"绘制精灵 · 水晶",Orbit=>"绘制精灵 · 星轨",Firework=>"绘制精灵 · 烟花",Daisy=>"实拍 · 7 朵雏菊",Sunflower=>"实拍 · 5 朵向日葵",Rose=>"实拍 · 6 枚干花瓣",Maple=>"实拍 · 9 片枫叶",Sakura=>"实拍 · 花瓣与花朵",Snow=>"显微摄影 · 7 枚雪晶",Ice=>"显微摄影 · 7 枚雪晶",Feather=>"实拍 · 白羽（公有领域）",Lotus=>"实拍 · 粉荷",
        Butterfly=>"标本摄影 · 7 只蓝蝶",Ginkgo=>"实拍 · 银杏叶",_=>"程序绘制"};
    internal static PhotoMotif[] Library(SpaceEffect mode,int variant,string? id){
        if(id=="draw")return [];
        bool own=Own(mode,id);
        if(!own && (!Has(mode)||id!="sprite" && Procedural(mode,variant)))return [];
        string key=own?id!:mode.ToString();
        lock(Cache){
            if(!Cache.TryGetValue(key,out var pool)){
                pool=own?Directory.GetFiles(Path.Combine(Folder,key),"*.png").Order().Select(x=>new Source(x,true).Png()).ToArray():BuiltIn(mode);
                if(pool.Length==0)throw new InvalidDataException("个人素材已移走，请切换到内置素材。");
                if(Cache.Count>=9)Cache.Remove(Cache.Keys.First());
                Cache[key]=pool;
            }
            if(own)return pool;
            return mode switch{
                Sakura=>variant switch{0=>pool[..7],1=>pool[7..12],_=>pool[12..]},
                Grass=>variant switch{0=>pool[..7],1=>pool[7..],_=>pool},
                Daisy=>variant switch{0=>pool[..4],1=>pool[4..],_=>pool},
                Sunflower=>variant switch{0=>[pool[0],pool[1],pool[4]],1=>[pool[2],pool[3]],_=>pool},
                Butterfly=>variant==2?pool[7..]:pool[..7],
                Ginkgo=>variant==1?pool[4..]:pool[..4],
                Snow=>variant switch{0=>[pool[0],pool[1],pool[3],pool[5]],2=>[pool[2],pool[4],pool[6]],_=>pool},
                _=>pool};
        }
    }
    internal static string Import(SpaceEffect mode,string[] files){
        using var sha=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var blobs=new List<byte[]>();
        foreach(var path in files){
            if(new FileInfo(path).Length>32000000)throw new InvalidDataException("单张素材不能超过 32 MB。");
            var bytes=File.ReadAllBytes(path);
            if(blobs.Any(b=>b.AsSpan().SequenceEqual(bytes)))continue;
            _=new Source(path,true).Png();
            blobs.Add(bytes);sha.AppendData(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        string key=mode+"-"+Convert.ToHexString(sha.GetHashAndReset());
        string dest=Path.Combine(Folder,key);
        Directory.CreateDirectory(dest);
        for(int i=0;i<blobs.Count;i++)File.WriteAllBytes(Path.Combine(dest,$"{i:00}.png"),blobs[i]);
        return key;
    }
}
