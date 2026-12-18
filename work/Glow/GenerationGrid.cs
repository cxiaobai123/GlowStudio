using System.IO;
using ImageMagick;

namespace CaptureOneGlow;

internal sealed record SceneCrop(int X,int Y,int W,int H,int FullW,int FullH);

internal static class GenerationGrid
{
    internal static (int Width,int Height) Size(int w,int h,int edge)
    {
        double ratio=(double)Math.Max(w,h)/Math.Min(w,h);
        int shortEdge=Math.Max(1,(int)Math.Round(edge/ratio));
        return w>=h?(edge,shortEdge):(shortEdge,edge);
    }

    internal static (ushort[] Pixels,byte[] Mask,int Width,int Height,SceneCrop Crop) Extract(
        ushort[] input,byte[] mask,int w,int h,int edge,int context,CancellationToken token)
    {
        int l=w,t=h,r=0,b=0;
        for(int y=0;y<h;y++){
            token.ThrowIfCancellationRequested();
            for(int x=0;x<w;x++) if(mask[y*w+x]>0)
            {
                l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);
            }
        }
        if(r<=l||b<=t) throw new InvalidDataException("选区为空，请先补选需要修复的区域。");
        int pad=Math.Max(48,Math.Max(r-l,b-t)*context/100);
        l=Math.Max(0,l-pad);r=Math.Min(w,r+pad);t=Math.Max(0,t-pad);b=Math.Min(h,b+pad);
        int cw=r-l,ch=b-t;
        var (tw,th)=Size(cw,ch,edge);
        if(Math.Max(tw,th)>10000 || Math.Min(tw,th)<64) throw new InvalidDataException("选区过窄，请扩大周边范围。");
        ushort[] rgb=new ushort[checked(cw*ch*3)];
        byte[] alpha=new byte[tw*th];
        for(int y=0;y<ch;y++) Array.Copy(input,3*((y+t)*w+l),rgb,3*y*cw,3*cw);
        for(int y=0;y<th;y++){
            token.ThrowIfCancellationRequested();
            int row=(t+(int)((y+.5)*ch/th))*w+l;
            for(int x=0;x<tw;x++) alpha[y*tw+x]=mask[row+(int)((x+.5)*cw/tw)];
        }
        return (Resize(rgb,cw,ch,tw,th),alpha,tw,th,new(l,t,cw,ch,w,h));
    }

    // Freeze the actual painted selection on the source grid, independently of model alignment.
    internal static byte[] Freeze(byte[] mask,SceneCrop c)
    {
        var selected=new byte[checked(c.W*c.H)];
        for(int row=0;row<c.H;row++)
            Array.Copy(mask,(row+c.Y)*c.FullW+c.X,selected,row*c.W,c.W);
        return selected;
    }
    internal static byte[] Place(byte[] selected,SceneCrop c,int w,int h,CancellationToken token)
    {
        var alpha=new byte[checked(w*h)];
        for(int y=0;y<h;y++)
        {
            token.ThrowIfCancellationRequested();
            int sy=(int)((y+.5)*c.FullH/h)-c.Y;
            if((uint)sy>=c.H)continue;
            for(int x=0;x<w;x++)
            {
                int sx=(int)((x+.5)*c.FullW/w)-c.X;
                if((uint)sx<c.W) alpha[y*w+x]=selected[sy*c.W+sx];
            }
        }
        return alpha;
    }

    internal static ushort[] Resize(ushort[] src,int w,int h,int tw,int th)
    {
        if(w==tw && h==th) return src;
        using var image=new MagickImage(MagickColors.Black,(uint)w,(uint)h);
        image.ColorType=ColorType.TrueColor;
        image.ImportPixels(src,new PixelImportSettings((uint)w,(uint)h,StorageType.Quantum,"RGB"));
        image.Resize(new MagickGeometry((uint)tw,(uint)th){IgnoreAspectRatio=true},FilterType.Lanczos);
        using var buffer=image.GetPixels();
        return buffer.ToShortArray("RGB")??throw new InvalidDataException("无法缩放选区。");
    }
}
