using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

internal static partial class PartParser
{
    private const int Side = 640, Grid = 160;
    private sealed record Subject(Rect Box, float[] Mask, int Size);

    private static RegionMask ParsePeople(BitmapSource image, CancellationToken token)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var whole = Predict(image, token);
        var subjects = Detect(image, token, out var viewport);
        if (subjects.Count == 0) return whole;
        var owners = new byte[w * h];
        var best = new float[owners.Length];
        var runnerUp = new float[owners.Length];
        var guide = new byte[w * h * 3];
        image.CopyPixels(guide, w * 3, 0);
        var options = new ParallelOptions { CancellationToken = token };
        var boxes = new List<Int32Rect>();
        foreach (var subject in subjects)
        {
            var box = subject.Box;
            box.Inflate(box.Width * .12, box.Height * .09);
            box.Intersect(viewport);
            if (box.IsEmpty || box.Width < 2 || box.Height < 2) continue;
            int x0 = (int)((box.X - viewport.X) * w / viewport.Width);
            int y0 = (int)((box.Y - viewport.Y) * h / viewport.Height);
            int x1 = Math.Min(w, (int)Math.Ceiling((box.Right - viewport.X) * w / viewport.Width));
            int y1 = Math.Min(h, (int)Math.Ceiling((box.Bottom - viewport.Y) * h / viewport.Height));
            if (x1 <= x0 || y1 <= y0) continue;
            boxes.Add(new(x0, y0, x1 - x0, y1 - y0));
            byte id = (byte)boxes.Count;
            Parallel.For(y0, y1, options, y =>
            {
                float sy = Math.Clamp((float)((viewport.Y + (y + .5) * viewport.Height / h) / 4 - .5), 0, Grid - 1);
                int v = (int)sy, bottom = Math.Min(v + 1, Grid - 1);
                for (int x = x0; x < x1; x++)
                {
                    float sx = Math.Clamp((float)((viewport.X + (x + .5) * viewport.Width / w) / 4 - .5), 0, Grid - 1);
                    int u = (int)sx, right = Math.Min(u + 1, Grid - 1), p = y * w + x;
                    var m = subject.Mask;
                    float top = float.Lerp(m[v * Grid + u], m[v * Grid + right], sx - u);
                    float low = float.Lerp(m[bottom * Grid + u], m[bottom * Grid + right], sx - u);
                    float score = float.Lerp(top, low, sy - v);
                    if (score > best[p])
                    {
                        runnerUp[p] = best[p];
                        best[p] = score;
                        owners[p] = id;
                    }
                    else runnerUp[p] = Math.Max(runnerUp[p], score);
                }
            });
        }
        if (boxes.Count == 0) return whole;

        // Reparse small costumes at their own scale, preserving the wide shot for context.
        var person = whole.Coverage;
        byte[] hair = whole.Hair?.Coverage ?? new byte[w * h];
        byte[] clothes = whole.Clothes?.Coverage ?? new byte[w * h];
        byte[] face = whole.Face?.Coverage ?? new byte[w * h];
        foreach (int index in Enumerable.Range(0, boxes.Count)
            .OrderByDescending(i => boxes[i].Width * boxes[i].Height).Take(12))
        {
            token.ThrowIfCancellationRequested();
            var b = boxes[index];
            if (b.Width * b.Height > w * h * .80 || Math.Min(b.Width, b.Height) < 30) continue;
            var cropped = new CroppedBitmap(image, b);
            cropped.Freeze();
            var detail = Predict(cropped, token);
            for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
            {
                int p = (y + b.Y) * w + x + b.X, j = y * b.Width + x;
                if (owners[p] != index + 1 || best[p] < .2f) continue;
                person[p] = Math.Max(person[p], detail.Coverage[j]);
                if (detail.Coverage[j] < 90) continue;
                hair[p] = Fuse(hair[p], detail.Hair?.Coverage[j] ?? 0);
                clothes[p] = Fuse(clothes[p], detail.Clothes?.Coverage[j] ?? 0);
                face[p] = Fuse(face[p], detail.Face?.Coverage[j] ?? 0);
            }
        }

