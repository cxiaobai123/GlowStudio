using System;
using System.Threading;
using System.Threading.Tasks;

namespace CaptureOneGlow
{
    internal enum BloomBlendMode { Natural, Screen, LinearAdd }

    // Null is the neutral 100% mix for presets and projects written before 4.19.
    internal readonly record struct SectionMix(double? Space=null,double? Lens=null,double? Portrait=null,
        double? Local=null,double? Color=null,int? FxFocus=null)
    {
        internal static double Level(double? value)=>Math.Clamp(value??1,0,2);
    }

    internal readonly record struct BloomSettings(
        double Strength,
        double RadiusPercent,
        double Threshold,
        double Softness,
        double Saturation,
        double HighlightProtection,
        double Streaks = 0,
        double Knee = -1,
        double Warmth = 0,
        double SourceCeiling = 0,
        bool LuminanceOnly = false,
        BloomBlendMode BlendMode = BloomBlendMode.Natural,
        double? PresetAmount = null)
    {
        internal bool HasGlow => Strength > 0 && (PresetAmount ?? 1) > 0;
        public GlowOptics Optics { get; init; }
        public SpaceSettings Space { get; init; }
        public LensSettings Lens { get; init; }
        public PortraitSettings Portrait { get; init; }
        public ColorGrade Color { get; init; }
        public SectionMix Mix { get; init; }
        internal bool StudioActive => Lens.Fill>0 && !Lens.FlatFill && SectionMix.Level(Mix.Lens)>0;
        internal bool HasAdjustments => HasGlow || Space.Active && SectionMix.Level(Mix.Space)>0 ||
            Lens.Active && SectionMix.Level(Mix.Lens)>0 || Portrait.Active && SectionMix.Level(Mix.Portrait)>0 ||
            Color.Active && SectionMix.Level(Mix.Color)>0;
        internal bool NeedsRender(RegionMask? r) => HasAdjustments || r!=null &&
            (r.Repairs.Length>0 || r.Layers.Any(layer=>layer.Visible && layer.Amount>0) ||
            SectionMix.Level(Mix.Local)>0 && (r.Person!=default || r.Background!=default || r.HasLooks));
        internal BloomSettings WithoutPosition() => Space == default ? this : this with
        {
            Space = Space.Neutral()
        };
    }

    internal static class Bloom
    {
        private const int MaximumBlurPixels = 750000;
        private const int MaximumDetailBlurPixels = 2400000;
        private const int CurveIntervals = 32768;
        private const float MinimumGlow = 0.000001f;

        private static readonly float[] ToLinear = BuildDecodeTable();
        private static readonly float[] FromLinear = BuildEncodeTable();

