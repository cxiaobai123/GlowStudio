using System.Numerics;
using static CaptureOneGlow.SpaceEffect;
using static System.MathF;

namespace CaptureOneGlow;

internal static partial class PhotoEffects
{
    private readonly record struct Sprite(float X,float Y,float Radius,float C,float S,float Stretch,
        float Opacity,float Softness,float Light,Vector3 Color,float Z,Vector2 Key,float Curl,DefocusTile? Blur,PhotoMotif? Photo,float Lod,float Tilt,Vector2 LampDir,float LampPower);

    private static float SpriteExtent(float stretch,DefocusTile? blur,PhotoMotif? photo)
    {
        if(photo!=null)return 1.68f;
        if(blur!=null)return blur.Extent;
        float s=MathF.Abs(stretch);
        return s>=1f?1f:MathF.Sqrt(1f+1f/(s*s));
    }

    private static void RenderParticles(ushort[] pixels,int w,int h,SpaceSettings settings,byte[]? mask,
        ParallelOptions options,RgbSpace space,PhotoDepth? field,RegionMask? regions,ushort[] basis,int focusMix,StudioLight lamp)
    {
        var mode=settings.Mode;
        var scene=settings.Scene;
        var sampleZone=scene.Zone is {Length:>=3} polygon?FxScene.Sampler(polygon):null;
        bool full=scene.Random || sampleZone!=null;
        var path=DecodePath(settings.Path);
        int seed=settings.Pattern;
        float size=Math.Min(w,h), range=F(settings.Range,.03,.9), light=F(settings.Light,0,1);
        float scale=settings.ParticleSize==0?1:F(settings.ParticleSize/100d,.2,2.5);
        float density=settings.Density==0?1:F(settings.Density/50d,.02,2);
        float direction=F(settings.Angle,-180,180)*PI/180;
        float feather=F(settings.Feather,.05,1);
        var (total,radius,randomTurn)=mode switch
        {
            Crescent=>(20,.042f,.75f),Prism=>(26,.042f,PI),Rose=>(75,.026f,PI),Lotus=>(24,.042f,PI),
            Music=>(20,.045f,.6f),Confetti=>(110,.022f,PI),Rune=>(7,.120f,PI),Ice=>(70,.024f,PI),
            Ring=>(26,.060f,PI),Galaxy=>(10,.093f,PI),CrossSpark=>(44,.030f,PI),Lantern=>(18,.055f,.18f),
            Snow=>(310,.008f,PI), Maple=>(45,.028f,PI), Sakura=>(110,.014f,PI),
            Ginkgo=>(65,.023f,PI), Bamboo=>(85,.021f,.88f), Rain=>(480,.027f,.025f),
            Firefly=>(140,.013f,PI), Ember=>(210,.011f,.53f), Twinkle=>(65,.021f,.25f),
            Foil=>(140,.010f,PI), Bokeh=>(61,.044f,PI), Butterfly=>(19,.033f,.8f),
            Bubble=>(40,.033f,PI), Meteor=>(16,.086f,.13f), Diamond=>(40,.028f,PI),
            Feather=>(37,.032f,PI), Heart=>(34,.030f,.61f), Dandelion=>(22,.090f,PI), Dew=>(55,.036f,PI), _=>(85,.016f,PI)
        };
        if(mode>=StarDust){
            (total,radius,randomTurn)=mode switch{
                Aurora or Beam or Lightning or Portal or Orbit=>(6,.29f,.3f),
                Halo or Flare or Firework or Sigil or Cloud=>(12,.14f,PI),
                Sleet=>(180,.032f,.16f),
                Drizzle or Pine=>(420,.025f,.16f),
                Hail=>(90,.030f,PI),
                StarDust or Grass=>(350,.009f,PI),
                Crown or Dragonfly or Moth or Fairy=>(12,.075f,.34f),
                Balloon=>(10,.092f,.34f),
                Pentagram=>(22,.058f,PI),
                Streamer=>(28,.050f,PI),
                Comet=>(14,.100f,PI),
                Hex=>(24,.060f,PI),
                Crystal=>(26,.055f,PI),
                Orb=>(24,.060f,PI),
                Sparkle=>(36,.040f,PI),
                Clover=>(32,.052f,PI),
                _=>(55,.035f,PI)};
        }
        int variant=Math.Clamp(settings.Variant,0,2);
        // Keep the screen coverage readable when a motif contains several elements.
        if(variant!=0){
            float factor=variant==1?1.55f:1.95f;
            if(radius>.08f)factor=1.08f;
            radius*=factor;
            total=(int)Max(1,Round(total/factor));
        }
        float planeScale=scene.Plane switch{1=>.69f,3=>1.68f,_=>1};
        float blur=Math.Clamp(scene.Blur,0,100)*.0036f;
        float spatial=field==null?0:Math.Clamp((scene.Depth??80)*.01f,0,1);
        float focus=field?.Focus(regions,scene.Focus)??.5f;
        var kernels=new Dictionary<int,DefocusTile>();
        bool leaf=mode is Maple or Ginkgo or Bamboo or Willow;
        bool petal=mode is Sakura or Rose or Peach or Lotus;
        bool organic=mode is Maple or Sakura or Ginkgo or Bamboo or Feather or Rose or Willow or Peach or Lotus or Daisy or Clover or Butterfly or Moth;
        bool solid=organic || mode is Snow or Hail or Confetti or Foil or Ice or Pine or Grass;
        bool additive=mode is Firefly or Ember or Twinkle or Bokeh or Meteor or Rain or Bubble or Rune or Ring or Galaxy or CrossSpark or Prism or >=StarDust and <=Orb or Lightning or Firework or Portal or Orbit;
        DefocusTile? Tile(float amount){
            int key=(int)Round(Math.Clamp(amount,0,.48f)*20);
            if(key==0)return null;
            if(!kernels.TryGetValue(key,out var tile))
                kernels[key]=tile=DefocusTile.Get(mode,variant,light,key,options.CancellationToken);
            return tile;
        }
        var library=PhotoMotif.Library(mode,variant,scene.Material);
        bool luminous=additive && (library.Length==0 || (!PhotoMotif.Own(mode,scene.Material) &&
            mode is Firefly or Ember or Twinkle or Lightning or Beam or Meteor or Flare or CrossSpark or Sparkle or StarDust or Firework));
        var bag=Enumerable.Range(0,library.Length).ToArray();
        var shuffle=new Random(unchecked(seed*701+(int)mode*113+variant*13));
        int previous=-1;
        var recent=new Queue<(int Id,float X,float Y)>();
        PhotoMotif NextPhoto(int index,float cx,float cy){
            int slot=index%bag.Length;
            if(slot==0){
                shuffle.Shuffle(bag.AsSpan());
                if(bag.Length>1 && bag[0]==previous)(bag[0],bag[1])=(bag[1],bag[0]);
            }
            // Prefer a motif whose nearest recent copy is outside this neighbourhood.
            int best=slot;
            float bestScore=-1;
            for(int j=slot;j<bag.Length;j++){
                if(bag[j]==previous && bag.Length>1)continue;
                float score=.16f;
                foreach(var p in recent)if(p.Id==bag[j])
                    score=Min(score,(cx-p.X)*(cx-p.X)+(cy-p.Y)*(cy-p.Y));
                if(score>bestScore){best=j;bestScore=score;}
            }
            (bag[slot],bag[best])=(bag[best],bag[slot]);
            previous=bag[slot];recent.Enqueue((previous,cx,cy));
            if(recent.Count>bag.Length*3)recent.Dequeue();
            return library[previous];
        }
        var sprites=new List<Sprite>();
        // Generate positions in normalized coordinates so previews and TIFF renders share one pattern.
        int count=(int)Max(1,Round(total*density));
        if(library.Length>0 && mode is Grass or Pine)count=Math.Max(1,count/(mode==Grass?4:9));
        for(int n=0;n<count;n++)
        {
            float R(int channel)=>.5f+.5f*Noise(n,channel,seed+971);
            float cx=(float)settings.X,cy=(float)settings.Y;
            float dist=Sqrt(R(0)),bearing=2*PI*R(1);
            float dx=dist*Cos(bearing),dy=dist*Sin(bearing);
            if(path.Length<2 && variant==2 && mode is not (Rain or Snow or Sleet or Drizzle or Hail or Lightning or Beam or Cloud or Aurora)){
                // A curved stream following the layer angle, with depth-dependent scatter.
                float a=R(0)*2-1,b=.34f*Sin(4*a)+.44f*dy;
                dx=a*Cos(direction)-b*Sin(direction);
                dy=a*Sin(direction)+b*Cos(direction);
                dist=Abs(a);
            }
            if(full){
                var pos=sampleZone?.Invoke(R(0),R(1))??new MaskPoint(R(0),R(1));
                cx=(float)pos.X;cy=(float)pos.Y;dist=0;
            }
            else if(path.Length>1)
            {
                float t=R(2)*(path.Length-1);
                int j=Math.Min((int)t,path.Length-2);
                cx=Mix((float)path[j].X,(float)path[j+1].X,t-j);
                cy=Mix((float)path[j].Y,(float)path[j+1].Y,t-j);
                cx+=dx*range*size/w;
                cy+=dy*range*size/h;
            }
            else
            {
                cx+=dx*range*2.6f;
                cy+=dy*range*2.6f;
            }
            float depth=R(3);
            float surface=field?.At(cx,cy)??.5f;
            float z=scene.Plane switch{
                1=>.08f+.24f*depth+.28f*surface,
                2=>.64f*focus+.20f*surface+.16f*depth+.12f*(depth-.5f),
                3=>.65f+.34f*depth+.10f*surface,
                _=>.06f+.60f*depth+.36f*surface};
            float sizeFactor=Mix(planeScale*(.36f+1.14f*depth*depth),
                (.48f+1.34f*z*z)*(.77f+.48f*R(9)),spatial);
            float r=Max(.8f,radius*size*scale*sizeFactor);
            if(library.Length>0 && mode is Grass or Pine)r*=mode==Grass?3.2f:2.15f;
            float coc=Abs(z-focus)*spatial;
            var photo=library.Length==0?null:NextPhoto(n,cx,cy);
            float defocus=Sqrt(blur*blur+coc*coc*.30f);
            if(photo!=null && mode==Snow && variant==1)defocus=Max(.26f,defocus);
            // Keep perspective and occlusion independent of the circle of confusion.
            float focusScale=Math.Clamp(focusMix,0,100)*.02f;
            defocus=focusScale<=1 ? defocus*focusScale : Mix(defocus,Max(.48f,defocus),focusScale-1);
            var kernel=photo==null?Tile(defocus):null;
            // Conservative skip bound; the exact per-sprite extent is applied while shading.
            float extent=photo!=null?1.68f:kernel?.Extent??1.9f;
            float x=cx*w-.5f,y=cy*h-.5f;
            if(x<-r*extent || x>w+r*extent || y<-r*extent || y>h+r*extent)continue;
            float angle=direction+randomTurn*(R(4)*2-1)+(mode==Meteor?.89f:mode==Bamboo?1.1f:mode==Rain?.15f:0);
            float strength=F(settings.Amount,0,1)*(.57f+.55f*R(5))*(1-.90f*Smooth((dist-1+feather*.6f)/(feather*.6f)));
            var tone=ParticleColor(mode,R(6));
            if(variant==2)tone=Vector3.Lerp(tone,Vector3.One,.13f);
            var color=photo==null?space.FromDisplay(tone):new Vector3(.88f+.24f*R(6));
            if(photo!=null && !PhotoMotif.Own(mode,scene.Material)){
                if(mode==Maple)color*=variant switch{
                    0=>new Vector3(1.43f,.48f+.35f*R(11),.49f),
                    1=>new Vector3(1.18f,.95f,.81f),_=>new Vector3(1.34f,1.13f,.91f)};
                if(mode==Sakura)color*=new Vector3(1.16f,1,1.06f);
                if(mode==Ginkgo && variant==2)color*=new Vector3(1.18f,1.08f,.83f);
                if(mode==Butterfly)color*=new Vector3(.91f,1.06f,1.24f);
            }
            var key=Vector2.Zero;
            if(scene.Ambient>0){
                var ambient=Vector3.Zero;
                float sum=0;
                for(int ring=0;ring<2;ring++){
                    float pitch=ring==0?Max(size*.008f,r*.32f):Max(size*.045f,r*.74f);
                    for(int j=-2;j<=2;j++)for(int k=-2;k<=2;k++){
                        int px=Math.Clamp((int)(x+k*pitch),0,w-1),py=Math.Clamp((int)(y+j*pitch),0,h-1);
                        var rgb=space.Read(basis,3*(py*w+px));
                        float d=field?.At((px+.5f)/w,(py+.5f)/h)??surface;
                        float weight=(ring==0?1:.45f)/(1+spatial*8*Abs(d-surface));
                        ambient+=rgb*weight;sum+=weight;
                        key+=new Vector2(k,j)*weight*space.Luminance(rgb.X,rgb.Y,rgb.Z);
                    }
                }
                ambient/=sum;
                float luma=Max(0,space.Luminance(ambient.X,ambient.Y,ambient.Z));
                var tint=Vector3.Clamp((ambient+new Vector3(.045f))/(luma+.045f),new Vector3(.38f),new Vector3(1.85f));
                float influence=Math.Clamp(scene.Ambient*.01f,0,1);
                key*=influence/(sum*(.04f+luma)+key.Length());
                color*=Vector3.Lerp(Vector3.One,tint,(additive?.36f:.71f)*influence);
                if(additive)strength*=Mix(1,1.08f-.42f*Sqrt(luma),influence);
                else{
                    color*=Mix(1,Min(1.27f,.13f+1.56f*Sqrt(luma)),influence);
                    color=Vector3.Lerp(color,ambient,.26f*influence*Max(0,1-z));
                }
            }
            float stretch=mode is Maple or Ginkgo or Sakura or Feather or Foil or Butterfly?1+1.38f*R(7):1;
            if(variant!=0)stretch=1;
            if(photo==null && !organic && mode!=Snow)stretch=mode switch{
                Rain or Drizzle or Meteor or Lightning or Ember or Sleet=>.68f+.98f*R(7),
                Beam or Cloud or Aurora or Flare or Comet or Orbit=>.65f+.79f*R(7),
                _=>.97f+.19f*R(7)};
            if(organic)stretch=1+.91f*Pow(R(7),2);
            if(mode==Snow)stretch=1+.39f*R(7);
            float softness=.8f/r+feather*(.016f+.15f*Abs(depth-.52f))*Min(1,focusScale);
            if(photo!=null){
                stretch=1+(organic?.65f:.24f)*Pow(R(7),2);
                if(mode is Pine or Grass){
                    angle+=variant==1?.9f:.25f;
                    stretch=1+.36f*R(7);
                }
                if(mode is Daisy or Sunflower && variant==2)stretch+=.44f*R(11);
                if(mode==Butterfly && variant==1)stretch+=.9f;
                if(mode==Maple && variant==1)stretch=1+.18f*R(7);
                if(R(12)<.5f)stretch=-stretch;
                strength*=1.1f;
            }
            Vector2 dir=default;
            float power=lamp.Power>0?lamp.Sample(x+.5f,y+.5f,out dir):0;
            if(photo!=null && (leaf||petal)){
                float hue=(R(14)-.5f)*(leaf?.32f:.14f);
                color*=new Vector3(1-.25f*hue,1+hue,1+.4f*hue);
            }
            sprites.Add(new(x,y,r,Cos(angle),Sin(angle),stretch,strength,softness,light,color,z,key,
                organic?(R(10)-.5f)*(photo==null||leaf||petal?.55f:.32f):0,kernel,photo,
                photo?.LevelFor(r,defocus)??0,(R(13)-.5f)*.31f,dir,power));
        }
        sprites.Sort((a,b)=>spatial>0?a.Z.CompareTo(b.Z):a.Radius.CompareTo(b.Radius));
        // Own whole rows per worker. Only shade a sprite's bounding square, from far to near.
        Parallel.For(0,(h+31)/32,options,band=>
        {
            foreach(var s in sprites)
            {
                var kernel=s.Blur;
                float extent=SpriteExtent(s.Stretch,kernel,s.Photo);
                bool fantasy=mode is Music or Heart or Crown or Lantern or Balloon or Streamer or Hex or Crystal or Diamond
                    or Dandelion or Dragonfly or Moth or Fairy or Foil or Confetti;
                bool auraMode=s.Photo==null && kernel==null && (additive || fantasy);
                if(auraMode)extent=Max(extent,1.55f);
                float bound=s.Radius*extent;
                int top=Math.Max(band*32,(int)(s.Y-bound));
                int bottom=Math.Min(Math.Min(h,band*32+32),(int)(s.Y+bound)+1);
                if(top>=bottom)continue;
                int left=Math.Max(0,(int)(s.X-bound)),right=Math.Min(w,(int)(s.X+bound)+1);
                float inv=1/s.Radius;
                for(int y=top;y<bottom;y++)
                for(int x=left;x<right;x++)
                {
                    int p=y*w+x;
                    if(mask?[p]==255)continue;
                    float u=(x-s.X)*inv,v=(y-s.Y)*inv;
                    if(u*u+v*v>extent*extent)continue;
                    float a=(u*s.C+v*s.S)*s.Stretch,b=v*s.C-u*s.S;
                    if(organic)a+=s.Curl*(b*b-.23f);
                    float shade=1,opacity;
                    Vector3 material=Vector3.One;
                    if(s.Photo is {} photo){
                        if(leaf||petal){
                            b+=a*(s.Tilt*a+s.Curl*b)*.55f;
                            a*=1+s.Tilt*Sin(3*b)*.64f;
                        }
                        float perspective=1+s.Tilt*b;
                        var sample=photo.Read(a*perspective,b*perspective,s.Lod);
                        opacity=sample.W;
                        if(opacity<.002f)continue;
                        var albedo=new Vector3(sample.X,sample.Y,sample.Z)/opacity;
                        if(mode==Maple && variant==2)albedo=Vector3.Lerp(albedo,new Vector3(albedo.X,.68f*albedo.X,.13f*albedo.X),.3f);
                        material=space.FromDisplay(albedo);
                        if(!leaf&&!petal)shade=1+.16f*Sin(a*3.2f+b*s.Curl*8)*s.Tilt*5;
                    }else opacity=kernel==null?ParticleShape(mode,a,b,s.Softness,s.Light,variant,out shade):kernel.At(a,b,out shade);
                    if(s.Photo==null && kernel==null && s.Radius<6 && opacity>0 && opacity<1){
                        float d=.27f*inv;
                        float lo=ParticleShape(mode,a-d,b+d,s.Softness,s.Light,variant,out _);
                        float hi=ParticleShape(mode,a+d,b-d,s.Softness,s.Light,variant,out _);
                        opacity=(2*opacity+lo+hi)*.25f;
                    }
                    if(auraMode){
                        // A soft colored aura keeps vector-like fantasy sprites from reading as flat stickers.
                        float h=a*a/(s.Stretch*s.Stretch)+b*b;
                        float halo=(additive?.13f:.055f)*Exp(-4.5f*h)*(1-.55f*Min(1,opacity));
                        opacity=Max(opacity,halo);
                    }
                    float alpha=Min(1,s.Opacity*opacity*Weight(mask,p));
                    if(alpha<=0)continue;
                    bool procedural=s.Photo==null && kernel==null;
                    float tex=0,core=0;
                    if(procedural){
                        unchecked{
                            int grainSeed=(int)(s.X*73+s.Y*191+s.Radius*7919+(int)mode*131) + variant*97;
                            tex=Noise((int)(u*19), (int)(v*19), grainSeed)*.62f+
                                Noise((int)(u*47)+11, (int)(v*47)-7, grainSeed+37)*.38f;
                        }
                        core=Smooth(opacity*1.25f);
                    }
                    if(field!=null){
                        float surface=field.At((x+.5f)/w,(y+.5f)/h);
                        float visible=Smooth(.5f+(s.Z-surface)*10);
                        alpha*=Mix(1,visible,Min(1,spatial*1.38f));
                        if(alpha<.0001f)continue;
                    }
                    float incidence=s.Key.X*u+s.Key.Y*v;
                    float relief=(solid||s.Photo!=null)?Math.Clamp(1+incidence*1.45f,.52f,1.65f):1;
                    if(s.Photo!=null && mode is Ginkgo or Maple && variant==2)
                        relief*=1+.37f*Max(0,1-opacity)+.21f*Max(0,1-Abs(a*3));
                    // Project the key onto each sprite's folded surface in its own frame.
                    float lampSide=u*s.LampDir.X+v*s.LampDir.Y;
                    if(leaf||petal){
                        float rib=a+.21f*s.Curl*b;
                        float nx=leaf?.32f*rib/Sqrt(.018f+rib*rib)+.17f*a:-.62f*a;
                        float ny=leaf?.22f*b:-.55f*b;
                        nx+=s.Curl*b+1.55f*s.Tilt;
                        ny+=s.Curl*a-.86f*s.Curl;
                        var tilt=new Vector2(nx*s.C-ny*s.S,nx*s.S+ny*s.C);
                        float facing=1/Sqrt(1+tilt.LengthSquared());
                        float fold=Vector2.Dot(tilt,s.Key)*facing;
                        shade*=Math.Clamp(.38f+.62f*facing+1.45f*fold,.57f,1.38f);
                        lampSide=.32f*lampSide+1.28f*Vector2.Dot(tilt,s.LampDir)*facing;
                    }
                    var color=material*s.Color*(shade*(.70f+.85f*s.Light)*relief);
                    if(procedural){
                        // Multi-scale texture and a hot core make flat vector shapes read as lit material.
                        if(additive){
                            color*=.86f+.26f*core;
                            color=Vector3.Lerp(color,new Vector3(1f),.06f*core);
                            color*=1+.10f*tex*core;
                        }else{
                            color*=1+.10f*tex;
                            color+=new Vector3(.05f,.046f,.04f)*core*.65f;
                        }
                    }
                    if(solid||s.Photo!=null){
                        float rim=Max(0,incidence)*(.23f+.57f*(1-Min(1,opacity)));
                        if(s.Photo!=null){
                            float wrap=(1-Min(1,opacity))*Math.Clamp(scene.Ambient*.01f,0,1);
                            var bounce=space.Read(basis,3*p);
                            float transmission=petal?.13f:leaf?.055f:0;
                            float through=transmission*Math.Clamp(scene.Ambient*.01f,0,1)*(.45f+.55f*Min(1,a*a+b*b));
                            color=Vector3.Lerp(color,bounce,.24f*wrap+through);
                            color+=bounce*(wrap*.28f*Max(0,incidence));
                            rim*=.46f;
                        }
                        color+=new Vector3(rim,rim*.94f,rim*.85f);
                        if(s.Photo==null && mode==Sakura)color*=new Vector3(1,.68f+.32f*Smooth(.46f-b),.8f+.2f*Smooth(.46f-b));
                        if(s.Photo==null && mode==Maple)color*=new Vector3(1,.65f+.67f*Smooth(.54f+a),1);
                    }
                    if(s.LampPower>0){
                        float thin=(petal?.29f:leaf?.15f:0)*Max(0,-lampSide);
                        float gain=s.LampPower*(luminous?.12f:1)*Math.Clamp(.52f+.86f*lampSide+thin,-.13f,1.55f);
                        var g=lamp.Tint*gain;
                        var baseColor=Vector3.Clamp(color,Vector3.Zero,Vector3.One);
                        color+=(Vector3.One-baseColor)*baseColor*g/(Vector3.One+baseColor*g);
                    }
                    for(int c=0;c<3;c++)
                    {
                        int i=p*3+c;
                        float channel=space.Decode(c,pixels[i]);
                        float val=luminous?channel+(1-channel)*Min(1,alpha*color[c]):Mix(channel,color[c],alpha);
                        pixels[i]=space.Encode(c,val);
                    }
                }
            }
        });
    }

