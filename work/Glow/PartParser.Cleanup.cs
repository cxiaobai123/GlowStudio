using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Numerics;
using System.IO;

namespace CaptureOneGlow;

internal static partial class PartParser
{
    private static readonly Lazy<InferenceSession> Lama = new(() => Load("Glow.Lama.onnx"));

    internal static async Task<RemovalPatch[]> Repair(ushort[] source, int w, int h, RgbSpace space,
        RemovalPatch[][] previous, byte[] alpha, IProgress<string> progress, CancellationToken token)
    {
        await Worker.WaitAsync(token);
        try
        {
            return await Task.Run(() =>
            {
                var rgb = space.ForDisplay(RemovalPatch.Composite(source, w, h, previous, space, token), w, h, token: token);
                var groups = Islands(alpha, w, h);
                if (groups.Count == 0) throw new InvalidDataException("请先涂红需要清除的区域。");
                var patches = new List<RemovalPatch>();
                foreach (var (box, mask) in groups)
                {
                    token.ThrowIfCancellationRequested();
                    progress.Report($"正在本地清场  {patches.Count + 1} / {groups.Count}");
                    patches.Add(PredictRepair(rgb, alpha, w, h, box, mask, token));
                }
                return patches.ToArray();
            }, token);
        }
        finally { Worker.Release(); }
    }

    // Group nearby marks. A small distracting object gets its own crop instead of shrinking the entire frame.
    private static List<(MaskBounds, byte[])> Islands(byte[] alpha, int w, int h)
    {
        const int cell = 48;
        int cols = (w + cell - 1) / cell, rows = (h + cell - 1) / cell;
        var grid = new int[cols * rows];
        for (int i = 0; i < alpha.Length; i++)
            if (alpha[i] != 0) grid[(i / w / cell) * cols + i % w / cell] = -1;
        var result = new List<(MaskBounds, byte[])>();
        var queue = new Queue<int>();
        for (int start = 0; start < grid.Length; start++)
        {
            if (grid[start] != -1) continue;
            int group = result.Count + 1;
            grid[start] = group;
            queue.Enqueue(start);
            int l = w, t = h, r = 0, b = 0;
            while (queue.TryDequeue(out int k))
            {
                int cx = k % cols, cy = k / cols;
                for (int y = cy * cell; y < Math.Min(h, (cy + 1) * cell); y++)
                for (int x = cx * cell; x < Math.Min(w, (cx + 1) * cell); x++)
                    if (alpha[y * w + x] > 0)
                    {
                        l = Math.Min(l, x); t = Math.Min(t, y);
                        r = Math.Max(r, x + 1); b = Math.Max(b, y + 1);
                    }
                for (int y = Math.Max(0, cy - 1); y <= Math.Min(rows - 1, cy + 1); y++)
                for (int x = Math.Max(0, cx - 1); x <= Math.Min(cols - 1, cx + 1); x++)
                {
                    int p = y * cols + x;
                    if (grid[p] != -1) continue;
                    grid[p] = group;
                    queue.Enqueue(p);
                }
            }
            var crop = new byte[(r - l) * (b - t)];
            for (int y = t; y < b; y++)
            for (int x = l; x < r; x++)
                if (grid[y / cell * cols + x / cell] == group) crop[(y - t) * (r - l) + x - l] = alpha[y * w + x];
            result.Add((new(l,t,r,b), crop));
        }
        return result;
    }

    private static RemovalPatch PredictRepair(ushort[] rgb, byte[] alpha, int w, int h,
        MaskBounds box, byte[] crop, CancellationToken token)
    {
        const int n = RemovalPatch.Edge, plane = n * n;
        int size = Math.Max(box.Width, box.Height);
        int side = Math.Max(192, size + Math.Max(64, size / 2));
        int left = Offset(box.Left, box.Right, w), top = Offset(box.Top, box.Bottom, h);
        int Offset(int start, int end, int limit) => Math.Clamp((start + end - side) / 2,
            Math.Min(0, limit - side), Math.Max(0, limit - side));
        var image = new DenseTensor<float>(new[] { 1, 3, n, n });
        var mask = new DenseTensor<float>(new[] { 1, 1, n, n });
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            int ix = Math.Clamp(left + (int)((x + .5) * side / n), 0, w - 1);
            int iy = Math.Clamp(top + (int)((y + .5) * side / n), 0, h - 1);
            int p = iy * w + ix, q = y * n + x;
            mask.Buffer.Span[q] = alpha[p] == 0 ? 0 : 1;
            for (int c = 0; c < 3; c++) image.Buffer.Span[c * plane + q] = rgb[3 * p + c] / 65535f;
        }
        for (int y = 0; y < box.Height; y++)
        for (int x = 0; x < box.Width; x++)
            if (crop[y * box.Width + x] != 0)
                mask.Buffer.Span[(box.Top + y - top) * n / side * n + (box.Left + x - left) * n / side] = 1;
        token.ThrowIfCancellationRequested();
        var session = Lama.Value;
        using var options = new RunOptions();
        using var cancel = token.Register(() => options.Terminate = true);
        using var output = session.Run(new[] { NamedOnnxValue.CreateFromTensor("image", image),
            NamedOnnxValue.CreateFromTensor("mask", mask) }, session.OutputMetadata.Keys.ToArray(), options);
        token.ThrowIfCancellationRequested();
        var values = output.First().AsTensor<float>().ToArray();
        if (values.Length != plane * 3) throw new InvalidDataException("清场模型返回的尺寸不匹配。");
        var colors = new Vector3[plane];
        float Channel(int i) => Bloom.Decode((ushort)Math.Clamp((int)Math.Round(values[i] * 257), 0, 65535));
        for (int p = 0; p < plane; p++) colors[p] = new(Channel(p), Channel(p + plane), Channel(p + 2 * plane));
        return new RemovalPatch(w, h, box, crop, left, top, side, colors);
    }
}