        internal static ushort[] Render(
            ushort[] source, int width, int height, BloomSettings settings,
            CancellationToken cancellationToken = default, byte[]? protectionMask = null,
            bool blockMaskedEmission = false, bool glowOnly = false, byte[]? emissionProtection = null,
            RgbSpace? space = null)
        {
            space ??= RgbSpace.Srgb;
            ValidateImage(source, width, height);
            ValidateMask(protectionMask, width, height);
            ValidateMask(emissionProtection, width, height);
            float amount = ClampSetting(settings.PresetAmount ?? 1, 0, 2, nameof(settings.PresetAmount));
            var optics = settings.Optics;
            float gain = ClampSetting(settings.Strength, 0, 1, nameof(settings.Strength)) * amount * 1.65f
                * MathF.Pow(2, (float)Math.Clamp(optics.Exposure, -3, 3));
            float radiusPercent = ClampSetting(settings.RadiusPercent, 0.2, 10, nameof(settings.RadiusPercent));
            float softness = ClampSetting(settings.Softness, 0, 1, nameof(settings.Softness));
            float saturation = ClampSetting(settings.Saturation, 0, 2, nameof(settings.Saturation));
            float protection = ClampSetting(settings.HighlightProtection, 0, 1, nameof(settings.HighlightProtection));
            float streaks = ClampSetting(settings.Streaks, 0, 1, nameof(settings.Streaks));
            float knee = settings.Knee < 0 ? softness : ClampSetting(settings.Knee, 0, 1, nameof(settings.Knee));
            float warmth = ClampSetting(settings.Warmth, -1, 1, nameof(settings.Warmth));
            var threshold = MakeThreshold(space, settings, knee);
            cancellationToken.ThrowIfCancellationRequested();
            if (gain < MinimumGlow || settings.Threshold >= 1)
                return glowOnly ? new ushort[source.Length] : (ushort[])source.Clone();

            float radiusPixels = Math.Min(width, height) * radiusPercent / 100;
            int blockSize = ChooseBlockSize(width, height, radiusPixels);
            int blurWidth = 1 + (width - 1) / blockSize;
            int blurHeight = 1 + (height - 1) / blockSize;
            var options = new ParallelOptions { CancellationToken = cancellationToken };
            var light = new float[blurWidth * blurHeight * 3];
            if (!ExtractHighlights(source, width, height, blockSize, blurWidth, blurHeight, light, threshold, options,
                    emissionProtection ?? (blockMaskedEmission ? protectionMask : null)))
                return glowOnly ? new ushort[source.Length] : (ushort[])source.Clone();

            float radius = radiusPixels / blockSize;
            var horizontal = new float[light.Length];
            var vertical = new float[light.Length];
            var halo = new float[light.Length];

            // Mix three normalized scales from a defined glow close to the source to a soft outer halo.
            // The variances of consecutive blurs add, so each wider pass can start with the previous scale.
            float coreSigma = radius * 0.13f;
            float middleSigma = radius * 0.29f;
            float wideSigma = radius * 0.55f;
            float streakWeight = blurWidth > 1 && blurHeight > 1 ? 0.45f * streaks : 0;
            float anamorphicWeight = blurWidth > 1 ? (float)Math.Clamp(optics.Anamorphic, 0, 1) * 0.55f : 0;
            float circularWeight = (1 - streakWeight) * (1 - anamorphicWeight);
            float coreWeight = circularWeight * Lerp(0.61f, 0.19f, softness);
            float middleWeight = circularWeight * Lerp(0.28f, 0.36f, softness);
            float wideWeight = circularWeight - coreWeight - middleWeight;

            BlurGaussian(light, horizontal, vertical, blurWidth, blurHeight, coreSigma * coreSigma, options);
            Accumulate(halo, light, coreWeight, options);
            if (streakWeight > 0)
            {
                float length = radius * 0.54f * (float)Math.Clamp(optics.StarLength ?? 1, 0.2, 4);
                if (optics.Angle == 0 && (optics.StarAxes is 0 or 2))
                    AccumulateStreaks(halo, light, blurWidth, blurHeight,
                        MathF.Exp(-1.4142f / Math.Max(1, length)), 0.5f * streakWeight, options);
                else
                {
                    int axes = Math.Clamp(optics.StarAxes == 0 ? 2 : optics.StarAxes, 1, 4);
                    for (int axis = 0; axis < axes; axis++)
                        AddOpticalRay(halo, light, horizontal, blurWidth, blurHeight,
                            optics.Angle + 45 + axis * 180.0 / axes, length, streakWeight / axes, options);
                }
            }
            if (anamorphicWeight > 0)
                AddOpticalRay(halo, light, horizontal, blurWidth, blurHeight, 0,
                    radius * (0.8f + 3 * (float)Math.Clamp(optics.Anamorphic, 0, 1)), anamorphicWeight, options);
            BlurGaussian(light, horizontal, vertical, blurWidth, blurHeight,
                middleSigma * middleSigma - coreSigma * coreSigma, options);
            Accumulate(halo, light, middleWeight, options);
            BlurGaussian(light, horizontal, vertical, blurWidth, blurHeight,
                wideSigma * wideSigma - middleSigma * middleSigma, options);
            Accumulate(halo, light, wideWeight, options);
            ColorGlow(halo, gain, saturation, warmth, options, space);
            if (optics.Tint != 0 || optics.Dispersion > 0)
                FinishOptics(halo, horizontal, blurWidth, blurHeight, radius, optics, options);

            return Composite(source, width, height, blockSize, blurWidth, blurHeight, halo, options, protection,
                protectionMask, settings.BlendMode, glowOnly, space, optics);
        }