        // Freeze confident ownership first. Extend it into unclaimed strands along
        // low-colour-cost paths. Ambiguous overlaps stay outside every local edit.
        var blocked = new bool[owners.Length];
        for (int p = 0; p < owners.Length; p++)
        {
            blocked[p] = runnerUp[p] > .28f && best[p] - runnerUp[p] < .14f;
            if (blocked[p] || best[p] < .46f || person[p] < 20) owners[p] = 0;
        }
        GrowEdges(owners, blocked, person, guide, w, h, token);
        RefineDetails(guide, hair, clothes, face, owners, w, h, options);
        var ids = owners.Distinct().Where(i => i > 0).Order().ToArray();
        if (ids.Length == 0) return whole;
        var compact = new byte[256];
        for (int i = 0; i < ids.Length; i++) compact[ids[i]] = (byte)(i + 1);
        for (int i = 0; i < owners.Length; i++) owners[i] = compact[owners[i]];
        RegionMask? Map(byte[] plane) => plane.Any(a => a >= 128) ? new(plane, w, h, default, default) : null;
        return whole with { Owners = owners, People = ids.Length, Hair = Map(hair), Clothes = Map(clothes), Face = Map(face),
            Interior = ids.Length > 1 ? InnerEdge(owners, blocked, w, h, options) : null };
        static byte Fuse(byte global, byte local) => (byte)((global + local * 3 + 2) / 4);
    }

    // Feather only inward along contested seams. The outer silhouette already has a soft matte.
    private static byte[] InnerEdge(byte[] ids, bool[] blocked, int w, int h, ParallelOptions options)
    {
        var alpha = new byte[ids.Length];
        Parallel.For(0, h, options, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x;
                if (ids[p] == 0) continue;
                int level = 255;
                for (int v = Math.Max(0, y - 2); v <= Math.Min(h - 1, y + 2); v++)
                for (int u = Math.Max(0, x - 2); u <= Math.Min(w - 1, x + 2); u++)
                {
                    int q = v * w + u;
                    if (blocked[q] || (ids[q] != 0 && ids[q] != ids[p]))
                        level = Math.Min(level, Math.Max(Math.Abs(v - y), Math.Abs(u - x)) == 1 ? 105 : 211);
                }
                alpha[p] = (byte)level;
            }
        });
        return alpha;
    }

    private static List<Subject> Detect(BitmapSource image, CancellationToken token, out Rect viewport)
    {
        double scale = Side / (double)Math.Max(image.PixelWidth, image.PixelHeight);
        var resized = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        int w = resized.PixelWidth, h = resized.PixelHeight, dx = (Side - w) / 2, dy = (Side - h) / 2;
        viewport = new Rect(dx, dy, w, h);
        var rgb = new byte[w * h * 3];
        new FormatConvertedBitmap(resized, PixelFormats.Rgb24, null, 0).CopyPixels(rgb, w * 3, 0);
        var tensor = new DenseTensor<float>(new[] { 1, 3, Side, Side });
        var buffer = tensor.Buffer.Span;
        buffer.Fill(114 / 255f);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        for (int c = 0; c < 3; c++)
            buffer[c * Side * Side + (y + dy) * Side + x + dx] = rgb[(y * w + x) * 3 + c] / 255f;
        var session = PeopleSession.Value;
        token.ThrowIfCancellationRequested();
        using var result = session.Run(new[] { NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), tensor) });
        var det = result.Single(t => t.AsTensor<float>().Rank == 3).AsTensor<float>();
        var proto = result.Single(t => t.AsTensor<float>().Rank == 4).AsTensor<float>().ToArray();
        int count = det.Dimensions[2];
        if (det.Dimensions[1] != 116 || proto.Length != 32 * Grid * Grid) throw new InvalidOperationException("多人模型格式不匹配");
        var data = det.ToArray();
        var found = new List<Subject>();
        foreach (int i in Enumerable.Range(0, count).Where(i => data[4 * count + i] >= .28f)
                     .OrderByDescending(i => data[4 * count + i]).Take(160))
        {
            token.ThrowIfCancellationRequested();
            float width = data[2 * count + i], height = data[3 * count + i];
            if (width < 7 || height < 12) continue;
            var box = new Rect(data[i] - width / 2, data[count + i] - height / 2, width, height);
            var padded = box;
            padded.Inflate(width * .09, height * .08);
            var m = new float[Grid * Grid];
            int size = 0;
            for (int y = Math.Max(0, (int)(padded.Top / 4)); y < Math.Min(Grid, padded.Bottom / 4); y++)
            for (int x = Math.Max(0, (int)(padded.Left / 4)); x < Math.Min(Grid, padded.Right / 4); x++)
            {
                int p = y * Grid + x;
                float logit = 0;
                for (int k = 0; k < 32; k++) logit += data[(84 + k) * count + i] * proto[k * Grid * Grid + p];
                m[p] = 1f / (1 + MathF.Exp(-logit));
                if (logit > 0) size++;
            }
            if (size < 10) continue;
            bool duplicate = false;
            foreach (var prev in found)
            {
                if (!box.IntersectsWith(prev.Box)) continue;
                int overlap = 0;
                for (int p = 0; p < m.Length; p++)
                    if (prev.Mask[p] > .5f && m[p] > .5f) overlap++;
                if (overlap > .5 * (size + prev.Size - overlap) || overlap > .85 * Math.Min(size, prev.Size))
                { duplicate = true; break; }
            }
            if (!duplicate) found.Add(new Subject(box, m, size));
            if (found.Count >= 32) break;
        }
        return found.OrderBy(f => f.Box.X + f.Box.Width / 2).ToList();
    }

    private static int Distance(byte[] rgb, int p, int q)
    {
        int result = 0;
        for (int c = 0; c < 3; c++) result += Math.Abs(rgb[3 * p + c] - rgb[3 * q + c]);
        return result;
    }

    private static void GrowEdges(byte[] ids, bool[] blocked, byte[] person, byte[] rgb, int w, int h, CancellationToken token)
    {
        var costs = new int[ids.Length];
        var queue = new PriorityQueue<int, int>();
        int budget = Math.Clamp(Math.Max(w, h) / 24, 16, 80);
        for (int p = 0; p < ids.Length; p++) costs[p] = ids[p] == 0 ? int.MaxValue : 0;
        for (int p = 0; p < ids.Length; p++)
            if (ids[p] != 0) Spread(p, 0);
        while (queue.TryDequeue(out int p, out int cost))
        {
            token.ThrowIfCancellationRequested();
            if (cost == costs[p] && ids[p] != 0) Spread(p, cost);
        }
        void Spread(int p, int cost)
        {
            if (cost != costs[p]) return;
            if (p % w > 0) Visit(p, p - 1, cost);
            if (p % w < w - 1) Visit(p, p + 1, cost);
            if (p >= w) Visit(p, p - w, cost);
            if (p < ids.Length - w) Visit(p, p + w, cost);
        }
        void Visit(int p, int q, int cost)
        {
            if (blocked[q] || person[q] < 42 || costs[q] <= cost) return;
            int next = cost + 1 + Distance(rgb, p, q) / 24 + (person[q] < 120 ? 4 : 0);
            if (next > budget) return;
            if (next < costs[q])
            {
                costs[q] = next;
                ids[q] = ids[p];
                queue.Enqueue(q, next);
            }
            else if (next == costs[q] && ids[q] != ids[p]) ids[q] = 0;
        }
    }

    private static void RefineDetails(byte[] rgb, byte[] hair, byte[] clothes, byte[] face, byte[] owners,
        int w, int h, ParallelOptions options)
    {
        foreach (var plane in new[] { hair, clothes, face })
        {
            var input = (byte[])plane.Clone();
            Parallel.For(0, h, options, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int p = y * w + x;
                    if (owners[p] == 0 || input[p] is 0 or 255) continue;
                    float total = 0, sum = 0;
                    for (int v = Math.Max(0, y - 4); v <= Math.Min(h - 1, y + 4); v += 2)
                    for (int u = Math.Max(0, x - 4); u <= Math.Min(w - 1, x + 4); u += 2)
                    {
                        int q = v * w + u;
                        if (owners[q] != owners[p]) continue;
                        int diff = Distance(rgb, p, q);
                        float weight = 1f / (1 + diff * diff / 1800f);
                        sum += weight * input[q];
                        total += weight;
                    }
                    if (total > 0) plane[p] = (byte)Math.Round(Math.Clamp(sum / total, 0, 255));
                }
            });
        }
    }
}