    private static Vector3 ParticleColor(SpaceEffect mode,float t)=>mode switch
    {
        Crescent or Lantern=>new(1,.26f+.54f*t,.047f),
        Prism or Confetti=>new(.5f+.49f*Cos(t*6),.5f+.49f*Cos(t*6+2),.5f+.49f*Cos(t*6+4)),
        Rose=>new(.95f,.008f+.07f*t,.025f+.12f*t),
        Lotus=>new(1,.19f+.5f*t,.64f+.25f*t),
        Music or CrossSpark=>new(1,.69f+.28f*t,.32f+.65f*t),
        Ice or Ring=>new(.2f+.6f*t,.85f,1),
        Galaxy or Rune=>new(.3f+.5f*t,.2f+.38f*t,1),
        Snow or Feather or Dandelion=>new(.76f+.24f*t,.9f,1),
        Maple=>new(.53f+.42f*t,.012f+.29f*t*t,.005f+.012f*(1-t)),
        Sakura=>new(.99f,.43f+.41f*t,.60f+.31f*t),
        Ginkgo or Foil=>new(1,.4f+.47f*t,.038f+.17f*t),
        Bamboo=>new(.085f+.18f*t,.23f+.23f*t,.033f),
        Rain or Meteor or Diamond=>new(.4f+.34f*t,.72f,1),
        Firefly=>new(.6f+.4f*t,1,.21f),
        Ember=>new(1,.12f+.43f*t,.013f),
        Twinkle=>new(1,.86f,.54f+.44f*t),
        Bubble or Bokeh=>t<.33f?new(.32f,.83f,1):t<.66f?new(1,.48f,.59f):new(1,.81f,.42f),
        Butterfly=>new(.05f,.34f+.41f*t,1),
        Heart=>new(1,.085f+.3f*t,.24f+.24f*t),
        Pine or Clover or Willow or Grass=>new(.12f+.23f*t,.54f,.08f),
        Lightning or Hex or Hail or Sleet or Crystal or Dew or Drizzle=>new(.38f,.75f,1),
        Dragonfly or Aurora or Fairy or Portal=>new(.08f,.96f,.72f),
        Orbit or Moth or Sigil or Halo=>new(.58f,.35f,1),
        Sunflower or Crown or Beam or Flare or StarDust=>new(1,.68f+.22f*t,.24f),
        Peach=>new(1,.38f,.5f),
        Firework or Balloon or Streamer or Pentagram=>new(.52f+.46f*Cos(t*6),.53f+.45f*Cos(t*6+2),.54f+.44f*Cos(t*6+4)),
        _=>Vector3.One
    };

