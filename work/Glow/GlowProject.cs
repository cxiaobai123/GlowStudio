using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaptureOneGlow;

internal sealed record GlowProject(int Version,string Photo,string Extension,SceneState Work,SceneTurn[] Turns,
    int Current,int Rewriting,bool Results,int SuperModel,int Factor,double Detail,bool LockColor,double Sharp=10,bool Protect=true,QueuePlan? Pending=null)
{
    internal const string Suffix=".glowproj";
    internal static GlowProject Capture(BatchItem item,int model,int factor,double detail,bool lockColor,double sharp=10,bool protect=true)
    {
        var d=item.CompositeDraft;
        return new(1,item.FileName,Path.GetExtension(item.InputPath),SceneState.Capture(item),d.Turns.ToArray(),
            d.CurrentTurn,d.Rewriting,d.Results,model,factor,detail,lockColor,sharp,protect);
    }

    // The original stays byte-for-byte intact. Only the archive beside the destination
    // is replaced after the entire central directory and manifest have been flushed.
    internal void Save(BatchItem item,string file,FileVersion? overwrite)
    {
        if(!file.EndsWith(Suffix,StringComparison.OrdinalIgnoreCase)) throw new IOException("工程文件名需以 .glowproj 结尾。");
        string temp=Path.Combine(Path.GetDirectoryName(file)!,"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
                {
                    WritePhoto(zip,item,file);
                    byte[] meta=JsonSerializer.SerializeToUtf8Bytes(this,Options(zip));
                    if(meta.Length>64*1024*1024) throw new IOException("工程记录过大，请减少画笔记录。");
                    using var json=zip.CreateEntry("project.json",CompressionLevel.Fastest).Open();
                    json.Write(meta);
                }
                output.Flush(true);
            }
            if(overwrite is { } expected && (!File.Exists(file) || FileVersion.Read(file)!=expected))
                throw new IOException("这个工程已在其他窗口更改。请使用「工程另存为」，以免覆盖其他版本。");
            File.Move(temp,file,overwrite.HasValue);
        }
        finally { FileSafety.DeleteTemporary(temp); }
    }

    // Normally the original is read directly. If it was moved, replaced or locked,
    // reuse the photo already stored in this project (or the previous save/recovery)
    // instead of refusing every later save and auto-save.
    private static void WritePhoto(ZipArchive zip,BatchItem item,string file)
    {
        Stream? input=null;
        try
        {
            input=new FileStream(item.InputPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(item.HasNewInputVersion()){input.Dispose();input=null;}
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){input=null;}
        if(input!=null)
        {
            using(input)
            using(var source=zip.CreateEntry("photo",CompressionLevel.NoCompression).Open()) input.CopyTo(source);
            return;
        }
        var candidates=new List<string>();
        if(File.Exists(file)) candidates.Add(file);
        string? previous=item.CompositeDraft.ProjectPath;
        if(!string.IsNullOrWhiteSpace(previous) && File.Exists(previous) &&
            !candidates.Contains(previous,StringComparer.OrdinalIgnoreCase)) candidates.Add(previous);
        foreach(string candidate in candidates)
        {
            try
            {
                using var old=ZipFile.OpenRead(candidate);
                var entry=old.GetEntry("photo");
                if(entry==null || entry.Length is <=0 or >8589934592L) continue;
                using var source=entry.Open();
                using var target=zip.CreateEntry("photo",CompressionLevel.NoCompression).Open();
                source.CopyTo(target);
                return;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        throw new IOException("原片已变化或无法读取，而且还没有可用的工程存档。请重新添加原片，或先保留原文件后再保存工程。");
    }

    internal static (GlowProject Project,BatchItem Item) Open(string path)
    {
        using var zip=ZipFile.OpenRead(path);
        var record=zip.GetEntry("project.json");
        var photo=zip.GetEntry("photo");
        if(record==null || record.Length>64*1024*1024 || photo==null || photo.Length is <=0 or >8589934592L)
            throw new InvalidDataException("工程缺少照片或记录不完整。");
        var json=new byte[(int)record.Length];
        using(var stream=record.Open()) stream.ReadExactly(json);
        var p=JsonSerializer.Deserialize<GlowProject>(json,Options(zip))??throw new InvalidDataException("无法读取工程。");
        p.Validate();
        string temp=Path.Combine(Path.GetTempPath(),"GlowProject-"+Guid.NewGuid().ToString("N")+p.Extension);
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var input=photo.Open())
            {
                input.CopyTo(output);
                if(output.Length!=photo.Length) throw new InvalidDataException("工程原图不完整。");
            }
            var item=new BatchItem(temp,false,Path.GetFileName(p.Photo),true);
            _=item.OpenDocument();
            p.Work.Restore(item);
            var d=item.CompositeDraft;
            d.ProjectPath=path;d.CurrentTurn=p.Current;d.Rewriting=p.Rewriting;d.Results=p.Results;
            d.SavedVersion=FileVersion.Read(path);
            d.Turns.AddRange(p.Turns);
            d.Super=new(p.SuperModel,p.Factor,p.Detail,p.LockColor,p.Sharp,p.Protect);
            d.Baseline=SceneState.Capture(item);
            return (p,item);
        }
        catch { FileSafety.DeleteTemporary(temp);throw; }
    }

    private void Validate()
    {
        static void Require(bool ok)
        {
            if(!ok) throw new InvalidDataException("工程数据不完整或版本不兼容，当前照片没有改动。");
        }
        Require(Version==1 && Extension.StartsWith('.') && Extension.Length<=10 && Extension[1..].All(char.IsAsciiLetterOrDigit)
            && TiffDocument.IsSupportedPath("photo"+Extension) && Current>=0 && Current<=Turns.Length &&
            Rewriting>=0 && Rewriting<=Turns.Length && SuperModel is >=0 and <=2 && Factor is >=0 and <=5 && Detail is >=0 and <=100);
        void Plate(ScenePlate s)=>Require(s.Width is >0 and <=10000 && s.Height is >0 and <=10000 &&
            (long)s.Width*s.Height*3==s.Pixels.Length && s.Space!=null);
        void Mask(RegionMask? r)
        {
            if(r==null) return;
            Require(r.Width>0 && r.Height>0 && (long)r.Width*r.Height==r.Coverage.Length && r.People is >=0 and <=255);
            Require((r.Owners==null || r.Owners.Length==r.Coverage.Length && r.Owners.All(v=>v<=r.People))
                && (r.Interior==null || r.Interior.Length==r.Coverage.Length));
            Mask(r.Hair);Mask(r.Clothes);Mask(r.Face);Mask(r.ParsedFaces);
            foreach(var l in r.Layers)
            {
                Require((uint)l.Choice<l.Choices.Length && l.Scale is >=1 and <=2.5f && l.RoundId>=0 && l.RoundId<=Turns.Length);
                if(l.Crop is {} c) Require(c.X>=0 && c.Y>=0 && c.W>0 && c.H>0 && (long)c.X+c.W<=c.FullW && (long)c.Y+c.H<=c.FullH);
                if(l.MaskGrid is {} grid) Require(grid.X==0 && grid.Y==0 && grid.W>0 && grid.H>0 && grid.W==grid.FullW && grid.H==grid.FullH);
                if(l.Painted!=null) Require((l.MaskGrid??l.Crop) is {} paint && (long)paint.W*paint.H==l.Painted.Length);
                if(l.Recipe is {} recipe) Require(recipe.Engine is >=0 and <=2 && recipe.Resolution is >=0 and <=8);
                for(int i=0;i<l.Choices.Length;i++)
                {
                    var s=l.Choices[i];Plate(s);
                    if(s.BaseChoice<0) continue;
                    Require(s.BaseChoice<i);
                    var basis=l.Choices[s.BaseChoice];
                    Require(basis.BaseChoice<0 && s.Width>=basis.Width && s.Height>=basis.Height &&
                        Math.Abs((long)s.Width*basis.Height-(long)s.Height*basis.Width)<=Math.Max(basis.Width,basis.Height));
                }
            }
        }
        void State(SceneState s)
        {
            var f=s.Form;
            Require(f.Mode is >=0 and <=7 && f.Resolution is >=0 and <=8 && f.Preset is >=0 and <=6 &&
                f.Count is >=1 and <=4 && f.Engine is >=0 and <=2 && f.Subject is >=-1 and <=255);
            if(f.Reference!=null) Plate(f.Reference);
            if(f.Second!=null) Plate(f.Second);
            Mask(s.Region);
        }
        State(Work);
        for(int n=0;n<Turns.Length;n++)
        {
            var t=Turns[n];
            Require(t.Id==n+1 && t.Parent>=0 && t.Parent<=n && t.RevisionOf>=0 && t.RevisionOf<=n);
            if(t.Super is { } super) Require(super.Model is >=0 and <=2 && super.Factor is >=0 and <=5 && super.Detail is >=0 and <=100);
            State(t.Before);State(t.After);
        }
    }

    private static JsonSerializerOptions Options(ZipArchive zip)
    {
        var bytes=new ArrayStore<byte>(zip,"b",160*1024*1024);
        return new JsonSerializerOptions {Converters={bytes,new ArrayStore<ushort>(zip,"u",300_000_000),
            new ArrayStore<Vector3>(zip,"v",204_000_000),new SpaceStore(bytes),new KeyStore()}};
    }

    // Arrays shared by earlier and later rounds occupy a single ZIP entry.
    private sealed class ArrayStore<T>(ZipArchive zip,string prefix,int maxBytes):JsonConverter<T[]> where T:unmanaged
    {
        private readonly Dictionary<T[],int> ids=new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int,T[]> cache=[];
        public override void Write(Utf8JsonWriter writer,T[] value,JsonSerializerOptions options)
        {
            if(!ids.TryGetValue(value,out int id))
            {
                id=ids.Count;
                ids.Add(value,id);
                var bytes=MemoryMarshal.AsBytes(value.AsSpan());
                if(bytes.Length>maxBytes) throw new InvalidDataException("工程内的图片或选区过大。");
                using var file=zip.CreateEntry(prefix+id,CompressionLevel.Fastest).Open();
                file.Write(bytes);
            }
            writer.WriteNumberValue(id);
        }
        public override T[] Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {
            int id=reader.GetInt32();
            if(cache.TryGetValue(id,out var stored)) return stored;
            var entry=zip.GetEntry(prefix+id)??throw new InvalidDataException("缺失工程素材。");
            int size=System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
            if(entry.Length>maxBytes || entry.Length%size!=0) throw new InvalidDataException("素材长度错误。");
            var value=new T[entry.Length/size];
            using var stream=entry.Open();
            stream.ReadExactly(MemoryMarshal.AsBytes(value.AsSpan()));
            if(stream.ReadByte()!=-1) throw new InvalidDataException("素材长度错误。");
            return cache[id]=value;
        }
    }

    private sealed class SpaceStore(ArrayStore<byte> bytes):JsonConverter<RgbSpace>
    {
        public override void Write(Utf8JsonWriter w,RgbSpace s,JsonSerializerOptions options)
        {
            if(!s.Native) w.WriteNumberValue(-1);
            else bytes.Write(w,s.ProfileData??throw new InvalidDataException("缺少图层 ICC。"),options);
        }
        public override RgbSpace Read(ref Utf8JsonReader r,Type t,JsonSerializerOptions options)=>
            r.GetInt32()==-1?RgbSpace.Srgb:RgbSpace.FromIcc(bytes.Read(ref r,typeof(byte[]),options))??
                throw new InvalidDataException("图层 ICC 无法读取。");
    }

    private sealed class KeyStore:JsonConverter<PartKey>
    {
        public override void WriteAsPropertyName(Utf8JsonWriter w,PartKey k,JsonSerializerOptions options)=>
            w.WritePropertyName($"{k.Owner}/{(int)k.Area}");
        public override PartKey ReadAsPropertyName(ref Utf8JsonReader r,Type t,JsonSerializerOptions options)
        {
            string[] a=r.GetString()!.Split('/');
            return new(int.Parse(a[0]),(GlowArea)int.Parse(a[1]));
        }
        public override void Write(Utf8JsonWriter w,PartKey k,JsonSerializerOptions options)=>w.WriteNumberValue(k.Owner*16+(int)k.Area);
        public override PartKey Read(ref Utf8JsonReader r,Type t,JsonSerializerOptions options)=>new(r.GetInt32()/16,(GlowArea)(r.GetInt32()%16));
    }
}
