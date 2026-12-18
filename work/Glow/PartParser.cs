using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

// Xenova/segformer_b2_clothes, 18 labels. All inference is local to the editor.
internal static partial class PartParser
{
    internal static readonly bool Available=typeof(PartParser).Assembly.GetManifestResourceNames().Contains("Glow.People.onnx");
    private static readonly Lazy<InferenceSession> Session = new(() => Load("Glow.Clothes.onnx"));
    private static readonly Lazy<InferenceSession> PeopleSession = new(() => Load("Glow.People.onnx"));
    private static InferenceSession Load(string name)
    {
        using var model = typeof(PartParser).Assembly.GetManifestResourceStream(name)!;
        byte[] bytes = new byte[model.Length];
        model.ReadExactly(bytes);
        using var settings = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };
        return new InferenceSession(bytes, settings);
    }
    private static readonly SemaphoreSlim Worker = new(1);
    internal static async Task<RegionMask> Parse(BitmapSource original, CancellationToken token)
    {
        if(!Available)throw new System.IO.InvalidDataException("请先在蒙版页使用 API 人物蒙版。");
        await Worker.WaitAsync(token);
        try { return await Task.Run(() => ParsePeople(original, token), token); }
        finally { Worker.Release(); }
    }

    private static RegionMask Predict(BitmapSource image, CancellationToken token)
    {
        const int edge = 512;
        int w = image.PixelWidth, h = image.PixelHeight;
        var scaled = new TransformedBitmap(image, new ScaleTransform((double)edge / w, (double)edge / h));
        var rgb = new FormatConvertedBitmap(scaled, PixelFormats.Rgb24, null, 0);
        var sample = new byte[edge * edge * 3];
        rgb.CopyPixels(sample, edge * 3, 0);
        float[] mean = [.485f, .456f, .406f], std = [.229f, .224f, .225f];
        var input = new DenseTensor<float>(new[] { 1, 3, edge, edge });
        for (int i = 0; i < edge * edge; i++)
            for (int c = 0; c < 3; c++)
                input.Buffer.Span[c * edge * edge + i] = (sample[i * 3 + c] / 255f - mean[c]) / std[c];
        var session = Session.Value;
        token.ThrowIfCancellationRequested();
        using var result = session.Run(new[] { NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input) });
        var logits = result.First().AsTensor<float>();
        int rows = logits.Dimensions[2], cols = logits.Dimensions[3];
        var scores = logits.ToArray();
        var planes = Enumerable.Range(0, 4).Select(_ => new byte[rows * cols]).ToArray();
        for (int i = 0; i < rows * cols; i++)
        {
            float peak = float.NegativeInfinity;
            for (int k = 0; k < 18; k++) peak = Math.Max(peak, scores[k * rows * cols + i]);
            float sum = 0, hair = 0, outfit = 0, face = 0, bg = 0;
            for (int k = 0; k < 18; k++)
            {
                float value = MathF.Exp(scores[k * rows * cols + i] - peak);
                sum += value;
                if (k == 0) bg = value;
                else if (k == 2) hair = value;
                else if (k == 11) face = value;
                else if (k is 1 or 3 or >= 4 and <= 10 or 16 or 17) outfit += value;
            }
            planes[0][i] = Alpha(1 - bg / sum);
            planes[1][i] = Alpha(hair / sum);
            planes[2][i] = Alpha(outfit / sum);
            planes[3][i] = Alpha(face / sum);
        }
        // Joint upsampling: prefer neighbours whose colour matches the full preview.
        // This keeps a bright wig edge from bleeding as far into a dark costume.
        var guide = new byte[w * h * 3];
        image.CopyPixels(guide, w * 3, 0);
        var high = planes.Select(_ => new byte[w * h]).ToArray();
        Parallel.For(0, h, new ParallelOptions { CancellationToken = token }, y =>
        {
            float sy = Math.Clamp((y + .5f) * rows / h - .5f, 0, rows - 1);
            int top = (int)sy;
            Span<float> sums = stackalloc float[4];
            for (int x = 0; x < w; x++)
            {
                float sx = Math.Clamp((x + .5f) * cols / w - .5f, 0, cols - 1);
                int left = (int)sx, p = y * w + x;
                sums.Clear();
                float total = 0;
                for (int v = top; v <= Math.Min(rows - 1, top + 1); v++)
                for (int u = left; u <= Math.Min(cols - 1, left + 1); u++)
                {
                    int q = (int)((v + .5f) * h / rows) * w + (int)((u + .5f) * w / cols);
                    int diff = 0;
                    for (int c = 0; c < 3; c++)
                    {
                        int d = guide[3 * p + c] - guide[3 * q + c];
                        diff += d * d;
                    }
                    float weight = (1 - Math.Abs(v - sy)) * (1 - Math.Abs(u - sx)) / (1 + diff / 3600f);
                    total += weight;
                    for (int k = 0; k < 4; k++) sums[k] += planes[k][v * cols + u] * weight;
                }
                for (int k = 0; k < 4; k++) high[k][p] = (byte)MathF.Round(sums[k] / total);
            }
        });
        RegionMask? Part(int k) => high[k].Any(x => x >= 128) ? new(high[k], w, h, default, default) : null;
        return new RegionMask(high[0], w, h, default, default)
            { Hair = Part(1), Clothes = Part(2), Face = Part(3), Parsed = true };

        static byte Alpha(float p) => (byte)Math.Round(Math.Clamp((p - .08f) / .84f, 0, 1) * 255);
    }
}