        // Use the same peak/luminance metric and neutral response as MakeThreshold.
        internal static double SuggestThreshold(ushort[] rgb, RgbSpace space, bool luminanceOnly, byte[]? excluded)
        {
            var histogram = new int[1024];
            int count = 0;
            int stride = Math.Max(1, rgb.Length / (3*150000));
            for (int i=0; i<rgb.Length; i+=stride*3)
            {
                if (excluded != null && excluded[i/3]>=224) continue;
                float r=space.Decode(0,rgb[i]), g=space.Decode(1,rgb[i+1]), b=space.Decode(2,rgb[i+2]);
                float signal=Lerp(space.Luminance(r,g,b),Math.Max(r,Math.Max(g,b)),luminanceOnly ? 0 : .69f);
                histogram[Math.Clamp((int)(signal*1023+.5f),0,1023)]++;
                count++;
            }
            if(count==0) return .68;
            int q=1023, needed=Math.Max(1,count/25);
            while(q>0 && (needed-=histogram[q])>0) q--;
            int code=0;
            while(code<100 && space.NeutralLight((ushort)(code*65535/100))<q/1023f) code++;
            return Math.Clamp(code-4,12,94)/100d;
        }

        private static void AddOpticalRay(float[] halo, float[] light, float[] scratch, int width, int height,
            double angle, float length, float weight, ParallelOptions options)
        {
            double radians = angle * Math.PI / 180;
            double dx = Math.Cos(radians), dy = Math.Sin(radians);
            bool vertical = Math.Abs(dy) > Math.Abs(dx);
            int major = vertical ? height : width, minor = vertical ? width : height;
            double slope = vertical ? dx / dy : dy / dx;
            float decay = MathF.Exp(-1 / Math.Max(0.5f, length));
            float norm = weight * (1 - decay) / (1 + decay);
            for (int direction = -1; direction <= 1; direction += 2)
            {
                int start = direction > 0 ? 0 : major - 1;
                for (int step = 0; step < major; step++)
                {
                    if ((step & 31) == 0) options.CancellationToken.ThrowIfCancellationRequested();
                    int position = start + direction * step;
                    for (int j = 0; j < minor; j++)
                    {
                        int i = Index(position, j);
                        double previous = j - slope * direction;
                        int left = (int)Math.Floor(previous);
                        float fraction = (float)(previous - left);
                        for (int c = 0; c < 3; c++)
                        {
                            float carry = step == 0 ? 0 :
                                (left < 0 || left >= minor ? 0 : scratch[Index(position - direction, left) + c] * (1 - fraction))
                                + (left + 1 < 0 || left + 1 >= minor ? 0 : scratch[Index(position - direction, left + 1) + c] * fraction);
                            scratch[i + c] = light[i + c] + decay * carry;
                            halo[i + c] += norm * (direction < 0 ? scratch[i + c] : decay * carry);
                        }
                    }
                }
            }
            int Index(int position, int j) => (vertical ? position * width + j : j * width + position) * 3;
        }

