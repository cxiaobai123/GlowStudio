using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CaptureOneGlow;

internal static class SceneWorker
{
    private static readonly Assembly App = typeof(SceneWorker).Assembly;
    private static string LocalPath(int line,string variable,string fallback)
    {
        var value=Environment.GetEnvironmentVariable(variable);
        if(string.IsNullOrWhiteSpace(value))
            try { value=File.ReadLines(Path.Combine(PresetLibrary.Home,"local-ai-paths.txt")).ElementAtOrDefault(line); } catch(IOException){}catch(UnauthorizedAccessException){}
        return value!=null && Path.IsPathFullyQualified(value) && Directory.Exists(value)?value:fallback;
    }
    internal static readonly string Models=LocalPath(1,"GLOW_MASK_MODELS",Path.Combine(AppContext.BaseDirectory,"mask-comfy","models"));
    internal static readonly string DefaultHome=LocalPath(0,"GLOW_COMFY_HOME",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"ComfyUI"));
    internal static StudioSettings Preferences=StudioSettings.Load();
    internal static string Home=>Comfy;
    private static string Comfy=>string.IsNullOrWhiteSpace(Preferences.ComfyHome)?DefaultHome:Preferences.ComfyHome;
    internal static readonly string[] FluxFiles=["diffusion_models/flux-2-klein-base-4b.safetensors","text_encoders/qwen_3_4b.safetensors","vae/flux2-vae.safetensors"];
    private static readonly SemaphoreSlim GpuSlot = new(1,1);
    internal static readonly string[] UpscaleModels = ["4x_foolhardy_Remacri.pth","4x-UltraSharp.pth","4x-AnimeSharp.pth"];
    internal static bool HasUpscaler(int index) => (uint)index<UpscaleModels.Length &&
        File.Exists(Path.Combine(Comfy,"models","upscale_models",UpscaleModels[index]));

    // Keep the 16-bit display-encoded samples intact. Only segmentation returns bytes.
    private static async Task<(ushort[] Rgb, byte[] Labels)> Invoke(string mode, ushort[] display, byte[] mask, int w, int h, CancellationToken token,
        byte[]? recipe = null, int count = 1, IProgress<string>? progress = null, int scale=1, ScenePlate? guide=null,int outputSamples=0,ScenePlate? second=null)
    {
        if (mask.Length != w*h || display.Length != w*h*3) throw new InvalidDataException("预览和清场蒙版的尺寸不一致。");
        string python = Path.Combine(Comfy, ".venv", "Scripts", "python.exe");
        if (!File.Exists(python)) throw new FileNotFoundException("未配置本地生成。请在设置 → AI 模型选择 ComfyUI，或在整图编辑点「API 整图编辑」。");
        if(mode=="flux")
            foreach(var file in FluxFiles)
                if(!File.Exists(Path.Combine(Comfy,"models",file))) throw new FileNotFoundException("缺少 FLUX.2 组件 "+file);
        if (mode == "qwen")
            foreach (string file in new[] { "diffusion_models/qwen_image_2.1_int8_convrot.safetensors",
                "text_encoders/qwen3vl_8b_w4a8.safetensors", "vae/qwen_image_2.1_vae_bf16.safetensors" })
                if (!File.Exists(Path.Combine(Comfy, "models", file)))
                    throw new FileNotFoundException($"千问缺少 {file}，也可切换到 RealVisXL。");
        if (mode == "scan" && !File.Exists(Path.Combine(Models, "grounding-dino-tiny", "model.safetensors")))
            throw new FileNotFoundException("未找到场景识别模型，请保留工作目录中的 mask-comfy。");
        using var script = App.GetManifestResourceStream(mode=="upscale" ? "Glow.SceneUpscale.py" : "Glow.SceneCleanup.py")!;
        int samples=outputSamples>0?outputSamples:checked(display.Length*count*scale*scale);
        // Use stdin for the embedded script too, avoiding Windows' argument length limit.
        string loader=$"import sys;exec(compile(sys.stdin.buffer.read({script.Length}),'<Glow>','exec'))";
        var start = new ProcessStartInfo(python)
        {
            CreateNoWindow = true, WorkingDirectory = Comfy, UseShellExecute = false,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            ArgumentList = { "-I", "-X", "utf8", "-c", loader, mode, Models, Comfy, w.ToString(), h.ToString(),
                (guide?.Width??0).ToString(), (guide?.Height??0).ToString() }
        };
        if(Directory.Exists(Preferences.Scratch)) start.Environment["TMP"]=start.Environment["TEMP"]=Preferences.Scratch;
        start.Environment["GLOW_THREADS"]=Preferences.Threads.ToString();
        start.Environment["GLOW_LOW"]=Preferences.LowMemory?"1":"0";
        if(second!=null)
        {
            start.Environment["GLOW_SECOND_W"]=second.Width.ToString();
            start.Environment["GLOW_SECOND_H"]=second.Height.ToString();
        }
        if(GpuSlot.CurrentCount==0) progress?.Report("正在等待本机上一项 AI 任务…");
        await GpuSlot.WaitAsync(token);
        try
        {
        token.ThrowIfCancellationRequested();
        using var worker = Process.Start(start) ?? throw new IOException("无法启动本地 AI。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        if(mode is not ("qwen" or "flux" or "upscale"))
            timeout.CancelAfter(TimeSpan.FromMinutes((mode is "qwen" or "upscale" ? 30 : 6)*count));
        using var registration = timeout.Token.Register(() =>
        {
            try { if (!worker.HasExited) worker.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        async Task<string> ReadLog()
        {
            var log = new System.Text.StringBuilder();
            while (await worker.StandardError.ReadLineAsync() is { } line)
            {
                if (line.StartsWith("GLOW_STAGE:")) progress?.Report(line[11..]);
                else log.AppendLine(line);
                if (log.Length>8192) log.Remove(0,log.Length-4096);
            }
            return log.ToString();
        }
        var errors = ReadLog();
        ushort[] result=mode=="scan" ? [] : new ushort[samples];
        byte[] labels=mode=="scan" ? new byte[mask.Length] : [];
        async Task<bool> ReadPixels()
        {
            var stdout=worker.StandardOutput.BaseStream;
            if(mode=="scan")
            {
                if(await stdout.ReadAtLeastAsync(labels,labels.Length,false)!=labels.Length) return false;
            }
            else
            {
                var chunk=new byte[256*1024];
                for(int offset=0;offset<result.Length;)
                {
                    int bytes=Math.Min(chunk.Length,(result.Length-offset)*2);
                    if(await stdout.ReadAtLeastAsync(chunk.AsMemory(0,bytes),bytes,false)!=bytes) return false;
                    Buffer.BlockCopy(chunk,0,result,offset*2,bytes);
                    offset+=bytes/2;
                }
            }
            if(await stdout.ReadAsync(new byte[1])==0) return true;
            await stdout.CopyToAsync(Stream.Null);
            return false;
        }
        var read=ReadPixels();
        try
        {
            await using var input = worker.StandardInput.BaseStream;
            await script.CopyToAsync(input,timeout.Token);
            var chunk=new byte[256*1024];
            async Task Send(ushort[] pixels)
            {
                for(int at=0;at<pixels.Length;)
                {
                    int n=Math.Min(chunk.Length/2,pixels.Length-at);
                    MemoryMarshal.AsBytes(pixels.AsSpan(at,n)).CopyTo(chunk);
                    await input.WriteAsync(chunk.AsMemory(0,n*2),timeout.Token);
                    at+=n;
                }
            }
            await Send(display);
            await input.WriteAsync(mask, timeout.Token);
            if(guide!=null) await Send(guide.Space.ForAi(guide.Pixels,guide.Width,guide.Height,timeout.Token));
            if(second!=null) await Send(second.Space.ForAi(second.Pixels,second.Width,second.Height,timeout.Token));
            if (recipe != null) await input.WriteAsync(recipe, timeout.Token);
        }
        catch (IOException) { /* Report the worker's own error below. */ }
        await worker.WaitForExitAsync();
        bool complete=await read;
        string error = await errors;
        token.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested) throw new TimeoutException("本机处理超时，原有编辑已保留。");
        if (worker.ExitCode != 0 || !complete)
        {
            GlowLog.Write("scene." + mode, error: new InvalidDataException(error.Length > 2500 ? error[^2500..] : error));
            throw new InvalidDataException(error.Contains("out of memory", StringComparison.OrdinalIgnoreCase)
                ? "显存不足，请关闭占用显存的其他程序或降低生成尺寸。"
                : error.Contains("generation grid mismatch") ? "模型返回的尺寸与生成请求不符，结果未加入工程。"
                : error.Contains("TextEncodeQwenImage21") && error.Contains("ImportError")
                ? "当前 ComfyUI 缺少千问 2.1 编码节点，请更新或切换到 RealVisXL。"
                : "本地模型未完成处理。详情已写入工作台日志。");
        }
        return (result,labels);
        }
        finally { GpuSlot.Release(); }
    }

    internal static Task<ScenePlate[]> Generate(ushort[] display, byte[] mask, int w, int h, int mode, string prompt,
        float strength, int count, CancellationToken token, bool qwen, int resolution, IProgress<string> progress,
        bool fast=false, int? seed=null,ScenePlate? guide=null,bool flux=false,bool exact=false,int steps=25,ScenePlate? second=null,double? cfgOverride=null) => Task.Run(async () =>
    {
        var recipe = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
            mode, prompt, compiled=true, strength, count, resolution, steps, exact, cfg=cfgOverride??Preferences.FluxCfg/10d,
            seed = seed ?? Random.Shared.Next(1,int.MaxValue-5)
        });
        var (data,_)=await Invoke(flux?"flux":qwen?"qwen":"generate",display,mask,w,h,token,recipe,count,progress,guide:guide,second:second);
        var results = new ScenePlate[count];
        for (int n=0; n<count; n++)
        {
            var pixels = count==1 ? data : data.AsSpan(n*display.Length,display.Length).ToArray();
            results[n]=new ScenePlate(pixels,w,h,RgbSpace.Srgb);
        }
        return results;
    },token);

    internal static Task<byte[]> Scan(ushort[] source, int w, int h, RgbSpace space, RegionMask region,
        int hero, CancellationToken token) => Task.Run(async () =>
    {
        if(w!=region.Width || h!=region.Height)
        {
            source=GenerationGrid.Resize(source,w,h,region.Width,region.Height);
            w=region.Width; h=region.Height;
        }
        var pixels = RemovalPatch.Composite(source, w, h, region.Repairs, space, token);
        var keep = region.SampleArea(GlowArea.Person, w, h, token, hero)!;
        return (await Invoke("scan", space.ForAi(pixels,w,h,token), keep, w,h,token)).Labels;
    }, token);

    internal static Task<ScenePlate> Upscale(ScenePlate source,int model,int tw,int th,double amount,bool lockColor,
        int baseChoice,IProgress<string> progress,CancellationToken token,byte[]? face=null,double sharp=0) => Task.Run(async () =>
    {
        if(!HasUpscaler(model)) throw new FileNotFoundException("未找到本机超分模型，请在超分面板选择其他模型。");

        int w=source.Width,h=source.Height;
        if(tw<w || th<h || (long)tw*th>48000000 || Math.Max(tw,th)>10000)
            throw new InvalidDataException("输出超过 4800 万像素或长边 10000，请降低倍率或选择原候选。");
        var mapped=source.Space.ForAi(source.Pixels,w,h,token);
        var recipe=JsonSerializer.SerializeToUtf8Bytes(new {
            tw,th,sharp,amount=Math.Clamp(amount,0,1),lockColor,model=UpscaleModels[model]
        });
        var (data,_)=await Invoke("upscale",mapped,face??new byte[w*h],w,h,token,recipe,1,progress,outputSamples:checked(tw*th*3));
        token.ThrowIfCancellationRequested();
        string name=$"{tw}×{th} · {Path.GetFileNameWithoutExtension(UpscaleModels[model]).Split('-','_')[^1]} · {amount:P0}";
        var plate=new ScenePlate(data,tw,th,RgbSpace.Srgb,name,baseChoice);
        return plate.RestoreColor(source,mapped,token);
    },token);

    internal static Task<RemovalPatch[]> Rebuild(ushort[] source,int w,int h,RgbSpace space,
        RemovalPatch[][] previous,byte[] mask,string prompt,int resolution,IProgress<string> progress,CancellationToken token,bool flux=false,bool exact=false,int context=25) => Task.Run(async () =>
    {
        var pixels=RemovalPatch.Composite(source,w,h,previous,space,token);
        SceneCrop? crop=null;
        if(exact) (pixels,mask,w,h,crop)=GenerationGrid.Extract(pixels,mask,w,h,resolution,context,token);
        var display=space.ForAi(pixels,w,h,token);
        var recipe=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
            mode=6,prompt,strength=1.0,count=1,resolution,exact,steps=flux?Preferences.FluxSteps:Preferences.QwenSteps,cfg=Preferences.FluxCfg/10d,seed=Random.Shared.Next()
        });
        var (data,_)=await Invoke(flux?"flux":"qwen",display,mask,w,h,token,recipe,1,progress);
        var linear=new Vector3[w*h];
        float Channel(int i)=>Bloom.Decode(data[i]);
        for(int p=0;p<linear.Length;p++)
            linear[p]=new(Channel(3*p),Channel(3*p+1),Channel(3*p+2));
        return new[] {new RemovalPatch(w,h,new(0,0,w,h),mask,0,0,0,linear,crop)};
    },token);

    internal static Task<RemovalPatch[]> Refine(ushort[] source, int w, int h, RgbSpace space,
        RemovalPatch[][] previous, RemovalPatch[] quick, byte[] mask, CancellationToken token,
        bool qwen, string prompt, IProgress<string> progress,int resolution=1024,bool flux=false,bool exact=false) => Task.Run(async () =>
    {
        var pixels = RemovalPatch.Composite(source, w, h, [.. previous, quick], space, token);
        var display = space.ForAi(pixels,w,h,token);
        var recipe = qwen ? System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
            mode=4, prompt, strength=.32, count=1, resolution, exact,steps=flux?Preferences.FluxSteps:Preferences.QwenSteps,cfg=Preferences.FluxCfg/10d, seed=Random.Shared.Next()
        }) : null;
        var (data,_)=await Invoke(flux?"flux":qwen?"qwen":"refine", display, mask, w,h,token,recipe,1,progress);
        // Retain each local fill and its original alpha. Never paste the generated RGB frame.
        // Use only the high frequency change in luma. A constant colour shift cancels out.
        float Delta(int p)
        {
            int i=3*p;
            return (.2126f*(data[i]-display[i]) + .7152f*(data[i+1]-display[i+1])
                + .0722f*(data[i+2]-display[i+2]))/65535f;
        }
        const int edge=RemovalPatch.Edge;
        int step=Math.Max(1,Math.Max(w,h)/800);
        foreach(var patch in quick)
        for(int y=0;y<edge;y++)
        {
            token.ThrowIfCancellationRequested();
            int py=patch.Top+(int)((y+.5)*patch.Side/edge);
            if(py<step || py>=h-step) continue;
            for(int x=0;x<edge;x++)
            {
                int px=patch.Left+(int)((x+.5)*patch.Side/edge);
                if(px<step || px>=w-step) continue;
                int p=py*w+px, dy=step*w;
                if(mask[p]<240 || mask[p-step]<240 || mask[p+step]<240 || mask[p-dy]<240 || mask[p+dy]<240) continue;
                float detail=Delta(p)-.25f*(Delta(p-step)+Delta(p+step)+Delta(p-dy)+Delta(p+dy));
                var color=patch.Linear[y*edge+x];
                float peak=Math.Max(color.X,Math.Max(color.Y,color.Z));
                float gain=1+Math.Clamp(detail*.6f,-.04f,.04f);
                patch.Linear[y*edge+x]=color*Math.Min(gain,1/Math.Max(peak,.001f));
            }
        }
        return quick;
    }, token);
}