    private static float ParticleShape(SpaceEffect mode,float x,float y,float soft,float light,int variant,out float shade)
    {
        float Edge(float signed)=>Smooth(.5f+signed/soft);
        if(mode==Maple)return MapleBlade(x,y,soft,variant,out shade);
        if(mode==Sakura)return Cherry(x,y,soft,variant,out shade);
        if(mode==Snow)return Frost(x,y,soft,variant,out shade);
        if(variant!=0)
            return AlternateShape(mode,x,y,soft,variant==2,out shade);
        float ax=Abs(x),ay=Abs(y),r2=x*x+y*y,r=Sqrt(r2);
        float theta=Atan2(y,x);
        float petals(int n)=>.5f+.5f*Cos(theta*n);
        float oval(float u,float v)=>Edge(1-u*u-v*v);
        shade=1;
        switch(mode)
        {
            case Crescent:return Edge(.85f-r)*Edge(Sqrt((x-.36f)*(x-.36f)+(y+.17f)*(y+.17f))-.71f);
            case Prism:return Edge(.06f-Abs(Max(y-.42f,.866f*ax-.5f*y-.42f)));
            case Rose:shade=.58f+.37f*Abs(Sin(5*x+y))+.17f*y;return Edge(.69f+.14f*Cos(Atan2(y,x)*3)-r);
            case Lotus:shade=.72f+.26f*Cos(Atan2(y,x)*8);return Edge(.64f+.25f*Cos(Atan2(y,x)*8)-r);
            case Music:return Max(Edge(.27f-Sqrt((x+.27f)*(x+.27f)+(y-.47f)*(y-.47f))),Max(Edge(.082f-ax)*Edge(.58f-ay),Edge(.11f-Abs(y+.56f-.6f*x))*Edge(x)*Edge(.48f-x)));
            case Confetti:return Edge(.32f-ax)*Edge(.78f-ay);
            case Rune:return Max(Edge(.03f-Min(Abs(r-.85f),Abs(r-.70f))),Edge(.026f-Abs(Max(ay-.34f,.866f*ax-.5f*ay-.34f))));
            case Ice:shade=x>0?1:.58f;return Edge(.92f-2.8f*ax-ay);
            case Ring:return Exp(-Abs(r-.74f)*22)*.9f;
            case Galaxy:return (.4f+.6f*Pow(Abs(Cos(Atan2(y,x)+r*6)),4))*(1-r);
            case CrossSpark:return Edge(.05f-Min(ax,Abs(.5f*x+.866f*y)))*(1-r)+Edge(.05f-Abs(.5f*x-.866f*y))*(1-r);
            case Lantern:shade=.45f+1.3f*(1-r);return Max(Edge(.65f-ax-.23f*ay)*Edge(.72f-ay),Edge(.065f-ax)*Edge(.96f-ay));
            case StarDust:return Exp(-9*r2)+.3f*Exp(-3*r);
            case Aurora:return .54f*Exp(-Abs(y-.31f*Sin(4*x))*5)*(1-ax)*(.7f+.3f*Cos(x*31));
            case Flare:return Exp(-20*r2)+.54f*Exp(-40*ay)*(1-ax);
            case Halo:return .58f*Edge(.045f-Abs(r-.7f))+.28f*Edge(.022f-Abs(r-.52f));
            case Beam:return .42f*Exp(-ax*5/(1.1f+y))*(1-r2);
            case Comet:return Exp(-8*Abs(y))*Pow(Max(0,1-Abs(x+.5f)*.66f),3);
            case Sparkle:return Edge(.88f-Pow(Sqrt(ax)+Sqrt(ay),2));
            case Orb:return .72f*Exp(-3*r2)+.3f*Edge(.04f-Abs(r-.6f));
            case Sleet:return Edge(.06f-Abs(x-.27f*y))*Edge(.79f-ay)*(.5f+.45f*y);
            case Hail:shade=1-.45f*y;return Edge(.58f-r);
            case Drizzle:return .5f*Edge(.035f-ax)*(1-ay);
            case Cloud:return .24f*Max(0,1-r2)*(.8f+.2f*Sin(6*x+3*y));
            case Grass:return Edge(.12f-Abs(x-.26f*y*y)-.1f*ay)*Edge(.9f-ay);
            case Pine:return Edge(.065f-Abs(ax-.24f*(1+y)))*Edge(.8f-ay);
            case Clover:return Edge(.5f+.33f*Cos(theta*4)-r);
            case Daisy:shade=r<.19f?.5f:1;return Edge(.22f+.63f*petals(13)-r);
            case Peach:return Edge(.65f+.18f*Cos(theta*5)-r);
            case Willow:return Edge(.22f*(1-r2)-Abs(x-.21f*Sin(3*y)));
            case Dew:return .36f*oval(x*1.4f,y*1.1f)+.6f*oval((x+.23f)*6,(y+.28f)*6);
            case Sunflower:shade=r<.38f?.15f:1;return Edge(.54f+.36f*petals(19)-r);
            case Dragonfly:return Max(Edge(.05f-ax)*Edge(.78f-ay),oval((ax-.46f)*2.4f,(ay-.17f)*8));
            case Moth:return Edge(.76f-r)*Edge(.52f*ax+.12f-Abs(y+.23f*ax));
            case Fairy:return .63f*oval((ax-.36f)*3.7f,(y+.7f*ax)*2);
            case Hex:return Edge(.035f-Abs(Max(ay,.866f*ax+.5f*ay)-.71f));
            case Lightning:return Exp(-35*Abs(x-.18f*Sin(8*y)-.08f*Sin(21*y)))*(1-ay);
            case Portal:return Exp(-28*Abs(r-.68f-.06f*Sin(14*theta)))+.3f*Exp(-10*Abs(r-.64f));
            case Crystal:shade=x>0?.95f:.54f;return Edge(.34f-ax)*Edge(.89f-ay-ax);
            case Orbit:return Edge(.022f-Abs(Sqrt(x*x+6*y*y)-.87f))*(.5f+.5f*x);
            case Sigil:return Max(Edge(.025f-Abs(r-.8f)),Edge(.025f-Abs(ax+.45f*ay-.37f)));
            case Crown:return Edge(.76f-ax)*Edge(.5f-y)*Edge(y+.45f*Cos(x*8)+.16f);
            case Balloon:shade=.78f-.3f*x;return Max(oval(x*1.97f,(y+.23f)*1.65f),Edge(.02f-ax)*Edge(y));
            case Streamer:return Edge(.09f-Abs(x-.25f*Sin(8*y)))*Edge(.88f-ay);
            case Firework:return Edge(.035f-r*Abs(Sin(theta*12)))*Edge(.89f-r)*Edge(r-.18f);
            case Pentagram:return Edge(.53f+.31f*Cos(theta*5)-r);
            case Ginkgo:
                float gy=.45f-y,gphi=Atan2(ax,gy);
                shade=.85f+.12f*Cos(27*gphi)+.14f*x;
                return Max(Edge(.022f-ax)*Edge(y-.4f)*Edge(.9f-y),
                    Edge(Min(1.10f+.035f*Cos(gphi*31)-.18f*Exp(-60*gphi*gphi)-Sqrt(x*x+gy*gy),gy-ax*.93f)));
            case Bamboo:
                float bend=x+.14f*(1-y*y);
                shade=.76f+.4f*Edge(bend);
                return Edge(.16f*(1-1.16f*y*y)-Abs(bend));
            case Rain:
                return Edge(.023f-ax)*(.3f+.7f*(1-ay))*.78f;
            case Firefly:
                shade=1.5f+light;
                return Exp(-6*r2)*.47f+Edge(.14f-r);
            case Ember:
                shade=1.6f+light;
                return Edge(.14f-ax-.124f*ay)*Edge(.9f-ay)+.37f*Exp(-9*r2);
            case Twinkle:
                shade=1.45f+light;
                return Min(1,Exp(-9*r2)+Edge(.085f*(1-r)-Min(ax,ay))*(1-r));
            case Foil:
                shade=.58f+.78f*Edge(x+.27f*y);
                return Edge(Min(.74f-ay,.38f-Abs(x+.14f*y)));
            case Bokeh:
                return .24f*Edge(.79f-r)+.16f*Exp(-100*(r-.74f)*(r-.74f));
            case Butterfly:
                float wing=Min((ax-.54f)*(ax-.54f)*5+(y+.8f*ax-.12f)*(y+.8f*ax-.12f)*13,
                    (ax-.32f)*(ax-.32f)*12+(y-.32f)*(y-.32f)*11);
                shade=.13f+Edge(.78f-wing)*(.76f+.23f*Cos(11*Atan2(y,ax)));
                return Max(Edge(1-wing),Edge(.035f-ax)*Edge(.44f-ay));
            case Bubble:
                return .48f*Edge(.049f-Abs(r-.80f))+.94f*Exp(-115*((x+.40f)*(x+.40f)+(y+.52f)*(y+.52f)))+.085f*(1-r);
            case Meteor:
                shade=1.3f+light;
                return Edge(.017f-ax)*Edge(y+.77f)*(1-y)*.52f+Exp(-120*(x*x+(y+.73f)*(y+.73f)));
            case Diamond:
                shade=.44f+.56f*Edge(x)+.51f*Edge(-y-.65f*x);
                return Edge(.90f-ay-ax*1.87f);
            case Feather:
                float stem=x-.18f*(1-y*y);
                shade=.79f+.24f*Edge(stem)+.1f*Cos(52*(y+Abs(stem)));
                return Max(Edge(.02f-Abs(stem))*Edge(.93f-ay),
                    Edge(.29f*(1-1.33f*y*y)-Abs(stem)-.04f*Sin(36*(y+Abs(stem))))*Edge(.61f-y));
            case Heart:
                return Edge(.54f-r+.56f*ax-.32f*y)*Edge(y+.32f+1.27f*ax);
            default:
                float head=Sqrt(x*x+(y+.31f)*(y+.31f));
                return Max(Edge(.016f-Abs(x-.14f*(y+.31f)))*Edge(y+.31f)*Edge(.80f-y),
                    Edge(.51f-head)*(.2f+.65f*Edge(.022f-Abs(Sin(13*Atan2(y+.31f,x)))*head)));
        }
    }
}
