namespace CaptureOneGlow;

// Legacy keeps the old (Plane==1 hides all people) behaviour for existing projects.
internal enum ParticleOcclusion { Legacy=0, Foreground=1, Midground=2, Background=3 }

// Plane: 0 original, 1 distant, 2 in focus, 3 near. A zone is stored in display coordinates.
internal readonly record struct FxScene(int Plane=0,int Ambient=0,int Blur=0,bool Protect=false,
    PartKey Exclude=default,bool Random=false,MaskPoint[]? Zone=null,int? Depth=null,MaskPoint? Focus=null,string? Material=null,
    ParticleOcclusion Occlusion=ParticleOcclusion.Legacy)
{
    internal bool HidePeople=>Protect || (Occlusion==ParticleOcclusion.Legacy && Plane==1);
    internal bool NeedsPeople=>HidePeople || Occlusion!=ParticleOcclusion.Legacy || Exclude.Area!=GlowArea.Whole;
    internal FxScene Neutral()=>this with {Zone=null,Focus=null,Random=Random||Zone!=null,Exclude=default};
    internal static RegionMask Merge(RegionMask? r,RegionMask parsed){
        if(r==null)return parsed;
        if(r.PendingPeople)r=r with {Coverage=parsed.Coverage,Width=parsed.Width,Height=parsed.Height,
            Interior=parsed.Interior,PendingPeople=false};
        return r with {Parsed=true,Hair=parsed.Hair,Clothes=parsed.Clothes,People=parsed.People,Owners=parsed.Owners,
            ParsedFaces=parsed.Face,Face=r.Face??parsed.Face};
    }
    internal static void Union(byte[] dst,byte[] src){
        for(int i=0;i<dst.Length;i++)dst[i]=Math.Max(dst[i],src[i]);
    }
    internal static byte[] PeopleMask(RegionMask r,int w,int h,CancellationToken token,int onlyOwner=0){
        var mask=onlyOwner>0?r.SampleArea(GlowArea.Person,w,h,token,onlyOwner)!:r.SampleArea(GlowArea.Person,w,h,token)!;
        foreach(var key in r.Fixes.Keys.Where(k=>k.Owner>0 && (onlyOwner==0 || k.Owner==onlyOwner) &&
            k.Area is GlowArea.Person or GlowArea.Hair or GlowArea.Clothes or GlowArea.Face)){
            var fix=r.SampleArea(key.Area,w,h,token,key.Owner)!;
            if(key.Area==GlowArea.Person && r.Owners is {} ids){
                for(int y=0;y<h;y++){
                    int row=(int)((y+.5)*r.Height/h)*r.Width;
                    for(int x=0;x<w;x++)if(ids[row+(int)((x+.5)*r.Width/w)]==key.Owner)mask[y*w+x]=fix[y*w+x];
                }
            }
            Union(mask,fix);
        }
        for(int i=0;i<mask.Length;i++)mask[i]=(byte)Math.Min(255,mask[i]*1.2);
        return mask;
    }
    // Softens particles over the central person's face/body instead of hiding them.
    // Foreground layers keep more particles in front; midground layers reduce them a little more.
    internal static byte[] CentralEmphasisMask(RegionMask r,int w,int h,CancellationToken token,int owner,ParticleOcclusion level){
        var soft=new byte[checked(w*h)];
        var person=r.SampleArea(GlowArea.Person,w,h,token,owner);
        var face=r.SampleArea(GlowArea.Face,w,h,token,owner);
        float body=level==ParticleOcclusion.Foreground?.10f:.18f;
        float faceKeep=level==ParticleOcclusion.Foreground?.28f:.40f;
        if(person!=null) for(int i=0;i<soft.Length;i++) soft[i]=(byte)Math.Min(255,person[i]*body);
        if(face!=null) for(int i=0;i<soft.Length;i++) soft[i]=Math.Max(soft[i],(byte)Math.Min(255,face[i]*faceKeep));
        return soft;
    }
    private static IEnumerable<(int Row,double Left,double Right)> Spans(MaskPoint[] zone,int h){
        var cuts=new List<double>();
        for(int y=0;y<h;y++){
            double v=(y+.5)/h;
            cuts.Clear();
            var a=zone[^1];
            foreach(var b in zone){
                if((a.Y>v)!=(b.Y>v))cuts.Add(Math.Clamp(a.X+(v-a.Y)*(b.X-a.X)/(b.Y-a.Y),0,1));
                a=b;
            }
            cuts.Sort();
            for(int i=1;i<cuts.Count;i+=2)if(cuts[i]>cuts[i-1])yield return(y,cuts[i-1],cuts[i]);
        }
    }
    internal static void Clip(byte[] dst,MaskPoint[] zone,int w,int h,CancellationToken token){
        var outside=new byte[dst.Length];Array.Fill(outside,(byte)255);
        foreach(var (y,l,r) in Spans(zone,h)){
            token.ThrowIfCancellationRequested();
            int start=(int)Math.Round(w*l),end=(int)Math.Round(w*r);
            Array.Clear(outside,y*w+start,end-start);
        }
        // Feather inward only, keeping everything outside the lasso untouched.
        var blurred=outside.ToArray();
        new PartFix([],0,Math.Max(1,Math.Min(w,h)/250)).Apply(blurred,w,h,token);
        Union(dst,outside);Union(dst,blurred);
    }
    internal static Func<float,float,MaskPoint> Sampler(MaskPoint[] zone){
        var lines=Spans(zone,2048).ToArray();
        if(lines.Length==0)return (_,_)=>new(-2,-2);
        double sum=0;
        var ends=lines.Select(line=>sum+=line.Right-line.Left).ToArray();
        return (u,v)=>{
            int i=Array.BinarySearch(ends,u*sum);
            var row=lines[Math.Min(i<0?~i:i,lines.Length-1)];
            return new(row.Left+(row.Right-row.Left)*v,(row.Row+.5)/2048);
        };
    }
}
