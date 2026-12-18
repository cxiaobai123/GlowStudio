using System.Numerics;

namespace CaptureOneGlow;

// An accepted repair is frozen. Export never reruns the model or converts the untouched photo to sRGB.
internal sealed record RemovalPatch(int Width, int Height, MaskBounds Box, byte[] Alpha,
    int Left, int Top, int Side, Vector3[] Linear,SceneCrop? Crop=null)
{
    internal const int Edge = 512;

    internal static ushort[] Composite(ushort[] input, int w, int h, RemovalPatch[][] passes,
        RgbSpace space, CancellationToken token)
    {
        if (passes.Length == 0) return input;
        var output = (ushort[])input.Clone();
        foreach (var pass in passes)
        foreach (var patch in pass)
            patch.Blend(output, w, h, space, token);
        return output;
    }

    private void Blend(ushort[] output, int w, int h, RgbSpace space, CancellationToken token)
    {
        var b = Box;
        bool fullFrame = Side == 0;
        int gridWidth = fullFrame ? Width : Edge, gridHeight = fullFrame ? Height : Edge;
        double sx = Width / (double)w, sy = Height / (double)h, ox=0,oy=0;
        if(Crop is { } c)
        {
            sx*=c.FullW/(double)c.W;sy*=c.FullH/(double)c.H;
            ox=c.X*(double)Width/c.W;oy=c.Y*(double)Height/c.H;
        }
        int x0 = (int)((b.Left+ox) / sx), x1 = Math.Min(w, (int)Math.Ceiling((b.Right+ox) / sx));
        int y0 = (int)((b.Top+oy) / sy), y1 = Math.Min(h, (int)Math.Ceiling((b.Bottom+oy) / sy));
        Parallel.For(y0, y1, new ParallelOptions { CancellationToken = token }, y =>
        {
            double py = (y + .5) * sy-oy;
            if(py<0) return;
            int row = (int)py - b.Top;
            if ((uint)row >= b.Height) return;
            float v = Math.Clamp((float)((fullFrame ? py : (py - Top) * Edge / Side) - .5), 0, gridHeight - 1);
            int j = (int)v, bottom = Math.Min(j + 1, gridHeight - 1);
            for (int x = x0; x < x1; x++)
            {
                double px = (x + .5) * sx-ox;
                if(px<0) continue;
                int col = (int)px - b.Left;
                if ((uint)col >= b.Width) continue;
                float a = Alpha[row * b.Width + col] / 255f;
                if (a <= 0) continue;
                float u = Math.Clamp((float)((fullFrame ? px : (px - Left) * Edge / Side) - .5), 0, gridWidth - 1);
                int i = (int)u, right = Math.Min(i + 1, gridWidth - 1);
                var topLine = Vector3.Lerp(Linear[j * gridWidth + i], Linear[j * gridWidth + right], u - i);
                var bottomLine = Vector3.Lerp(Linear[bottom * gridWidth + i], Linear[bottom * gridWidth + right], u - i);
                var rgb = space.FromDisplay(Vector3.Lerp(topLine, bottomLine, v - j));
                int p = (y * w + x) * 3;
                for (int c = 0; c < 3; c++)
                    output[p + c] = space.Encode(c, float.Lerp(space.Decode(c, output[p + c]), rgb[c], a));
            }
        });
    }
}