        private static void FinishOptics(float[] halo, float[] scratch, int width, int height,
            float radius, GlowOptics optics, ParallelOptions options)
        {
            Array.Copy(halo, scratch, halo.Length);
            float shift = (float)Math.Clamp(optics.Dispersion, 0, 1) * radius * 0.22f;
            float tint = (float)Math.Clamp(optics.Tint, -1, 1);
            Parallel.For(0, height, options, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 3;
                    halo[i] = Sample(x - shift * (2f * x / Math.Max(1, width - 1) - 1), 0) * (1 + 0.25f * tint);
                    halo[i + 1] = scratch[i + 1] * (1 - 0.55f * Math.Max(0, tint));
                    halo[i + 2] = Sample(x + shift * (2f * x / Math.Max(1, width - 1) - 1), 2) * (1 - 0.30f * tint);
                }
                float Sample(float x, int channel)
                {
                    x = Math.Clamp(x, 0, width - 1);
                    int left = (int)x;
                    return Lerp(scratch[(y * width + left) * 3 + channel],
                        scratch[(y * width + Math.Min(width - 1, left + 1)) * 3 + channel], x - left);
                }
            });
        }

        internal static ushort[] RenderSources(
            ushort[] source, int width, int height, BloomSettings settings,
            CancellationToken cancellationToken = default, byte[]? excludedSources = null, RgbSpace? space = null)
        {
            space ??= RgbSpace.Srgb;
            ValidateImage(source, width, height);
            ValidateMask(excludedSources, width, height);
            var threshold = MakeThreshold(space, settings, settings.Knee < 0
                ? ClampSetting(settings.Softness, 0, 1, nameof(settings.Softness))
                : ClampSetting(settings.Knee, 0, 1, nameof(settings.Knee)));
            cancellationToken.ThrowIfCancellationRequested();
            var output = new ushort[source.Length];
            if (settings.Threshold >= 1)
                return output;

            var options = new ParallelOptions { CancellationToken = cancellationToken };
            Parallel.For(0, height, options, y =>
            {
                int first = y * width * 3;
                int end = first + width * 3;
                for (int index = first; index < end; index += 3)
                {
                    float red = space.Decode(0, source[index]);
                    float green = space.Decode(1, source[index + 1]);
                    float blue = space.Decode(2, source[index + 2]);
                    float weight = threshold.Weight(red, green, blue);
                    if (excludedSources != null)
                        weight *= (255 - excludedSources[index / 3]) / 255f;
                    if (weight == 0)
                        continue;

                    output[index] = space.Encode(0, red * weight);
                    output[index + 1] = space.Encode(1, green * weight);
                    output[index + 2] = space.Encode(2, blue * weight);
                }
            });
            return output;
        }

        private static void ValidateImage(ushort[] source, int width, int height)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (width <= 0 || height <= 0 || source.Length % 3 != 0 || (long)width * height != source.Length / 3)
                throw new ArgumentException("The image must contain exactly three channels per pixel.");
        }

        private static void ValidateMask(byte[]? mask, int width, int height)
        {
            if (mask != null && mask.Length != (long)width * height)
                throw new ArgumentException("The protection mask must match the image size.", nameof(mask));
        }

        private static float ClampSetting(double value, double min, double max, string name)
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(name);
            return (float)Math.Clamp(value, min, max);
        }

        private static int ChooseBlockSize(int width, int height, float radiusPixels)
        {
            double pixels = (double)width * height;
            int normalBlock = (int)Math.Ceiling(Math.Sqrt(pixels / MaximumBlurPixels));
            int detailBudgetBlock = (int)Math.Ceiling(Math.Sqrt(pixels / MaximumDetailBlurPixels));
            // Keep small-radius glow from being blurred away in the work grid before filtering begins.
            int radiusBlock = Math.Max(1, (int)(radiusPixels / 4));
            return Math.Min(normalBlock, Math.Max(radiusBlock, detailBudgetBlock));
        }

        private static EmissionThreshold MakeThreshold(RgbSpace space, BloomSettings settings, float softness)
        {
            // Convert the slider's display-light value once, before scanning linear-light pixels.
            float start = ClampSetting(settings.Threshold, 0, 1, nameof(BloomSettings.Threshold));
            float end = start + (1 - start) * Lerp(0.13f, 0.67f, softness);
            float low = space.NeutralLight((ushort)(start * ushort.MaxValue));
            float high = space.NeutralLight((ushort)MathF.Ceiling(end * ushort.MaxValue));
            float ceiling = settings.SourceCeiling == 0 ? 1 : ClampSetting(settings.SourceCeiling, 0.01, 1, nameof(settings.SourceCeiling));
            float maximum = space.NeutralLight((ushort)(ceiling * ushort.MaxValue));
            // Include bright saturated light even when its perceptual luminance is low, especially blue.
            return new EmissionThreshold(space, low, Math.Max(1f / ushort.MaxValue, high - low),
                settings.LuminanceOnly ? 0 : 0.69f, maximum);
        }

        private static void BlurGaussian(
            float[] light, float[] horizontal, float[] vertical, int width, int height,
            float variance, ParallelOptions options)
        {
            // Three normalized box passes approximate a Gaussian. Their total variance is r(r + 1).
            float radius = 2 * variance / (1 + MathF.Sqrt(1 + 4 * variance));
            Blur(light, horizontal, vertical, width, height, radius, options);
            Blur(vertical, horizontal, light, width, height, radius, options);
            Blur(light, horizontal, vertical, width, height, radius, options);
            Array.Copy(vertical, light, light.Length);
        }

        private static void Accumulate(float[] result, float[] scale, float weight, ParallelOptions options)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < result.Length; i++)
                result[i] += scale[i] * weight;
        }

        private static void AccumulateStreaks(
            float[] result, float[] light, int width, int height, float decay, float weight, ParallelOptions options)
        {
            // Two symmetric exponential filters along opposite diagonals. Normalize each so it redistributes light.
            float amount = weight * (1 - decay) / (1 + decay);
            AccumulateDiagonals(result, light, width, height, 1, decay, amount, options);
            AccumulateDiagonals(result, light, width, height, -1, decay, amount, options);
        }

        private static void AccumulateDiagonals(
            float[] result, float[] light, int width, int height, int direction,
            float decay, float amount, ParallelOptions options)
        {
            int step = (width + direction) * 3;
            Parallel.For(0, width + height - 1, options, diagonal =>
            {
                int x = diagonal < width ? diagonal : 0;
                int y = diagonal < width ? 0 : diagonal - width + 1;
                int count = Math.Min(width - x, height - y);
                int first = (y * width + (direction > 0 ? x : width - x - 1)) * 3;
                int last = first + (count - 1) * step;

                float red = 0, green = 0, blue = 0;
                for (int index = first; index <= last; index += step)
                {
                    red = light[index] + red * decay;
                    green = light[index + 1] + green * decay;
                    blue = light[index + 2] + blue * decay;
                    result[index] += red * amount;
                    result[index + 1] += green * amount;
                    result[index + 2] += blue * amount;
                }

                red = green = blue = 0;
                for (int index = last; index >= first; index -= step)
                {
                    red *= decay;
                    green *= decay;
                    blue *= decay;
                    result[index] += red * amount;
                    result[index + 1] += green * amount;
                    result[index + 2] += blue * amount;
                    red += light[index];
                    green += light[index + 1];
                    blue += light[index + 2];
                }
            });
        }

        private static void ColorGlow(float[] halo, float gain, float saturation, float warmth, ParallelOptions options, RgbSpace space)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            if (saturation == 1 && warmth == 0)
            {
                for (int i = 0; i < halo.Length; i++)
                    halo[i] *= gain;
                return;
            }

            for (int i = 0; i < halo.Length; i += 3)
            {
                float red = halo[i];
                float green = halo[i + 1];
                float blue = halo[i + 2];
                float luminance = space.Luminance(red, green, blue);
                float min = Math.Min(red, Math.Min(green, blue));
                float amount = saturation;
                if (amount > 1 && min < luminance)
                    amount = Math.Min(amount, luminance / (luminance - min));

                red = Math.Max(0, Lerp(luminance, red, amount)) * (1 + 0.34f * warmth);
                green = Math.Max(0, Lerp(luminance, green, amount));
                blue = Math.Max(0, Lerp(luminance, blue, amount)) * (1 - 0.53f * warmth);
                float tintedLuminance = space.Luminance(red, green, blue);
                float scale = warmth != 0 && tintedLuminance > MinimumGlow ? gain * luminance / tintedLuminance : gain;
                halo[i] = scale * red;
                halo[i + 1] = scale * green;
                halo[i + 2] = scale * blue;
            }
        }

        private static bool ExtractHighlights(
            ushort[] source, int width, int height, int blockSize, int blurWidth, int blurHeight,
            float[] output, EmissionThreshold threshold, ParallelOptions options, byte[]? excludedSources = null)
        {
            bool[] hasHighlights = new bool[blurHeight];
            Parallel.For(0, blurHeight, options, y =>
            {
                int firstY = y * blockSize;
                int lastY = Math.Min(firstY + blockSize, height);
                int outputIndex = y * blurWidth * 3;

                for (int x = 0; x < blurWidth; x++)
                {
                    int firstX = x * blockSize;
                    int lastX = Math.Min(firstX + blockSize, width);
                    float red = 0, green = 0, blue = 0;

                    for (int sy = firstY; sy < lastY; sy++)
                    {
                        int index = (sy * width + firstX) * 3;
                        for (int sx = firstX; sx < lastX; sx++, index += 3)
                        {
                            float r = threshold.Space.Decode(0, source[index]);
                            float g = threshold.Space.Decode(1, source[index + 1]);
                            float b = threshold.Space.Decode(2, source[index + 2]);
                            float weight = threshold.Weight(r, g, b);
                            if (excludedSources != null)
                                weight *= (255 - excludedSources[index / 3]) / 255f;
                            if (weight == 0)
                                continue;
                            red += r * weight;
                            green += g * weight;
                            blue += b * weight;
                        }
                    }

                    float scale = 1f / ((lastX - firstX) * (lastY - firstY));
                    output[outputIndex++] = red * scale;
                    output[outputIndex++] = green * scale;
                    output[outputIndex++] = blue * scale;
                    if (red + green + blue > 0)
                        hasHighlights[y] = true;
                }
            });
            return Array.IndexOf(hasHighlights, true) >= 0;
        }

        private static void Blur(
            float[] source, float[] scratch, float[] target,
            int width, int height, float radius, ParallelOptions options)
        {
            BlurAxis(source, scratch, height, width, width * 3, 3, radius, options);
            BlurAxis(scratch, target, width, height, 3, width * 3, radius, options);
        }

        private static void BlurAxis(
            float[] source, float[] target, int lines, int length, int lineStride, int pixelStride,
            float radius, ParallelOptions options)
        {
            int whole = (int)radius;
            double fraction = radius - whole;
            double scale = 1.0 / (2 * radius + 1);
            int end = length - 1;

            Parallel.For(0, lines, options, line =>
            {
                int start = line * lineStride;
                double red = source[start] * (double)whole;
                double green = source[start + 1] * (double)whole;
                double blue = source[start + 2] * (double)whole;
                for (int i = 0; i <= whole; i++)
                {
                    int index = start + Math.Min(i, end) * pixelStride;
                    red += source[index];
                    green += source[index + 1];
                    blue += source[index + 2];
                }

                for (int i = 0; i < length; i++)
                {
                    int output = start + i * pixelStride;
                    int before = start + Math.Max(0, i - whole - 1) * pixelStride;
                    int after = start + Math.Min(end, i + whole + 1) * pixelStride;
                    target[output] = Math.Max(0, (float)((red + fraction * (source[before] + source[after])) * scale));
                    target[output + 1] = Math.Max(0, (float)((green + fraction * (source[before + 1] + source[after + 1])) * scale));
                    target[output + 2] = Math.Max(0, (float)((blue + fraction * (source[before + 2] + source[after + 2])) * scale));

                    int departing = start + Math.Max(0, i - whole) * pixelStride;
                    red += (double)source[after] - source[departing];
                    green += (double)source[after + 1] - source[departing + 1];
                    blue += (double)source[after + 2] - source[departing + 2];
                }
            });
        }

        private static ushort[] Composite(
            ushort[] source, int width, int height, int blockSize, int blurWidth, int blurHeight,
            float[] light, ParallelOptions options, float protection,
            byte[]? protectionMask, BloomBlendMode blendMode, bool glowOnly, RgbSpace space, GlowOptics optics)
        {
            float black=ClampSetting(optics.BlackProtection,0,1,nameof(optics.BlackProtection));
            float color=ClampSetting(optics.ColorGuard,0,1,nameof(optics.ColorGuard));
            var output = glowOnly ? new ushort[source.Length] : (ushort[])source.Clone();
            SamplingPoint[] xSamples = BuildSamplingAxis(width, blockSize, blurWidth);
            SamplingPoint[] ySamples = BuildSamplingAxis(height, blockSize, blurHeight);

            Parallel.For(0, height, options, y =>
            {
                SamplingPoint sy = ySamples[y];
                int rowFirst = sy.First * blurWidth * 3;
                int rowSecond = sy.Second * blurWidth * 3;
                int pixelIndex = y * width * 3;

                for (int x = 0; x < width; x++, pixelIndex += 3)
                {
                    float maskScale = protectionMask is null ? 1 : (255 - protectionMask[pixelIndex / 3]) / 255f;
                    if (maskScale == 0)
                        continue;
                    SamplingPoint sx = xSamples[x];
                    int first = sx.First * 3;
                    int second = sx.Second * 3;
                    float protectionScale = 1;
                    float peak=0, chroma=0;
                    if (protection > 0 || black > 0 || color > 0)
                    {
                        float red = space.Decode(0, source[pixelIndex]);
                        float green = space.Decode(1, source[pixelIndex + 1]);
                        float blue = space.Decode(2, source[pixelIndex + 2]);
                        peak=Math.Max(red,Math.Max(green,blue));
                        float baseLight = Lerp(space.Luminance(red, green, blue), peak, 0.50f);
                        float bright = Math.Clamp((baseLight - 0.20f) / 0.67f, 0, 1);
                        protectionScale -= protection * SmoothStep(bright);
                        if(black>0) protectionScale*=1-black*(1-SmoothStep(Math.Clamp((baseLight-.003f)/.09f,0,1)));
                        if(color>0 && peak>.001f)
                        {
                            float purity=1-Math.Min(red,Math.Min(green,blue))/peak;
                            chroma=color*SmoothStep(Math.Clamp((purity-.22f)/.65f,0,1))*
                                SmoothStep(Math.Clamp(peak/.13f,0,1));
                        }
                    }
                    if(protectionScale<=0) continue;

                    for (int c = 0; c < 3; c++)
                    {
                        float top = Lerp(light[rowFirst + first + c], light[rowFirst + second + c], sx.Fraction);
                        float bottom = Lerp(light[rowSecond + first + c], light[rowSecond + second + c], sx.Fraction);
                        float glow = Lerp(top, bottom, sy.Fraction);
                        if (glow < MinimumGlow)
                            continue;

                        int index = pixelIndex + c;
                        float original = space.Decode(c, source[index]);
                        // Reduce stray light in weak channels. A saturated stage light keeps its hue.
                        if(chroma>0) glow*=1-chroma*(1-original/peak);
                        float headroom = 1 - original;
                        float delta = blendMode switch
                        {
                            BloomBlendMode.LinearAdd => Math.Min(headroom, glow * protectionScale),
                            BloomBlendMode.Screen => (1 - MathF.Exp(-glow * protectionScale)) * headroom,
                            _ => protectionScale * glow / (1 + glow) * headroom
                        };
                        delta *= maskScale;
                        output[index] = glowOnly ? space.Encode(c, delta) : Math.Max(source[index], space.Encode(c, original + delta));
                    }
                }
            });
            return output;
        }

        private static SamplingPoint[] BuildSamplingAxis(int length, int blockSize, int blocks)
        {
            var samples = new SamplingPoint[length];
            int first = 0;
            int second = Math.Min(first + 1, blocks - 1);
            float firstCenter = BlockCenter(first, blockSize, length);
            float secondCenter = BlockCenter(second, blockSize, length);

            for (int pixel = 0; pixel < length; pixel++)
            {
                if (pixel > secondCenter && second < blocks - 1)
                {
                    first = second++;
                    firstCenter = secondCenter;
                    secondCenter = BlockCenter(second, blockSize, length);
                }

                float fraction = first == second ? 0 : (pixel - firstCenter) / (secondCenter - firstCenter);
                samples[pixel] = new SamplingPoint(first, second, Math.Max(0, Math.Min(1, fraction)));
            }
            return samples;
        }

        private static float BlockCenter(int block, int blockSize, int length)
        {
            int start = block * blockSize;
            return (start + Math.Min(start + blockSize, length) - 1) * 0.5f;
        }

        private static float Lerp(float first, float second, float fraction)
        {
            return first + (second - first) * fraction;
        }

        private static float SmoothStep(float value) => value * value * (3 - 2 * value);

        internal static float Decode(ushort value) => ToLinear[value];

        internal static ushort Encode(float linear)
        {
            float lookup = Math.Clamp(linear, 0, 1) * CurveIntervals;
            int step = Math.Min(CurveIntervals - 1, (int)lookup);
            return (ushort)(0.5f + Lerp(FromLinear[step], FromLinear[step + 1], lookup - step));
        }

        private static float[] BuildDecodeTable()
        {
            var table = new float[ushort.MaxValue + 1];
            for (int i = 0; i < table.Length; i++)
            {
                double value = i / (double)ushort.MaxValue;
                table[i] = (float)(value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4));
            }
            return table;
        }

        private static float[] BuildEncodeTable()
        {
            var table = new float[CurveIntervals + 1];
            for (int i = 0; i < table.Length; i++)
            {
                double value = i / (double)CurveIntervals;
                double encoded = value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1 / 2.4) - 0.055;
                table[i] = (float)(encoded * ushort.MaxValue);
            }
            return table;
        }

        private readonly struct EmissionThreshold
        {
            private readonly float lower;
            private readonly float inverseKnee;
            private readonly float peakContribution;
            private readonly float maximum;

            internal RgbSpace Space { get; }

            internal EmissionThreshold(RgbSpace space, float lower, float knee, float peakContribution, float maximum)
            {
                Space = space;
                this.lower = lower;
                inverseKnee = 1 / knee;
                this.peakContribution = peakContribution;
                this.maximum = maximum;
            }

            internal float Weight(float red, float green, float blue)
            {
                float luminance = Space.Luminance(red, green, blue);
                float peak = Math.Max(red, Math.Max(green, blue));
                float signal = Lerp(luminance, peak, peakContribution);
                if (signal <= lower)
                    return 0;
                float weight = SmoothStep(Math.Min(1, (signal - lower) * inverseKnee));
                return peak > maximum ? weight * maximum / peak : weight;
            }
        }

        private readonly struct SamplingPoint
        {
            internal readonly int First;
            internal readonly int Second;
            internal readonly float Fraction;

            internal SamplingPoint(int first, int second, float fraction)
            {
                First = first;
                Second = second;
                Fraction = fraction;
            }
        }
    }
}
