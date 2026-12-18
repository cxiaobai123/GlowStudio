namespace CaptureOneGlow;

internal readonly record struct GlowOptics(double Exposure, double Tint, double Dispersion,
    double? StarLength, double Angle, int StarAxes, double Anamorphic,
    double BlackProtection=0, double ColorGuard=0);
internal enum SpaceEffect { None, Heat, Airflow, Slash, Snow, Maple, Sakura, Ginkgo, Bamboo, Rain,
    Firefly, Ember, Twinkle, Foil, Bokeh, Butterfly, Bubble, Meteor, Diamond, Feather, Heart, Dandelion, Crescent, Prism, Rose, Lotus, Music, Confetti, Rune, Ice, Ring, Galaxy, CrossSpark, Lantern, StarDust, Aurora, Flare, Halo, Beam, Comet, Sparkle, Orb, Sleet, Hail, Drizzle, Cloud, Grass, Pine, Clover, Daisy, Peach, Willow, Dew, Sunflower, Dragonfly, Moth, Fairy, Hex, Lightning, Portal, Crystal, Orbit, Sigil, Crown, Balloon, Streamer, Firework, Pentagram }
internal enum LensEffect { None, Film, Ccd, BlueHour, Crt, Pixelate, Wind, Shatter }
internal enum Inspection { None, Texture, Saturation, ColorCast, Clipping, LowFrequency, HighFrequency, Mask }

internal readonly record struct SpaceSettings(SpaceEffect Mode, double Amount, double Range, double Angle,
    double Feather, double Light, double X, double Y, string? Path = null,
    int Density = 0, int ParticleSize = 0, int Pattern = 0,int Variant=0,MaskEdit[]? LocalMask=null,bool Hidden=false,SpaceSettings[]? Others=null,int Slot=0,FxScene Scene=default)
{
    internal bool NeedsPeople => Enabled && Scene.NeedsPeople || Others?.Any(s=>s.Enabled && s.Scene.NeedsPeople)==true;
    internal bool Enabled => Mode!=SpaceEffect.None && Amount>0 && !Hidden;
    internal bool Active => Enabled || Others?.Any(s=>s.Enabled)==true;
    internal SpaceSettings Flat()=>this with {Others=null,Slot=0};
    internal List<SpaceSettings> Layers(){
        var rows=Others?.ToList()??[];
        rows.Insert(Math.Clamp(Slot,0,rows.Count),Flat());return rows;
    }
    internal SpaceSettings Neutral(){
        var layers=Layers().Select(v=>v.Flat() with {LocalMask=null,X=.5,Y=.5,Path=null,Scene=v.Scene.Neutral()}).ToList();
        return Pack(layers,Slot);
    }
    internal static SpaceSettings Pack(List<SpaceSettings> rows,int slot){
        if(rows.Count==0)return default;
        slot=Math.Clamp(slot,0,rows.Count-1);
        return rows[slot].Flat() with {Slot=slot,Others=rows.Count==1?null:rows.Where((_,i)=>i!=slot).Select(s=>s.Flat()).ToArray()};
    }
}

internal readonly record struct LensSettings(LensEffect Mode, double Amount, double Scale, double Angle,
    double Grain, double Vignette, double Halation, double Dispersion, int Seed, int Fill=0, int Temperature=0, int Spread=0, MaskPoint? LightAt=null,bool FlatFill=false)
{
    internal bool Active => Mode != LensEffect.None && Amount > 0 ||
        Fill > 0 || Grain > 0 || Vignette > 0 || Halation > 0 || Dispersion > 0;
}

internal readonly record struct PortraitSettings(double Soften, double Sharpen, double Dodge, double Burn,
    double Radius, bool PaintOnly, double Neutral, double Heal, double Contrast, double Feather)
{
    internal bool Active => Soften > 0 || Sharpen > 0 || Dodge > 0 || Burn > 0 ||
        Neutral != 0 || Heal > 0 || Contrast != 0;
}

internal static partial class PhotoEffects
{
    // The image under the adjustment stack. Also used by subsequent AI passes and light previews.
    internal static ushort[] PrepareBase(ushort[] source, int width, int height, RegionMask? regions, RgbSpace space,
        byte[]? mask, CancellationToken token)
    {
        if (regions is { Repairs.Length: > 0 })
            source = RemovalPatch.Composite(source, width, height, regions.Repairs, space, token);
        if (regions is { Layers.Length: > 0 })
            source = Compose(source, width, height, regions, space, mask, token);
        return source;
    }

