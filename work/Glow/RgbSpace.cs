using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace CaptureOneGlow;

// ICC.1 matrix/TRC RGB profiles. A space belongs to the image, never to a preset or a worker thread.
internal sealed class RgbSpace
{
    private static readonly Dictionary<string, RgbSpace?> Cache = [];
    private readonly ToneCurve[] curves;
    private readonly Vector3 weights;
    private readonly Matrix4x4 toDisplay;
    private readonly Matrix4x4 fromDisplay = Matrix4x4.Identity;
    internal Vector3 FromDisplay(Vector3 linear) => Vector3.Transform(linear, fromDisplay);
    internal Vector3 ToDisplayLinear(Vector3 linear) => Vector3.Transform(linear, toDisplay);
    internal static readonly RgbSpace Srgb = new();
    internal bool Native => curves.Length != 0;
    internal byte[]? ProfileData { get; private set; }

    private RgbSpace()
    {
        curves = [];
        weights = new(.2126f, .7152f, .0722f);
        toDisplay = Matrix4x4.Identity;
    }

    private RgbSpace(ToneCurve[] curves, Matrix4x4 matrix)
    {
        this.curves = curves;
        // ICC colorants are already adapted to the D50 PCS. Vector3 uses row vectors.
        var srgb = new Matrix4x4(
            .4360747f, .2225045f, .0139322f, 0,
            .3850649f, .7168786f, .0971045f, 0,
            .1430804f, .0606169f, .7141733f, 0,
            0, 0, 0, 1);
        Matrix4x4.Invert(srgb, out var inverse);
        toDisplay = matrix * inverse;
        Matrix4x4.Invert(toDisplay, out fromDisplay);
        var white = Vector3.Transform(Vector3.One, matrix);
        if (Vector3.Distance(white, new(.9642f, 1, .8249f)) > .025f ||
            Math.Abs(matrix.GetDeterminant()) < .0001f || matrix.M12 < 0 || matrix.M22 < 0 || matrix.M32 < 0)
            throw new InvalidDataException("ICC 色彩矩阵无效。");
        weights = new Vector3(matrix.M12, matrix.M22, matrix.M32) / white.Y;
    }

