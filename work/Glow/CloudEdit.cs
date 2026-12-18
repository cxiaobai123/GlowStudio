using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

// Only created after per-request approval. Never included in a project or a background job.
internal sealed partial record CloudEdit(int Provider, Uri Endpoint, string Model, string Key)
{
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromMinutes(8),MaxResponseContentBufferSize=48*1024*1024};

    static byte[] Encode(ushort[] rgb,int w,int h)
    {
        var bytes=new byte[rgb.Length];
        for(int i=0;i<bytes.Length;i++)bytes[i]=(byte)((rgb[i]+128)/257);
        var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,bytes,w*3);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=new MemoryStream();
        png.Save(stream);
        return stream.ToArray();
    }

    HttpRequestMessage Request(byte[][] images,string prompt)
    {
        var req=new HttpRequestMessage(HttpMethod.Post,Endpoint);
        if(Provider==1) req.Headers.Add("x-goog-api-key",Key);
        else if(Key.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",Key);
        if(Provider==1)
        {
            var parts=images.Select(img=>(object)new {inlineData=new {mimeType="image/png",data=img}}).ToList();
            parts.Add(new {text=prompt});
            req.Content=JsonContent.Create(new {contents=new[]{new {role="user",parts}},
                generationConfig=new {responseModalities=new[]{"TEXT","IMAGE"}}});
        }
        else if(Provider==2)
        {
            var content=images.Select(img=>(object)new {image="data:image/png;base64,"+Convert.ToBase64String(img)}).ToList();
            content.Add(new {text=prompt});
            req.Content=JsonContent.Create(new {model=Model,input=new {messages=new[]{new {role="user",content}}},parameters=new {n=1}});
        }
        else
        {
            var f=new MultipartFormDataContent();
            req.Content=f;
            f.Add(new StringContent(Model),"model");
            f.Add(new StringContent(prompt),"prompt");
            if(Provider==0)f.Add(new StringContent("auto"),"size");
            for(int i=0;i<images.Length;i++)
            {
                var body=new ByteArrayContent(images[i]);
                body.Headers.ContentType=new MediaTypeHeaderValue("image/png");
                f.Add(body,images.Length==1?"image":"image[]",$"input{i+1}.png");
            }
        }
        return req;
    }

    static string Result(JsonElement root)
    {
        if(root.ValueKind==JsonValueKind.Object)
        {
            foreach(var name in new[]{"b64_json","url","image","data"})
                if(root.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String)return v.GetString()!;
            foreach(var name in new[]{"output","choices","message","content","candidates","parts","inlineData","inline_data","data"})
                if(root.TryGetProperty(name,out var child)&&Result(child) is {Length:>0} s)return s;
        }
        if(root.ValueKind==JsonValueKind.Array)
            foreach(var item in root.EnumerateArray())if(Result(item) is {Length:>0} s)return s;
        return "";
    }

    static ScenePlate Decode(byte[] data,int w,int h)
    {
        using var stream=new MemoryStream(data);
        var b=new BitmapImage();
        b.BeginInit();b.StreamSource=stream;b.CacheOption=BitmapCacheOption.OnLoad;
        b.DecodePixelWidth=w;b.EndInit();
        if(b.PixelHeight<1||Math.Abs(b.PixelHeight/(double)h-1)>.3)
            throw new InvalidDataException("返回图片比例相差过大，请指定保持原构图，或换用支持此比例的模型。");
        BitmapSource img=b;
        if(b.PixelHeight<h)
        {
            double scale=h/(double)b.PixelHeight;
            img=new TransformedBitmap(b,new ScaleTransform(scale,scale));
        }
        if(img.PixelWidth!=w||img.PixelHeight!=h)
            img=new CroppedBitmap(img,new System.Windows.Int32Rect((img.PixelWidth-w)/2,(img.PixelHeight-h)/2,w,h));
        var rgb=new FormatConvertedBitmap(img,PixelFormats.Rgb24,null,0);
        var raw=new byte[w*h*3];rgb.CopyPixels(raw,w*3,0);
        var pixels=new ushort[raw.Length];
        for(int i=0;i<raw.Length;i++)pixels[i]=(ushort)(raw[i]*257);
        return new ScenePlate(pixels,w,h,RgbSpace.Srgb);
    }

    public async Task<ScenePlate[]> Run(ushort[] rgb,int w,int h,string prompt,ScenePlate? first,ScenePlate? second,
        IProgress<string> progress,CancellationToken token)
    {
        try
        {
            progress.Report("正在准备无文件信息的 sRGB 副本…");
            var images=new List<byte[]>{Encode(rgb,w,h)};
            foreach(var p in new[]{first,second})if(p!=null)
                images.Add(Encode(p.Space.ForAi(p.Pixels,p.Width,p.Height,token),p.Width,p.Height));
            if(images.Sum(x=>x.Length)>28*1024*1024)throw new InvalidDataException("图片过大，请减小生成尺寸或参考图。");
            token.ThrowIfCancellationRequested();
            using var request=Request(images.ToArray(),prompt);
            progress.Report($"已提交至 {Endpoint.Host} · 等待返回，取消不会自动退款");
            using var response=await Client.SendAsync(request,token);
            if(!response.IsSuccessStatusCode)
                throw new InvalidDataException((int)response.StatusCode switch{
                    401 or 403=>"密钥无效或无模型权限。",429=>"请求过多或额度不足，请检查账户。",
                    400 or 422=>"服务拒绝了参数，请检查模型、参考图数量、提示词和尺寸。",
                    404=>"找不到接口或模型，请核对地址及模型名称。",
                    _=>$"服务返回 HTTP {(int)response.StatusCode}，请在服务商后台查看。"});
            using var json=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
            string result=Result(json.RootElement);
            if(result.Length==0)throw new InvalidDataException("服务未返回可用图片，请检查模型是否支持图片编辑。");
            byte[] data;
            if(result.StartsWith("https://",StringComparison.OrdinalIgnoreCase))
            {
                var uri=new Uri(result);
                if(uri.IsLoopback||uri.HostNameType!=UriHostNameType.Dns||uri.UserInfo.Length!=0||!uri.IsDefaultPort)
                    throw new InvalidDataException("无法使用此图片地址。");
                // Never forward the API credential to the image host.
                using var file=await Client.GetAsync(uri,token);
                file.EnsureSuccessStatusCode();
                data=await file.Content.ReadAsByteArrayAsync(token);
            }
            else data=Convert.FromBase64String(result[(result.IndexOf(',')+1)..]);
            token.ThrowIfCancellationRequested();
            return [Decode(data,w,h)];
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(OperationCanceledException){throw new InvalidDataException("等待超时，请先查看服务商任务记录，避免重复扣费。");}
        catch(InvalidDataException){throw;}
        catch(HttpRequestException){throw new InvalidDataException("网络或图片下载失败，请检查连接及服务商任务记录。");}
        catch(Exception){throw new InvalidDataException("无法读取服务返回的图片，请检查接口协议和输出格式。");}
    }
}