    internal static ushort[] Render(ushort[] source, int width, int height, BloomSettings settings, byte[]? mask = null,
        bool blockEmission = false, CancellationToken token = default, int orientation = 1, RegionMask? regions = null,
        bool includeRegionTone = true, RgbSpace? space = null)
    {
        space ??= RgbSpace.Srgb;
        bool needsDisplayCoordinates = regions is { Layers.Length: > 0 } or { Repairs.Length: > 0 } or { HasLooks: true } || settings.Space.Active || settings.Lens.Active || settings.Portrait.Active ||
            settings.Optics != default || (settings.HasGlow && regions?.LimitsGlow == true) ||
            (settings.Color.Active && settings.Color.FaceProtection > 0 && regions?.Face != null);
        if (needsDisplayCoordinates && orientation is >= 2 and <= 8)
        {
            var rgb = Reorient(source, width, height, 3, orientation);
            var coverage = mask == null ? null : Reorient(mask, width, height, 1, orientation);
            int w = orientation >= 5 ? height : width, h = orientation >= 5 ? width : height;
            var result = Render(rgb, w, h, settings, coverage, blockEmission, token, regions: regions,
                includeRegionTone: includeRegionTone, space: space);
            int inverse = orientation == 6 ? 8 : orientation == 8 ? 6 : orientation;
            return Reorient(result, w, h, 3, inverse);
        }

        source = PrepareBase(source, width, height, regions, space, mask, token);
        return AdjustBase(source,width,height,settings,mask,blockEmission,token,regions,includeRegionTone,space,orientation);
    }

    internal static ushort[] AdjustBase(ushort[] source,int width,int height,BloomSettings settings,byte[]? mask,
        bool blockEmission,CancellationToken token,RegionMask? regions,bool includeRegionTone,RgbSpace space,int orientation=1)
    {
        var pixels = source;
        if (settings.HasGlow)
        {
            var (destination, emission) = regions?.GlowMasks(width, height, mask, blockEmission, token)
                ?? (mask, blockEmission ? mask : null);
            pixels = Bloom.Render(source, width, height, settings, token, destination, emissionProtection: emission, space: space);
        }
        var options = new ParallelOptions { CancellationToken = token };
        // Mix each module against its own input. Never fade an earlier module or the AI base.
        void Blend(ushort[] next,double? level)
        {
            if(ReferenceEquals(next,pixels)) return;
            float amount=(float)SectionMix.Level(level);
            if(amount!=1) Parallel.For(0, height, options, y =>
            {
                int first = y * width * 3;
                for (int i = first; i < first + width * 3; i++) next[i] = Q(Mix(pixels[i], next[i], amount));
            });
            pixels=next;
        }
        var levels=settings.Mix;
        PhotoDepth? depth=null;
        StudioLight lamp=default;
        var lens=settings.Lens;
        if(settings.StudioActive){
            depth=PhotoDepth.Get(source,width,height,space,token);
            lamp=StudioLight.Create(lens,SectionMix.Level(levels.Lens),width,height,space);
            pixels=Illuminate(pixels,source,width,height,lamp,depth,regions,mask,space,options);
            lens=lens with {Fill=0};
        }
        var environment=lamp.Power>0?pixels:source;
        if (settings.Space.Active && SectionMix.Level(levels.Space)>0)
        {
            byte[]? people=null, centralSolid=null, centralSoftFg=null, centralSoftMid=null;
            foreach(var layer in settings.Space.Layers()){
                if(!layer.Enabled)continue;
                var local=layer.LocalMask is {Length:>0} edits?MaskRaster.Render(new ProtectionMask(edits,false),width,height,cancellationToken:token):null;
                if(local!=null && mask!=null)for(int i=0;i<local.Length;i++)local[i]=Math.Max(local[i],mask[i]);
                if(layer.Scene.NeedsPeople && regions is not {PendingPeople:false})continue;
                if(layer.Scene.NeedsPeople || layer.Scene.Zone is {Length:>=3}){
                    local??=mask?.ToArray()??new byte[width*height];
                    if(layer.Scene.Occlusion!=ParticleOcclusion.Legacy){
                        if(layer.Scene.Protect){
                            people??=FxScene.PeopleMask(regions!,width,height,token);
                            FxScene.Union(local,people);
                        }else{
                            int owner=regions!.CentralPerson();
                            if(owner>0){
                                if(layer.Scene.Occlusion==ParticleOcclusion.Background){
                                    centralSolid??=FxScene.PeopleMask(regions,width,height,token,owner);
                                    FxScene.Union(local,centralSolid);
                                }else if(layer.Scene.Occlusion==ParticleOcclusion.Foreground){
                                    centralSoftFg??=FxScene.CentralEmphasisMask(regions,width,height,token,owner,ParticleOcclusion.Foreground);
                                    FxScene.Union(local,centralSoftFg);
                                }else{
                                    centralSoftMid??=FxScene.CentralEmphasisMask(regions,width,height,token,owner,ParticleOcclusion.Midground);
                                    FxScene.Union(local,centralSoftMid);
                                }
                            }
                        }
                    }else if(layer.Scene.HidePeople){
                        people??=FxScene.PeopleMask(regions!,width,height,token);
                        FxScene.Union(local,people);
                    }
                    if(layer.Scene.Exclude is {Area:not GlowArea.Whole} key){
                        if(key.Owner>regions!.People)continue;
                        var part=regions.SampleArea(key.Area,width,height,token,key.Owner);
                        if(part==null || !part.Any(a=>a>0))continue;
                        FxScene.Union(local,part);
                    }
                    if(layer.Scene.Zone is {Length:>=3} zone)FxScene.Clip(local,zone,width,height,token);
                }
                bool useDepth= (layer.Scene.Depth??80)>0;
                if(useDepth)depth??=PhotoDepth.Get(source,width,height,space,token);
                Blend(RenderSpace(pixels,width,height,layer,local??mask,options,space,
                    useDepth?depth:null,regions,environment,levels.FxFocus??50,lamp),levels.Space);
            }
        }
        if (lens.Active && SectionMix.Level(levels.Lens)>0)
            Blend(RenderLens(pixels, width, height, lens, mask, options, space),levels.Lens);
        if (settings.Portrait.Active && SectionMix.Level(levels.Portrait)>0)
            Blend(RenderPortrait(pixels, width, height, settings.Portrait, mask, options, space),levels.Portrait);
        double strength=SectionMix.Level(levels.Local);
        if (includeRegionTone && strength>0 && regions!=null && (regions.Person!=default || regions.Background!=default))
            pixels = regions.WithStrength(strength).Apply(pixels, width, height, orientation, mask, token, space);
        if (includeRegionTone && strength>0 && regions is { HasLooks: true })
        {
            // Broad edits first, then finer masks. Never let a local light spill outside its destination.
            foreach (var area in new[] { GlowArea.Background, GlowArea.Person, GlowArea.Clothes, GlowArea.Hair, GlowArea.Face })
            foreach (var (key, look) in regions.Looks)
            {
                if (key.Area != area || !look.Active) continue;
                var local = regions with { GlowTarget = area };
                var (destination, emission) = local.GlowMasks(width, height, mask, blockEmission, token, key.Owner);
                if (look.Glow > 0)
                {
                    var glowSettings = new BloomSettings(look.Glow, look.Radius, look.Threshold, .55, 1, .7, PresetAmount: strength);
                    pixels = Bloom.Render(pixels, width, height, glowSettings, token, destination,
                        emissionProtection: emission, space: space);
                }
                pixels = look.Color.Apply(pixels, width, height, strength, destination, null, token, space);
            }
        }
        return settings.Color.Apply(pixels, width, height, SectionMix.Level(levels.Color), mask, regions, token, space);
    }

