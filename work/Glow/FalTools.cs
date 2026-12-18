using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

internal sealed partial record CloudEdit
{
    internal const string FalHost="https://fal.run/fal-ai/";
    static readonly HttpClient Fal=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromMinutes(7),MaxResponseContentBufferSize=192*1024*1024};

    static string Png(byte[] bytes)
    {
        if(bytes.Length>24*1024*1024)throw new InvalidDataException("上传副本过大，请降低输入尺寸。");
        return "data:image/png;base64,"+Convert.ToBase64String(bytes);
    }
    static byte[] BitmapPng(BitmapSource frame)
    {
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(frame));
        using var s=new MemoryStream();
        enc.Save(s);return s.ToArray();
    }

    async Task<byte[]> SendFal(string model,object body,string field,CancellationToken token)
    {
        if(Provider!=4||Endpoint.AbsoluteUri!=FalHost)throw new InvalidOperationException("请选择 fal.ai。");
        try
        {
            using var msg=new HttpRequestMessage(HttpMethod.Post,FalHost+model);
            msg.Headers.Authorization=new AuthenticationHeaderValue("Key",Key);
            msg.Headers.Add("X-Fal-Store-IO","0");
            msg.Content=JsonContent.Create(body);
            using var res=await Fal.SendAsync(msg,token);
            if(!res.IsSuccessStatusCode)throw new InvalidDataException((int)res.StatusCode switch{
                401 or 403=>"请检查 fal 密钥、权限与余额。",
                402=>"fal 额度不足。",429=>"请求过多，请稍后再试。",
                413 or 422=>"服务不接受此输入，请减小图片尺寸或检查描述。",
                _=>$"fal 返回 HTTP {(int)res.StatusCode}，请查看服务商记录。"});
            using var json=JsonDocument.Parse(await res.Content.ReadAsByteArrayAsync(token));
            var result=json.RootElement.GetProperty(field);
            if(field=="images") result=result[0];
            var url=result.GetProperty("url").GetString()!;
            if(url.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase)&&url.Contains(";base64,"))
                return Convert.FromBase64String(url[(url.IndexOf(',')+1)..]);
            if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsDefaultPort||
                uri.UserInfo!=""||!new[]{"fal.media","fal.ai","fal.run"}.Any(h=>uri.IdnHost==h||uri.IdnHost.EndsWith("."+h,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("图片链接来源未获允许，已停止下载。");
            // A separate request keeps the service key off the CDN.
            return await Fal.GetByteArrayAsync(uri,token);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(InvalidDataException){throw;}
        catch(Exception){throw new InvalidDataException("fal 请求或结果读取失败。请先核对服务商记录，避免重复计费。");}
    }
    static BitmapSource ReadPng(byte[] bytes,int w,int h,bool upscale=false)
    {
        using var ms=new MemoryStream(bytes);
        var decoder=new PngBitmapDecoder(ms,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        var f=decoder.Frames[0];
        if((long)f.PixelWidth*f.PixelHeight>52_000_000 || Math.Abs((double)f.PixelWidth*h/w/f.PixelHeight-1)>.025 ||
            upscale&&(f.PixelWidth<w-2||f.PixelHeight<h-2))
            throw new InvalidDataException("返回图片尺寸或比例不符，已保留原图。");
        var copy=new WriteableBitmap(f);copy.Freeze();return copy;
    }

    static ScenePlate FalPlate(byte[] data,int w,int h,bool upscale=false)
    {
        BitmapSource img=ReadPng(data,w,h,upscale);
        if(img.PixelWidth!=w||img.PixelHeight!=h)
            img=new TransformedBitmap(img,new ScaleTransform(w/(double)img.PixelWidth,h/(double)img.PixelHeight));
        var rgb=new FormatConvertedBitmap(img,PixelFormats.Rgb24,null,0);
        var bytes=new byte[checked(w*h*3)];
        rgb.CopyPixels(bytes,3*w,0);
        return new ScenePlate(Array.ConvertAll(bytes,v=>(ushort)(v*257)),w,h,RgbSpace.Srgb);
    }

    internal async Task<RegionMask> Portrait(BitmapSource input,int w,int h,CancellationToken token)
    {
        var rgb=new FormatConvertedBitmap(input,PixelFormats.Rgb24,null,0);
        var data=await SendFal("birefnet",new {model="Portrait",image_url=Png(BitmapPng(rgb)),
            output_mask=true,output_format="png",sync_mode=true,operating_resolution="2048x2048"},"mask_image",token);
        token.ThrowIfCancellationRequested();
        var img=ReadPng(data,w,h);
        BitmapSource mask=new FormatConvertedBitmap(img,PixelFormats.Gray8,null,0);
        if(img.PixelWidth!=w||img.PixelHeight!=h)
            mask=new TransformedBitmap(mask,new ScaleTransform(w/(double)img.PixelWidth,h/(double)img.PixelHeight));
        byte[] coverage=new byte[w*h];mask.CopyPixels(coverage,w,0);
        if(!coverage.Any(x=>x>127)||!coverage.Any(x=>x<128))throw new InvalidDataException("未得到有效前景，已保留原蒙版。");
        return new RegionMask(coverage,w,h,default,default);
    }

    internal async Task<ScenePlate[]> Fill(ushort[] rgb,byte[] mask,int w,int h,string prompt,CancellationToken token)
    {
        var alpha=BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,mask,w);
        var data=await SendFal("flux-pro/v1/fill",new {prompt,image_url=Png(Encode(rgb,w,h)),
            mask_url=Png(BitmapPng(alpha)),output_format="png",sync_mode=true,num_images=1},"images",token);
        token.ThrowIfCancellationRequested();
        return [FalPlate(data,w,h)];
    }

    internal async Task<ScenePlate> Enlarge(ScenePlate source,int w,int h,int index,double detail,bool color,
        byte[]? face,double sharp,CancellationToken token)
    {
        int sw=source.Width,sh=source.Height;
        var mapped=source.Space.ForAi(source.Pixels,sw,sh,token);
        var scale=Math.Max((double)w/sw,(double)h/sh);
        var data=await SendFal("esrgan",new {image_url=Png(Encode(mapped,sw,sh)),scale,
            model="RealESRGAN_x4plus",face=false,output_format="png"},"image",token);
        token.ThrowIfCancellationRequested();
        var hi=FalPlate(data,w,h,true).Pixels;
        var lo=GenerationGrid.Resize(mapped,sw,sh,w,h);
        Parallel.For(0,h,new ParallelOptions{CancellationToken=token},y=>{
            for(int x=0;x<w;x++){
                int i=3*(y*w+x);
                double safe=face==null?1:1-.85*face[(int)((y+.5)*sh/h)*sw+(int)((x+.5)*sw/w)]/255;
                double delta=.2126*(hi[i]-lo[i])+.7152*(hi[i+1]-lo[i+1])+.0722*(hi[i+2]-lo[i+2]);
                for(int c=i;c<i+3;c++){
                    double edge=x==0||y==0||x==w-1||y==h-1?0:lo[c]-.25*(lo[c-3]+lo[c+3]+lo[c-3*w]+lo[c+3*w]);
                    hi[c]=(ushort)Math.Clamp(lo[c]+safe*(detail*(color?delta:hi[c]-lo[c])+sharp*edge),0,65535);
                }
            }
        });
        return new ScenePlate(hi,w,h,RgbSpace.Srgb,$"{w}×{h} · API Real-ESRGAN",index).RestoreColor(source,mapped,token);
    }
}
