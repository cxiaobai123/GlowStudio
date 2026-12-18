using System.Numerics;

namespace CaptureOneGlow;

internal readonly record struct RegionTone(double Exposure, double Saturation);
internal enum GlowArea { Whole, Person, Background, Face, Hair, Clothes, Cleanup, Freehand }
internal readonly record struct PartKey(int Owner, GlowArea Area);
internal sealed class PartHistory
{
    internal Stack<PartFix> Undo { get; } = new();
    internal Stack<PartFix> Redo { get; } = new();
}

internal sealed record PartFix(MaskEdit[] Strokes, int Grow, int Feather)
{
    internal static readonly PartFix Empty = new([], 0, 0);
    [System.Text.Json.Serialization.JsonInclude] internal int[] Targets { get; init; } = [];
    [System.Text.Json.Serialization.JsonInclude] internal byte[]? Scene { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal int Hero { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal int Categories { get; init; } = 1 | 2; // People and equipment. Other objects and shadows are opt-in.
    internal bool Active => Scene != null || Strokes.Length != 0 || Grow != 0 || Feather != 0 || Targets.Length > 0;

    // Radii are converted from AI grid units to the output scale before rasterization.
    internal void Apply(byte[] pixels, int w, int h, CancellationToken token)
    {
        if (Strokes.Length > 0)
            MaskRaster.Render(new ProtectionMask(Strokes, false), w, h, cancellationToken: token, baseline: pixels);
        if (Grow == 0 && Feather == 0) return;
        var scratch = new byte[pixels.Length];
        var options = new ParallelOptions { CancellationToken = token };
        if (Grow != 0) Filter(Math.Abs(Grow), false);
        if (Feather > 0)
        {
            Filter(Feather, true);
            Filter(Feather, true);
        }

        void Filter(int radius, bool blur)
        {
            Pass(pixels, scratch, w, h, true);
            Pass(scratch, pixels, h, w, false);
            void Pass(byte[] src, byte[] dst, int length, int lines, bool horizontal)
            {
                int step = horizontal ? 1 : w;
                Parallel.For(0, lines, options, line =>
                {
                    int start = horizontal ? line * w : line;
                    int sum = 0, head = 0, tail = 0;
                    int capacity = 2 * radius + 2;
                    Span<int> queue = capacity <= 512 ? stackalloc int[capacity] : new int[capacity];
                    for (int x = 0; x < length + radius; x++)
                    {
                        int expired = x - 2 * radius - 1;
                        if (blur)
                        {
                            if (x < length) sum += src[start + x * step];
                            if (expired >= 0) sum -= src[start + expired * step];
                        }
                        else
                        {
                            if (head < tail && queue[head % queue.Length] <= expired) head++;
                            if (x < length)
                            {
                                int value = src[start + x * step];
                                while (tail > head)
                                {
                                    int last = src[start + queue[(tail - 1) % queue.Length] * step];
                                    if (Grow > 0 ? last > value : last < value) break;
                                    tail--;
                                }
                                queue[tail++ % queue.Length] = x;
                            }
                        }
                        if (x < radius) continue;
                        int n = Math.Min(x + 1, length) - Math.Max(expired + 1, 0);
                        dst[start + (x - radius) * step] = blur ? (byte)((sum + n / 2) / n)
                            : src[start + queue[head % queue.Length] * step];
                    }
                });
            }
        }
    }
}
internal readonly record struct LocalLook(double Glow, double Radius, double Threshold, ColorGrade Color)
{
    internal bool Active => Glow > 0 || Color.Active;
    internal static LocalLook Neutral => new(0, 2.2, .48, default);
}

internal sealed record RegionMask(byte[] Coverage, int Width, int Height, RegionTone Person, RegionTone Background)
{
    [System.Text.Json.Serialization.JsonInclude] internal bool PendingPeople { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal RegionMask? Hair { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal bool Parsed { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal RegionMask? Clothes { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal byte[]? Owners { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal byte[]? Interior { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal int People { get; init; }
    internal int CentralPerson()
    {
        if (Owners == null || People < 2) return People;
        var scores = new double[People + 1];
        for (int i = 0; i < Owners.Length; i++)
        {
            if (Owners[i] == 0) continue;
            double dx = (i % Width + .5) / Width - .5, dy = (i / Width + .5) / Height - .5;
            scores[Owners[i]] += 1 / (1 + 22 * dx * dx + 8 * dy * dy);
        }
        return Array.IndexOf(scores, scores.Max());
    }
    [System.Text.Json.Serialization.JsonInclude] internal Dictionary<PartKey, LocalLook> Looks { get; init; } = [];
    [System.Text.Json.Serialization.JsonInclude] internal Dictionary<PartKey, PartFix> Fixes { get; init; } = [];
    internal PartFix Fix(PartKey key) => Fixes.GetValueOrDefault(key, PartFix.Empty);
    internal RegionMask SetFix(PartKey key, PartFix fix)
    {
        var copy = new Dictionary<PartKey, PartFix>(Fixes);
        if (fix.Active) copy[key] = fix;
        else copy.Remove(key);
        return this with { Fixes = copy };
    }
    internal bool HasLooks => Looks.Values.Any(x => x.Active);
    internal static readonly PartKey FreeKey = new(0, GlowArea.Freehand);
    internal static readonly PartKey CleanupKey = new(0, GlowArea.Cleanup);
    [System.Text.Json.Serialization.JsonInclude] internal RemovalPatch[][] Repairs { get; init; } = [];
    [System.Text.Json.Serialization.JsonInclude] internal SceneLayer[] Layers { get; init; } = [];
    internal bool Active => Person != default || Background != default || HasLooks || Repairs.Length != 0 || Layers.Length != 0;
    internal LocalLook Look(PartKey key) => Looks.GetValueOrDefault(key, LocalLook.Neutral);
    internal RegionMask SetLook(PartKey key, LocalLook look)
    {
        var copy = new Dictionary<PartKey, LocalLook>(Looks);
        if (look == LocalLook.Neutral) copy.Remove(key);
        else copy[key] = look;
        return this with { Looks = copy };
    }
    [System.Text.Json.Serialization.JsonInclude] internal RegionMask? Face { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal RegionMask? ParsedFaces { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal bool ProtectFace { get; init; }
    [System.Text.Json.Serialization.JsonInclude] internal GlowArea GlowTarget { get; init; }
    internal bool LimitsGlow => GlowTarget != GlowArea.Whole || (ProtectFace && Face != null);

    internal (byte[]? Destination, byte[]? Emission) GlowMasks(int w, int h, byte[]? hand, bool blockHand,
        CancellationToken token, int owner = 0)
    {
        if (!LimitsGlow) return (hand, blockHand ? hand : null);
        var selected = SampleArea(GlowTarget, w, h, token, owner);
        var face = ProtectFace && GlowTarget != GlowArea.Face ? SampleArea(GlowArea.Face, w, h, token) : null;
        var destination = new byte[checked(w * h)];
        var emission = new byte[destination.Length];
        Parallel.For(0, h, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int i = y * w; i < (y + 1) * w; i++)
            {
                int permitted = Multiply(selected?[i] ?? 255, 255 - (face?[i] ?? 0));
                int painted = hand?[i] ?? 0;
                destination[i] = (byte)(255 - Multiply(permitted, 255 - painted));
                emission[i] = (byte)(255 - Multiply(permitted, blockHand ? 255 - painted : 255));
            }
        });
        return (destination, emission);
    }

    internal byte[]? SampleArea(GlowArea area, int w, int h, CancellationToken token, int owner = 0)
    {
        if (area == GlowArea.Whole) return null;
        if (!Fixes.TryGetValue(new(owner, area), out var fix)) return RawArea(area, w, h, token, owner);
        if (owner > 0 && (Owners == null || owner > People)) return new byte[checked(w * h)];
        var pixels = RawArea(area, w, h, token, owner);
        double scale = Math.Max(w, h) / (double)Math.Max(Width, Height);
        int Scale(int value) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        var adjusted = fix with { Grow = Scale(fix.Grow), Feather = Scale(fix.Feather) };
        adjusted.Apply(pixels, w, h, token);
        var key = new PartKey(owner, area);
        ClipOthers(pixels, key, w, h, new(0, 0, w, h));
        if (key == CleanupKey)
        {
            // Preserve hand-restored strands and costume edges even outside the initial person map.
            foreach (var part in Fixes.Keys)
            {
                if (part.Owner == 0 || fix.Targets.Contains(part.Owner)) continue;
                var keep = SampleArea(part.Area, w, h, token, part.Owner)!;
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = (byte)Multiply(pixels[i], 255 - keep[i]);
            }
        }
        return pixels;
    }

    internal void ClipOthers(byte[] pixels, PartKey key, int w, int h, MaskBounds bounds)
    {
        if (Owners is not { } ids || (key.Owner == 0 && key != CleanupKey)) return;
        var cleanup = key == CleanupKey ? Fix(key) : null;
        var targets = cleanup?.Targets;
        for (int y = bounds.Top; y < bounds.Bottom; y++)
        {
            int row = (int)((y + .5) * Height / h) * Width;
            for (int x = bounds.Left; x < bounds.Right; x++)
            {
                int index = row + (int)((x + .5) * Width / w);
                int id = ids[index];
                if (cleanup?.Scene is { } scene && (scene[index] & 16) != 0)
                    pixels[y * w + x] = 0;
                if (id != 0 && id != key.Owner && (targets == null || Array.IndexOf(targets, id) < 0)) pixels[y * w + x] = 0;
            }
        }
    }

    private byte[] RawArea(GlowArea area, int w, int h, CancellationToken token, int owner)
    {
        if (area == GlowArea.Freehand) return new byte[checked(w*h)];
        if (area == GlowArea.Cleanup)
        {
            var mask = new byte[checked(w * h)];
            var clean = Fix(CleanupKey);
            if (clean.Scene is { } scene)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = (int)((y + .5) * Height / h) * Width;
                    for (int x = 0; x < w; x++)
                    {
                        int i = row + (int)((x + .5) * Width / w);
                        if ((scene[i] & clean.Categories) != 0 && (scene[i] & 48) == 0) mask[y * w + x] = 255;
                    }
                }
            }
            foreach (int id in clean.Targets)
            {
                var selected = SampleArea(GlowArea.Person, w, h, token, id)!;
                for (int p = 0; p < mask.Length; p++) mask[p] = Math.Max(mask[p], selected[p]);
            }
            return mask;
        }
        RegionMask? detail = area switch { GlowArea.Face => owner > 0 ? ParsedFaces ?? Face : Face,
            GlowArea.Hair => Hair, GlowArea.Clothes => Clothes, _ => null };
        if (area >= GlowArea.Face && detail == null) return new byte[checked(w * h)];
        var pixels = Sample(w, h, 1, token);
        var face = detail?.Sample(w, h, 1, token);
        if (area != GlowArea.Person)
        {
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = (byte)(face == null ? 255 - pixels[i] : Math.Min(pixels[i], face[i]));
        }
        if (owner > 0 && area != GlowArea.Background)
        {
            if (Owners == null || owner > People) return new byte[pixels.Length];
            // Categorical ownership must never be interpolated into another subject.
            Parallel.For(0, h, new ParallelOptions { CancellationToken = token }, y =>
            {
                int row = (int)((y + .5) * Height / h) * Width;
                for (int x = 0; x < w; x++)
                {
                    int i = row + (int)((x + .5) * Width / w);
                    int p = y * w + x;
                    if (Owners[i] != owner) pixels[p] = 0;
                    else if (Interior != null) pixels[p] = (byte)Multiply(pixels[p], Interior[i]);
                }
            });
        }
        return pixels;
    }

    private static int Multiply(int a, int b) => (a * b + 127) / 255;
    internal RegionMask WithStrength(double factor)
    {
        factor = Math.Clamp(factor, 0, 2);
        return factor == 1 ? this : this with { Person = Scale(Person), Background = Scale(Background),
            Looks = factor == 0 ? [] : Looks };

        RegionTone Scale(RegionTone tone) => new(tone.Exposure * factor, Math.Max(-1, tone.Saturation * factor));
    }

    internal byte[] Sample(int width, int height, int orientation, CancellationToken token)
    {
        if (width == Width && height == Height && orientation is 0 or 1)
        {
            token.ThrowIfCancellationRequested();
            return (byte[])Coverage.Clone();
        }
        int w = orientation is >= 5 and <= 8 ? height : width;
        int h = orientation is >= 5 and <= 8 ? width : height;
        if (Coverage.Length != checked(Width * Height) || Width < 1 || Height < 1)
            throw new ArgumentException("蒙版的尺寸无效。");
        var sampled = new byte[checked(w * h)];
        Parallel.For(0, h, new ParallelOptions { CancellationToken = token }, y =>
        {
            double sy = Math.Clamp((y + .5) * Height / h - .5, 0, Height - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, Height - 1);
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Clamp((x + .5) * Width / w - .5, 0, Width - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, Width - 1);
                double a = Mix(Coverage[y0 * Width + x0], Coverage[y0 * Width + x1], sx - x0);
                double b = Mix(Coverage[y1 * Width + x0], Coverage[y1 * Width + x1], sx - x0);
                sampled[y * w + x] = (byte)Math.Round(Mix(a, b, sy - y0));
            }
        });
        return orientation is >= 2 and <= 8
            ? PhotoEffects.Reorient(sampled, w, h, 1, orientation == 6 ? 8 : orientation == 8 ? 6 : orientation)
            : sampled;
    }

    internal ushort[] Apply(ushort[] source, int width, int height, int orientation = 1, byte[]? protectedPixels = null,
        CancellationToken token = default, RgbSpace? space = null)
    {
        if (Person == default && Background == default) return source;
        var coverage = Sample(width, height, orientation, token);
        if (space is { Native: true })
            return ApplyNative(source, width, height, space, coverage, protectedPixels, token);
        var result = new ushort[source.Length];
        var person = ExposureTable(Person.Exposure);
        var background = ExposureTable(Background.Exposure);
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int pixel = y * width + x, index = pixel * 3;
                int protection = protectedPixels?[pixel] ?? 0;
                var rgb = source.AsSpan(index, 3);
                double luma = rgb[0] * .2126 + rgb[1] * .7152 + rgb[2] * .0722;
                for (int c = 0; c < 3; c++)
                {
                    ushort p = person[Quantize(rgb[c] + (rgb[c] - luma) * Person.Saturation)];
                    ushort b = background[Quantize(rgb[c] + (rgb[c] - luma) * Background.Saturation)];
                    result[index + c] = Blend(rgb[c], Blend(b, p, coverage[pixel]), 255 - protection);
                }
            }
        });
        return result;
    }

    private ushort[] ApplyNative(ushort[] source, int width, int height, RgbSpace space, byte[] coverage,
        byte[]? protection, CancellationToken token)
    {
        var result = new ushort[source.Length];
        float subjectGain = (float)Math.Pow(2, Math.Clamp(Person.Exposure, -4, 4));
        float backgroundGain = (float)Math.Pow(2, Math.Clamp(Background.Exposure, -4, 4));
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int p = y * width; p < (y + 1) * width; p++)
            {
                int i = p * 3;
                float subject = coverage[p] / 255f;
                float amount = 1 - (protection?[p] ?? 0) / 255f;
                if (amount == 0 || (subject == 0 && Background == default) || (subject == 1 && Person == default))
                {
                    source.AsSpan(i, 3).CopyTo(result.AsSpan(i, 3));
                    continue;
                }
                var rgb = new Vector3(space.Decode(0, source[i]), space.Decode(1, source[i + 1]),
                    space.Decode(2, source[i + 2]));
                float luma = space.Luminance(rgb.X, rgb.Y, rgb.Z);
                var toned = Vector3.Lerp(Adjust(rgb, luma, backgroundGain, Background.Saturation),
                    Adjust(rgb, luma, subjectGain, Person.Saturation), subject);
                var mixed = Vector3.Lerp(rgb, toned, amount);
                for (int c = 0; c < 3; c++) result[i + c] = space.Encode(c, mixed[c]);
            }
        });
        return result;