    internal static T[] Reorient<T>(T[] source, int width, int height, int channels, int orientation)
    {
        var result = new T[source.Length];
        int outputWidth = orientation >= 5 ? height : width;
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                var (a, b) = orientation switch
                {
                    2 => (width - 1 - x, y), 3 => (width - 1 - x, height - 1 - y),
                    4 => (x, height - 1 - y), 5 => (y, x), 6 => (height - 1 - y, x),
                    7 => (height - 1 - y, width - 1 - x), 8 => (y, width - 1 - x), _ => (x, y)
                };
                int from = (y * width + x) * channels, to = (b * outputWidth + a) * channels;
                for (int c = 0; c < channels; c++) result[to + c] = source[from + c];
            }
        });
        return result;
    }

    internal static ushort[] SpaceMap(int w, int h, SpaceSettings settings, byte[]? mask) =>
        RenderSpace(null, w, h, settings, mask, new ParallelOptions());

    internal static ushort[] RenderSpace(ushort[]? source, int w, int h, SpaceSettings s, byte[]? mask,
        ParallelOptions options, RgbSpace? space = null,PhotoDepth? depth=null,RegionMask? regions=null,ushort[]? basis=null,int focusMix=50,StudioLight lamp=default)
    {
        var output = source == null ? new ushort[checked(w * h * 3)] : (ushort[])source.Clone();
        if (source == null) Array.Fill(output, (ushort)32768);
        if (s.Mode >= SpaceEffect.Snow)
        {
            if (source!=null) RenderParticles(output,w,h,s,mask,options,space??RgbSpace.Srgb,depth,regions,basis??source,focusMix,lamp);
            return output;
        }
        float size = Math.Min(w, h), range = Math.Max(1, size * F(s.Range, .03, .9));
        float cx = F(s.X, 0, 1) * (w - 1), cy = F(s.Y, 0, 1) * (h - 1);
        float angle = (float)(s.Angle * Math.PI / 180), ax = MathF.Cos(angle), ay = MathF.Sin(angle);
        float amount = F(s.Amount, 0, 1), edge = F(s.Feather, .05, 1), light = F(s.Light, 0, 1);
        var points = DecodePath(s.Path);
        float focus=depth?.Focus(regions,s.Scene.Focus)??.5f;
        float spatial=depth==null?0:Math.Clamp((s.Scene.Depth??80)*.01f,0,1);
        float surface=depth?.At((float)s.X,(float)s.Y)??focus;
        float plane=s.Scene.Plane switch{1=>.24f,2=>focus+.045f,3=>1.04f,_=>surface+.075f};
        float fuzz=Math.Abs(plane-focus)*spatial;
        range*=Math.Clamp(1+spatial*.42f*(plane-.5f),.76f,1.25f);
        int resolution = Math.Clamp((int)(size*.18f),96,320);
        float[]? field = points.Length > 1 ? new float[resolution * resolution] : null;
        float[]? fieldDistance = field == null ? null : new float[field.Length];
        if (field != null)
        {
            Parallel.For(0, resolution, options, row =>
            {
                for (int column = 0; column < resolution; column++)
                {
                    int index = row * resolution + column;
                    float distance = PathDistance(points,
                        column * (w - 1f) / (resolution - 1), row * (h - 1f) / (resolution - 1), w, h);
                    field[index] = distance;
                    fieldDistance![index] = Math.Abs(distance);
                }
            });
        }
        Parallel.For(0, h, options, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x, i = p * 3;
                float opacity = Weight(mask, p);
                if (opacity == 0) continue;
                float dx = x - cx, dy = y - cy, along = dx * ax + dy * ay;
                float across = dy * ax - dx * ay;
                float normal = across;
                float distance = s.Mode == SpaceEffect.Heat ? MathF.Sqrt(dx * dx + dy * dy) :
                    MathF.Sqrt(along * along * .45f + across * across * 3);
                if (field != null)
                {
                    float fx = x * (resolution - 1f) / Math.Max(1, w - 1), fy = y * (resolution - 1f) / Math.Max(1, h - 1);
                    normal = FieldAt(field, resolution, fx, fy);
                    distance = FieldAt(fieldDistance!, resolution, fx, fy);
                }
                float fade = 1 - Smooth((distance / range - (1 - edge)) / edge);
                if (fade <= 0) continue;
                if(depth!=null){
                    float z=depth.At((x+.5f)/w,(y+.5f)/h);
                    opacity*=Mix(1,Smooth(.5f+(plane-z)*10),Math.Min(1,spatial*1.38f));
                    if(opacity<.0001f)continue;
                }
                float t=along/range;
                if(s.Mode==SpaceEffect.Slash){
                    if(s.Variant==1)normal=MathF.Abs(normal)-range*(.115f+.04f*MathF.Cos(3*t));
                    if(s.Variant==2)normal-=range*(.23f*t*t-.12f);
                }
                float wave = s.Mode switch
                {
                    SpaceEffect.Heat => (MathF.Sin(dy / size * 92) + .45f * MathF.Sin((dx + dy) / size * 173) + .22f * Turbulence(dx / size * 90f, dy / size * 75f)) * .55f,
                    SpaceEffect.Airflow => (MathF.Sin(normal / range * 16 + along / size * 10) + .30f * MathF.Sin(normal / range * 41 - along / size * 23 + 1.7f * MathF.Sin(along / size * 8))) * .80f,
                    _ => MathF.Tanh(normal / Math.Max(1, range * .06f)) * MathF.Exp(-Math.Abs(normal) / (range * .18f)) * (.92f + .08f * MathF.Sin(along / size * 60f))
                };
                if(s.Variant==1)wave=s.Mode switch{
                    SpaceEffect.Heat=>(MathF.Sin(distance/range*32)+.18f*MathF.Sin(distance/range*71+2*MathF.Sin(along/range*13)))*MathF.Min(1,distance/range*6),
                    SpaceEffect.Airflow=>(MathF.Sin(normal/range*37+5*MathF.Sin(4*t))+.22f*MathF.Sin(normal/range*74-t*5))*.68f,
                    _=>wave*MathF.Sign(across)};
                if(s.Variant==2)wave=s.Mode switch{
                    SpaceEffect.Heat=>MathF.Sin(7*MathF.Atan2(across,along)+distance/range*21+.7f*MathF.Sin(distance/range*44))*MathF.Min(1,distance/range*9),
                    SpaceEffect.Airflow=>(MathF.Tanh(normal/range*9)*MathF.Cos(t*9)+.20f*MathF.Sin(normal/range*31+t*13))*MathF.Exp(-MathF.Abs(normal)/range*3),
                    _=>wave};
                float offset = wave * amount * fade * size * .045f/(1+1.6f*fuzz);
                if (source == null)
                {
                    output[i] = Q(32768 - ay * offset / size * opacity * 65535);
                    output[i + 1] = Q(32768 + ax * offset / size * opacity * 65535);
                    continue;
                }
                float glint = MathF.Pow(.5f + .5f * MathF.Sin(along / size * 54f + normal / MathF.Max(1, range) * 7f), 8f);
                float shine = s.Mode == SpaceEffect.Slash
                    ? (.56f*MathF.Exp(-Math.Abs(normal)/(range*(.013f+.047f*fuzz)))+
                        .34f*MathF.Exp(-Math.Abs(normal)/(range*(.071f+.10f*fuzz)))+
                        .26f*glint*MathF.Exp(-Math.Abs(normal)/(range*(.020f+.05f*fuzz))))*fade*light*amount/(1+fuzz)
                    : MathF.Max(0, wave) * fade * light * amount * (s.Mode==SpaceEffect.Heat ? .18f : .15f);
                bool radial=s.Mode==SpaceEffect.Heat && s.Variant!=0 && field==null;
                float length=Math.Max(1,distance);
                float ux=radial?(s.Variant==1?dx:-dy)/length:-ay;
                float uy=radial?(s.Variant==1?dy:dx)/length:ax;
                float reflected=lamp.Power>0?lamp.Sample(x+.5f,y+.5f,out _)*(s.Mode==SpaceEffect.Slash?.08f:.28f):0;
                float sx=x+ux*offset,sy=y+uy*offset;
                if(depth!=null){
                    float front=depth.At((sx+.5f)/w,(sy+.5f)/h);
                    if(front>plane+.05f){sx=x;sy=y;}
                }
                for (int c = 0; c < 3; c++)
                {
                    float sample = Sample(source,w,h,sx,sy,c,space);
                    float channel = (s.Variant==1 && c==2) ? .35f : (s.Variant==2 && c==1) ? .55f : (c == 0 ? .8f : 1f);
                    float tint = s.Mode switch{SpaceEffect.Heat=>c==2?.55f:c==1?.82f:1f,SpaceEffect.Airflow=>c==0?.82f:c==1?.95f:1f,SpaceEffect.Slash=>c==0?.90f:c==1?.97f:1.04f,_=>1f};
                    float strength = MathF.Min(1,shine * channel * tint*(1+reflected*lamp.Tint[c]));
                    if (s.Mode == SpaceEffect.Slash) strength = MathF.Min(1f, strength * 1.85f);
                    output[i + c] = space is { Native: true }
                        ? space.Encode(c, Mix(space.Decode(c, source[i + c]), Mix(sample, 1, strength), opacity))
                        : Q(Mix(source[i + c], Mix(sample, 65535, strength), opacity));
                }
            }
        });
        return output;
    }

    internal static string? EncodePath(IReadOnlyList<MaskPoint> points) => points.Count < 2 ? null :
        string.Join(";", points.Select(p => FormattableString.Invariant($"{p.X:0.00000},{p.Y:0.00000}")));

    internal static MaskPoint[] DecodePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 1000) return [];
        var points = new List<MaskPoint>();
        foreach (string pair in path.Split(';').Take(48))
        {
            var terms = pair.Split(',');
            if (terms.Length != 2 ||
                !double.TryParse(terms[0], System.Globalization.CultureInfo.InvariantCulture, out double x) ||
                !double.TryParse(terms[1], System.Globalization.CultureInfo.InvariantCulture, out double y) ||
                !(x is >= 0 and <= 1 && y is >= 0 and <= 1)) return [];
            points.Add(new MaskPoint(x, y));
        }
        return points.ToArray();
    }

    private static float PathDistance(MaskPoint[] points, float x, float y, int w, int h)
    {
        float closest = float.MaxValue, sign = 1;
        for (int j = 1; j < points.Length; j++)
        {
            float x0 = (float)points[j - 1].X * (w - 1), y0 = (float)points[j - 1].Y * (h - 1);
            float a = (float)points[j].X * (w - 1) - x0, b = (float)points[j].Y * (h - 1) - y0;
            float dx = x - x0, dy = y - y0;
            float t = Math.Clamp((a * dx + b * dy) / Math.Max(.0001f, a * a + b * b), 0, 1);
            float u = dx - t * a, v = dy - t * b, d = u * u + v * v;
            if (d >= closest) continue;
            closest = d;
            sign = MathF.CopySign(1, a * dy - b * dx);
        }
        return MathF.Sqrt(closest) * sign;
    }

    private static float FieldAt(float[] field, int size, float x, float y)
    {
        int left = (int)x, top = (int)y, right = Math.Min(size - 1, left + 1), bottom = Math.Min(size - 1, top + 1);
        return Mix(Mix(field[top * size + left], field[top * size + right], x - left),
            Mix(field[bottom * size + left], field[bottom * size + right], x - left), y - top);
    }

    private static ushort[] RenderLens(ushort[] source, int w, int h, LensSettings s, byte[]? mask, ParallelOptions options, RgbSpace space)
    {
        var output = new ushort[source.Length];
        float size = Math.Min(w, h), amount = F(s.Amount, 0, 1), scale = F(s.Scale, .05, 1);
        float angle = (float)(s.Angle * Math.PI / 180), dx = MathF.Cos(angle), dy = MathF.Sin(angle);
        int cell = Math.Max(2, (int)(size * (.003f + .04f * scale)));
        float grain = F(s.Grain, 0, 1), vignette = F(s.Vignette, 0, 1), dispersion = F(s.Dispersion, 0, 1);
        var lamp = s.LightAt ?? new MaskPoint(.5,.35);
        float cx = (float)lamp.X * w, cy = (float)lamp.Y * h;
        float width = size * Math.Clamp(s.Spread == 0 ? 45 : s.Spread, 5, 100) * .01f;
        float falloff = -1.55f / (width * width);
        float warmth = Math.Clamp(s.Temperature,-100,100) * .01f;
        float power = Math.Clamp(s.Fill,0,100) * .018f;
        var halation = s.Halation > 0 ? Bloom.Render(source, w, h,
            new BloomSettings(F(s.Halation, 0, 1) * .52, 2.2, .72, .83, .85, .65, Warmth: 1)
            { Optics = new GlowOptics(0, .7, 0, null, 0, 0, 0) }, options.CancellationToken, mask, space: space) : source;
        Parallel.For(0, h, options, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x, i = p * 3;
                float protectedWeight = Weight(mask, p);
                float px = 2 * x / Math.Max(1f, w - 1) - 1, py = 2 * y / Math.Max(1f, h - 1) - 1;
                float corner = Smooth((px * px + py * py - .25f) * .58f);
                float x2 = x, y2 = y, seam = 0;
                if (s.Mode == LensEffect.Pixelate)
                {
                    x2 = Math.Min(w - 1, x / cell * cell + cell / 2);
                    y2 = Math.Min(h - 1, y / cell * cell + cell / 2);
                }
                if (s.Mode == LensEffect.Shatter)
                {
                    int fragment = cell * 4;
                    int row = y / fragment, col = (x + row * (fragment / 2)) / fragment;
                    int u = (x + row * (fragment / 2)) % fragment, v = y % fragment;
                    int triangle = u + v < fragment ? 0 : 1;
                    float scatter = Noise(col, row * 2 + triangle, s.Seed) * fragment * .55f;
                    x2 += scatter * dx; y2 += scatter * dy;
                    seam = Math.Min(Math.Min(u, v), Math.Abs(fragment - u - v)) <= Math.Max(1, fragment * .014f) ? .35f : 0;
                }
                float light = power<=0 ? 0 : power*MathF.Exp(((x-cx)*(x-cx)+(y-cy)*(y-cy))*falloff);
                float dust = Noise((int)(x * 1800f / size), (int)(y * 1800f / size), s.Seed) * grain * 4800;
                for (int c = 0; c < 3; c++)
                {
                    float shift = (c - 1) * size * .018f * dispersion;
                    float basis = shift == 0 ? halation[i + c] : SampleCode(halation, w, h, x + px * shift, y + py * shift, c, space);
                    float look = s.Mode switch
                    {
                        LensEffect.Film => Film(basis, c, 1, .99f, .94f),
                        LensEffect.Ccd => Film(basis, c, 1.09f, 1.01f, .92f) + 5800 * (1 - corner),
                        LensEffect.BlueHour => Film(basis, c, .87f, .99f, 1.13f),
                        LensEffect.Crt => basis * (.78f + .17f * MathF.Sin(y * 1.8f / Math.Max(1, cell * .17f)))
                            * (x / Math.Max(1, cell / 8) % 3 == c ? 1.18f : .82f),
                        LensEffect.Pixelate => MathF.Round(SampleCode(halation, w, h, x2, y2, c, space) / 4369) * 4369,
                        LensEffect.Wind => Wind(halation, w, h, x, y, c, dx, dy, size * scale * .20f, space),
                        LensEffect.Shatter => SampleCode(halation, w, h, x2, y2, c, space) * (1 - seam),
                        _ => basis
                    };
                    float value = Mix(basis, look, amount) * (1 - .68f * vignette * corner) + dust;
                    if(light>.00001f){
                        float l=space.Decode(c,Q(value));
                        float gain=light*(1+(1-c)*warmth*.63f);
                        // Linear exposure with a shoulder that holds the white point.
                        value=space.Encode(c,l*(1+gain)/(1+l*gain));
                    }
                    output[i + c] = Q(Mix(source[i + c], value, protectedWeight));
                }
            }
        });
        return output;
    }

    private static float Film(float v, int channel, float r, float g, float b)
    {
        float x = v / 65535;
        return (x + .025f * (1 - x) - .055f * x * x * x) * 65535 * (channel == 0 ? r : channel == 1 ? g : b);
    }

    private static float Wind(ushort[] source, int w, int h, int x, int y, int c, float dx, float dy, float distance, RgbSpace space)
    {
        float sum = 0;
        for (int k = 0; k < 5; k++)
            sum += Sample(source, w, h, x - dx * distance * k * .25f, y - dy * distance * k * .25f, c, space);
        return space.Native ? space.Encode(c, sum * .2f) : sum * .2f;
    }

    private static ushort[] RenderPortrait(ushort[] source, int w, int h, PortraitSettings s, byte[]? mask, ParallelOptions options, RgbSpace space)
    {
        if (s.PaintOnly && mask == null) return source;
        var output = new ushort[source.Length];
        var low = s.Soften > 0 || s.Sharpen > 0
            ? Blur(source, w, h, Radius(w, h, s.Radius), options) : source;
        float soften = F(s.Soften, 0, 1), sharpen = F(s.Sharpen, 0, 1), heal = F(s.Heal, 0, 1);
        float neutral = F(s.Neutral, -1, 1), contrast = F(s.Contrast, -1, 1), feather = F(s.Feather, 0, 1);
        var editedMask = mask;
        if (mask != null && feather > 0)
            editedMask = FeatherMask(mask, w, h, feather, options);
        var patch = heal > 0 && editedMask != null ? FindHealingPatch(source, editedMask, w, h, options) : null;
        Parallel.For(0, h, options, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x, i = p * 3;
                float coverage = editedMask == null ? 0 : editedMask[p] / 255f;
                float scope = s.PaintOnly ? coverage : 1 - coverage;
                float brightness = space.Brightness(source, i);
                float luma = brightness / 65535;
                float dodge = F(s.Dodge, 0, 1) * MathF.Pow(1 - luma, 1.45f);
                float burn = F(s.Burn, 0, 1) * MathF.Pow(luma, 1.45f);
                float grain = Math.Abs(brightness - space.Brightness(low, i)) / 65535;
                float smoothing = soften * (1 - Smooth(grain * 7)) * .92f;
                for (int c = 0; c < 3; c++)
                {
                    float v = source[i + c];
                    float detail = v - low[i + c];
                    float baseTone = v + detail * (sharpen * 1.8f - smoothing);
                    float curve = (dodge - burn + neutral * .45f) * luma * (1 - luma) * 65535;
                    curve += contrast * (luma - .5f) * luma * (1 - luma) * 65535;
                    float value = Mix(v, baseTone + curve, scope);
                    if (patch is { } donor && coverage > 0)
                    {
                        int sx = Math.Clamp(x + donor.X, 0, w - 1), sy = Math.Clamp(y + donor.Y, 0, h - 1);
                        value = Mix(value, source[(sy * w + sx) * 3 + c], heal * Smooth(coverage));
                    }
                    output[i + c] = Q(value);
                }
            }
        });
        return output;
    }

    private static (int X, int Y)? FindHealingPatch(ushort[] rgb, byte[] mask, int w, int h, ParallelOptions options)
    {
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0) options.CancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                if (mask[y * w + x] < 32) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        }
        if (right < left || bottom < top || right - left >= w / 2 || bottom - top >= h / 2) return null;
        int spanX = right - left + 1, spanY = bottom - top + 1;
        int jump = Math.Max(1, Math.Max(spanX, spanY) / 22);
        var border = new List<(int X, int Y)>();
        int ring = Math.Clamp(Math.Min(spanX, spanY) / 5, 1, 10);
        for (int y = Math.Max(0, top - ring); y <= Math.Min(h - 1, bottom + ring); y += jump)
        {
            for (int x = Math.Max(0, left - ring); x <= Math.Min(w - 1, right + ring); x += jump)
            {
                if (mask[y * w + x] < 20 && (x - left < ring || right - x < ring || y - top < ring || bottom - y < ring))
                    border.Add((x, y));
            }
        }
        double best = double.MaxValue;
        (int X, int Y)? selected = null;
        for (int ringIndex = 0; ringIndex < 3; ringIndex++)
        {
            double reach = 1.10 + ringIndex * .47;
            for (int direction = 0; direction < 16; direction++)
            {
                double angle = direction * Math.PI / 8;
                int dx = (int)Math.Round(Math.Cos(angle) * reach * (spanX + ring));
                int dy = (int)Math.Round(Math.Sin(angle) * reach * (spanY + ring));
                if (left + dx < 0 || right + dx >= w || top + dy < 0 || bottom + dy >= h) continue;
                if (left + dx <= right && right + dx >= left && top + dy <= bottom && bottom + dy >= top) continue;
                double error = 200 * ringIndex;
                int samples = 0;
                foreach (var point in border)
                {
                    int sx = point.X + dx, sy = point.Y + dy;
                    if (sx < 0 || sx >= w || sy < 0 || sy >= h) continue;
                    int i = (point.Y * w + point.X) * 3, j = (sy * w + sx) * 3;
                    error += Math.Abs(rgb[i] - rgb[j]) + Math.Abs(rgb[i + 1] - rgb[j + 1]) + Math.Abs(rgb[i + 2] - rgb[j + 2]);
                    samples++;
                }
                if (samples < Math.Max(2, border.Count / 3)) continue;
                double score = error / samples;
                if (score >= best) continue;
                best = score;
                selected = (dx, dy);
            }
        }
        return selected;
    }

    private static byte[] FeatherMask(byte[] mask, int w, int h, float amount, ParallelOptions options)
    {
        var rgb = new ushort[checked(mask.Length * 3)];
        for (int p = 0; p < mask.Length; p++)
            rgb[p * 3] = rgb[p * 3 + 1] = rgb[p * 3 + 2] = (ushort)(mask[p] * 257);
        var smooth = Blur(rgb, w, h, Math.Max(1, (int)(Math.Min(w, h) * amount * .012f)), options);
        var output = new byte[mask.Length];
        for (int p = 0; p < output.Length; p++) output[p] = (byte)(smooth[p * 3] / 257);
        return output;
    }

    internal static ushort[] Inspect(ushort[] source, int w, int h, Inspection mode, double radius, byte[]? mask,
        CancellationToken token)
    {
        if (mode == Inspection.None) return source;
        var options = new ParallelOptions { CancellationToken = token };
        var low = mode is Inspection.LowFrequency or Inspection.HighFrequency
            ? Blur(source, w, h, Radius(w, h, radius), options) : source;
        if (mode == Inspection.LowFrequency) return low;
        var output = new ushort[source.Length];
        Parallel.For(0, h, options, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x, i = p * 3;
                float l = Luma(source, i), hi = Math.Max(source[i], Math.Max(source[i + 1], source[i + 2]));
                float lo = Math.Min(source[i], Math.Min(source[i + 1], source[i + 2]));
                for (int c = 0; c < 3; c++)
                {
                    output[i + c] = mode switch
                    {
                        Inspection.Texture => Q((l - source[i] * .22f - 23000) * 2.4f + 29500),
                        Inspection.Saturation => hi == 0 ? (ushort)0 : Q((hi - lo) / hi * 65535),
                        Inspection.ColorCast => Q(l + (source[i + c] - l) * 3.5f),
                        Inspection.Clipping when hi >= 65020 => c == 0 ? ushort.MaxValue : (ushort)0,
                        Inspection.Clipping when lo <= 515 => c == 2 ? ushort.MaxValue : (ushort)0,
                        Inspection.HighFrequency => Q(32768 + (source[i + c] - low[i + c]) * 2f),
                        Inspection.Mask => (ushort)((mask?[p] ?? 0) * 257),
                        _ => Q(l * .62f)
                    };
                }
            }
        });
        return output;
    }

    private static int Radius(int w, int h, double percent) => Math.Max(1, (int)(Math.Min(w, h) * F(percent, .001, .08)));

    private static ushort[] Blur(ushort[] input, int w, int h, int radius, ParallelOptions options)
    {
        var scratch = new ushort[input.Length];
        var output = new ushort[input.Length];
        Parallel.For(0, h, options, row => Line(input, scratch, row * w * 3, 3, w));
        Parallel.For(0, w, options, col => Line(scratch, output, col * 3, w * 3, h));
        return output;
        void Line(ushort[] source, ushort[] target, int first, int step, int length)
        {
            int count = 2 * radius + 1;
            for (int c = 0; c < 3; c++)
            {
                long sum = 0;
                for (int i = -radius; i <= radius; i++) sum += Read(i);
                for (int i = 0; i < length; i++)
                {
                    target[first + i * step + c] = (ushort)((sum + radius) / count);
                    sum += Read(i + radius + 1) - Read(i - radius);
                }
                ushort Read(int i) => source[first + Math.Clamp(i, 0, length - 1) * step + c];
            }
        }
    }

    private static float SampleCode(ushort[] pixels, int w, int h, float x, float y, int c, RgbSpace space)
    {
        float sample = Sample(pixels, w, h, x, y, c, space);
        return space.Native ? space.Encode(c, sample) : sample;
    }

    // Interpolate native pixels in linear light. Keep the original code-value math for legacy sRGB looks.
    private static float Sample(ushort[] pixels, int w, int h, float x, float y, int c, RgbSpace? space)
    {
        x = Math.Clamp(x, 0, w - 1); y = Math.Clamp(y, 0, h - 1);
        int left = (int)x, right = Math.Min(w - 1, left + 1), top = (int)y, bottom = Math.Min(h - 1, top + 1);
        return Mix(Mix(Read(top, left), Read(top, right), x - left),
            Mix(Read(bottom, left), Read(bottom, right), x - left), y - top);

        float Read(int row, int col)
        {
            ushort code = pixels[(row * w + col) * 3 + c];
            return space is { Native: true } ? space.Decode(c, code) : code;
        }
    }

    private static float Noise(int x, int y, int seed)
    {
        uint hash = unchecked((uint)(x * 73856093 ^ y * 19349663 ^ seed * 83492791));
        hash ^= hash >> 16;
        hash *= 0x7feb352d;
        hash ^= hash >> 15;
        return (hash & 65535) / 32767.5f - 1;
    }

    private static float Weight(byte[]? mask, int p) => mask == null ? 1 : (255 - mask[p]) / 255f;
    private static float Luma(ushort[] rgb, int i) => rgb[i] * .2126f + rgb[i + 1] * .7152f + rgb[i + 2] * .0722f;
    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static float Turbulence(float x, float y) => (MathF.Sin(x + 1.8f * MathF.Sin(y * .83f)) + .55f * MathF.Sin(y * 1.9f + 1.4f * MathF.Sin(x * 1.3f)) + .35f * MathF.Sin((x + y) * 2.7f)) * .52f;
    private static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    private static float F(double v, double lo, double hi) => (float)Math.Clamp(v, lo, hi);
    private static ushort Q(float v) => (ushort)Math.Clamp(MathF.Round(v), 0, 65535);
}