    internal static RgbSpace? FromIcc(byte[] data)
    {
        string key = Convert.ToHexString(SHA256.HashData(data));
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            RgbSpace? space;
            try { space = Parse(data); }
            catch (InvalidDataException) { space = null; }
            if(space is {Native:true}) space.ProfileData=data;
            if (Cache.Count >= 12) Cache.Remove(Cache.Keys.First());
            Cache.Add(key, space);
            return space;
        }
    }

    private static RgbSpace? Parse(byte[] data)
    {
        if (data.Length < 132 || !data.AsSpan(36, 4).SequenceEqual("acsp"u8) ||
            !data.AsSpan(16, 8).SequenceEqual("RGB XYZ "u8) || data[8] is not (2 or 4)) return null;
        int size = Int(data, 0), count = Int(data, 128);
        if (size < 132 || size > data.Length || count < 6 || count > Math.Min(4096, (size - 132) / 12)) return null;
        var tags = new Dictionary<string, ReadOnlyMemory<byte>>();
        for (int i = 0; i < count; i++)
        {
            int pos = 132 + i * 12;
            string tag = Encoding.ASCII.GetString(data, pos, 4);
            if (tag[..3] is "A2B" or "B2A" or "D2B" or "B2D") return null;
            int start = Int(data, pos + 4), length = Int(data, pos + 8);
            if (start < 132 + count * 12 || length < 8 || start > size - length ||
                !tags.TryAdd(tag, data.AsMemory(start, length))) return null;
        }
        var curves = new ToneCurve[3];
        var matrix = Matrix4x4.Identity;
        for (int c = 0; c < 3; c++)
        {
            char channel = "rgb"[c];
            if (!tags.TryGetValue(channel + "XYZ", out var xyz) || xyz.Length < 20 ||
                !xyz.Span.StartsWith("XYZ "u8) || !tags.TryGetValue(channel + "TRC", out var trc)) return null;
            for (int axis = 0; axis < 3; axis++)
                matrix[c, axis] = Int(xyz.Span, 8 + 4 * axis) / 65536f;
            curves[c] = c > 0 && trc.Span.SequenceEqual(tags["rTRC"].Span) ? curves[0] : new ToneCurve(trc.Span);
        }
        return new RgbSpace(curves, matrix);
    }

    private static int Int(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32BigEndian(data[offset..]);
    internal float Decode(int channel, ushort value) => Native ? curves[channel].Forward[value] : Bloom.Decode(value);
    internal ushort Encode(int channel, float light) => Native ? curves[channel].Encode(light) : Bloom.Encode(light);
    internal float Luminance(float r, float g, float b) => weights.X * r + weights.Y * g + weights.Z * b;
    internal float NeutralLight(ushort level) => Native
        ? Luminance(Decode(0, level), Decode(1, level), Decode(2, level)) : Bloom.Decode(level);

    internal bool MatchesSrgb()
    {
        if (!Native) return true;
        for (int c = 0; c < 3; c++)
        {
            for (int axis = 0; axis < 3; axis++)
                if (Math.Abs(toDisplay[c, axis] - (c == axis ? 1 : 0)) > .002f) return false;
            for (int level = 0; level <= 65535; level += 257)
                if (Math.Abs(Decode(c, (ushort)level) - Bloom.Decode((ushort)level)) > .0005f) return false;
        }
        return true;
    }

    internal float Brightness(ushort[] rgb, int i)
    {
        if (!Native) return Luminance(rgb[i], rgb[i + 1], rgb[i + 2]);
        float y = Luminance(Decode(0, rgb[i]), Decode(1, rgb[i + 1]), Decode(2, rgb[i + 2]));
        // Keep the input histogram on the same neutral scale as the glow threshold.
        if (curves[0] == curves[1] && curves[0] == curves[2]) return Encode(0, y);
        int lo = 0, hi = 65535;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (NeutralLight((ushort)mid) < y) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    internal ushort[] ForDisplay(ushort[] pixels, int width, int height, bool warn = false, CancellationToken token = default)
    {
        if (!Native) return pixels;
        var display = new ushort[pixels.Length];
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int i = y * width * 3; i < (y + 1) * width * 3; i += 3)
            {
                var rgb = new Vector3(Decode(0, pixels[i]), Decode(1, pixels[i + 1]), Decode(2, pixels[i + 2]));
                var mapped = Vector3.Transform(rgb, toDisplay);
                if (warn && (mapped.X is < -.0005f or > 1.0005f || mapped.Y is < -.0005f or > 1.0005f ||
                    mapped.Z is < -.0005f or > 1.0005f))
                {
                    display[i] = display[i + 2] = 65535;
                    continue;
                }
                display[i] = Bloom.Encode(mapped.X);
                display[i + 1] = Bloom.Encode(mapped.Y);
                display[i + 2] = Bloom.Encode(mapped.Z);
            }
        });
        return display;
    }

    private sealed class ToneCurve
    {
        internal readonly float[] Forward = new float[65536];
        private readonly ushort[] buckets = new ushort[65537];

        internal ToneCurve(ReadOnlySpan<byte> tag)
        {
            if (tag.Length < 12) throw new InvalidDataException();
            if (tag.StartsWith("curv"u8))
            {
                int count = Int(tag, 8);
                if (count < 0 || count > (tag.Length - 12) / 2) throw new InvalidDataException();
                if (count <= 1)
                {
                    double gamma = count == 0 ? 1 : BinaryPrimitives.ReadUInt16BigEndian(tag[12..]) / 256d;
                    for (int i = 0; i < Forward.Length; i++) Forward[i] = (float)Math.Pow(i / 65535d, gamma);
                }
                else
                {
                    for (int i = 0; i < Forward.Length; i++)
                    {
                        double x = i * (double)(count - 1) / 65535;
                        int left = Math.Min((int)x, count - 2);
                        int offset = 12 + left * 2;
                        int a = BinaryPrimitives.ReadUInt16BigEndian(tag[offset..]);
                        int b = BinaryPrimitives.ReadUInt16BigEndian(tag[(offset + 2)..]);
                        Forward[i] = (float)((a + (b - a) * (x - left)) / 65535);
                    }
                }
            }
            else if (tag.StartsWith("para"u8))
            {
                int type = BinaryPrimitives.ReadUInt16BigEndian(tag[8..]);
                int[] sizes = [1, 3, 4, 5, 7];
                if (type >= sizes.Length || tag.Length < 12 + 4 * sizes[type]) throw new InvalidDataException();
                var p = new double[7];
                for (int i = 0; i < sizes[type]; i++) p[i] = Int(tag, 12 + 4 * i) / 65536d;
                if (type == 0) p[1] = 1;
                if (p[0] <= 0 || p[1] <= 0) throw new InvalidDataException();
                double split = type < 3 ? -p[2] / p[1] : p[4];
                double offset = type == 2 ? p[3] : p[5];
                for (int i = 0; i < Forward.Length; i++)
                {
                    double x = i / 65535d;
                    Forward[i] = (float)(x >= split ? Math.Pow(p[1] * x + p[2], p[0]) + offset :
                        type < 3 ? offset : p[3] * x + p[6]);
                }
            }
            else throw new InvalidDataException();

            if (Math.Abs(Forward[0]) > .0001f || Math.Abs(Forward[^1] - 1) > .001f) throw new InvalidDataException();
            for (int i = 0; i < Forward.Length; i++)
            {
                if (!float.IsFinite(Forward[i]) || (i > 0 && Forward[i] < Forward[i - 1] - .00002f))
                    throw new InvalidDataException();
                Forward[i] = Math.Clamp(Forward[i], i == 0 ? 0 : Forward[i - 1], 1);
            }
            Forward[0] = 0;
            Forward[^1] = 1;
            // Bucket bounds accelerate the inverse lookup without rounding dark linear values to 16 bits.
            int code = 0;
            for (int i = 0; i < buckets.Length; i++)
            {
                while (code < 65535 && Forward[code + 1] <= i / 65536f) code++;
                buckets[i] = (ushort)code;
            }
        }

        internal ushort Encode(float value)
        {
            if (value <= 0) return 0;
            if (value >= 1) return 65535;
            int bin = (int)(value * 65536);
            int low = buckets[bin], high = Math.Min(65535, buckets[bin + 1] + 1);
            while (high - low > 1)
            {
                int mid = (low + high) / 2;
                if (Forward[mid] <= value) low = mid;
                else high = mid;
            }
            return (ushort)(value - Forward[low] <= Forward[high] - value ? low : high);
        }
    }
}