        static Vector3 Adjust(Vector3 rgb, float luma, float gain, double saturation)
        {
            if (gain == 1 && saturation == 0) return rgb;
            float max = Math.Max(rgb.X, Math.Max(rgb.Y, rgb.Z));
            float min = Math.Min(rgb.X, Math.Min(rgb.Y, rgb.Z));
            float knee = 1 - .2f * Math.Min(1, Math.Max(0, gain - 1));
            float excess = max * gain - knee;
            if (excess > 0 && knee < 1)
                gain = (knee + excess * (1 - knee) / (excess + 1 - knee)) / max;
            float chroma = 1 + (float)saturation;
            if (min < luma) chroma = Math.Min(chroma, luma / (luma - min));
            if (max > luma) chroma = Math.Min(chroma, (1 / gain - luma) / (max - luma));
            return Vector3.Lerp(new(luma), rgb, chroma) * gain;
        }
    }

    internal static ushort Blend(ushort a, ushort b, int weight) =>
        (ushort)((a * (255 - weight) + b * weight + 127) / 255);

    internal ushort[] Overlay(ushort[] source, int width, int height, CancellationToken token, GlowArea area = GlowArea.Person, int owner = 0)
    {
        var coverage = SampleArea(area, width, height, token, owner);
        if (coverage == null) return source;
        var result = new ushort[source.Length];
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int pixel = y * width; pixel < (y + 1) * width; pixel++)
            {
                int i = pixel * 3, alpha = coverage[pixel] * 96 / 255;
                result[i] = Blend(source[i], 65535, alpha);
                result[i + 1] = Blend(source[i + 1], 12800, alpha);
                result[i + 2] = Blend(source[i + 2], 23000, alpha);
            }
        });
        return result;
    }

    private static readonly ushort[] Identity = Enumerable.Range(0, 65536).Select(i => (ushort)i).ToArray();

    private static ushort[] ExposureTable(double stops)
    {
        if (stops == 0) return Identity;
        double gain = Math.Pow(2, Math.Clamp(stops, -4, 4));
        var table = new ushort[65536];
        for (int i = 0; i < table.Length; i++)
        {
            double e = i / 65535.0;
            double light = e <= .04045 ? e / 12.92 : Math.Pow((e + .055) / 1.055, 2.4);
            light *= gain;
            double encoded = light <= .0031308 ? 12.92 * light : 1.055 * Math.Pow(light, 1.0 / 2.4) - .055;
            table[i] = Quantize(encoded * 65535);
        }
        return table;
    }

    private static double Mix(double a, double b, double t) => a + (b - a) * t;
    private static ushort Quantize(double x) => (ushort)Math.Clamp(Math.Round(x), 0, 65535);
}
