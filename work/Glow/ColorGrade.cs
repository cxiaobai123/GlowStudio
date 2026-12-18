namespace CaptureOneGlow;

// Light calculations use the document's linear RGB primaries. Settings carry no profile state.
internal readonly record struct ColorGrade(double Exposure, double Highlights, double Vibrance,
    double Shadows, double Contrast, double Warmth, double Tint, double Saturation, double FaceProtection)
{
    internal bool Active => Exposure != 0 || Highlights != 0 || Vibrance != 0 || Shadows != 0 ||
        Contrast != 0 || Warmth != 0 || Tint != 0 || Saturation != 0;

    internal ushort[] Apply(ushort[] pixels, int width, int height, double strength, byte[]? mask,
        RegionMask? regions, CancellationToken token, RgbSpace? space = null)
    {
        if (!Active || strength <= 0) return pixels;
        space ??= RgbSpace.Srgb;
        float protect = (float)Math.Clamp(FaceProtection, 0, 1);
        var face = protect > 0 && regions?.Face != null
            ? regions.SampleArea(GlowArea.Face, width, height, token) : null;
        float gain = (float)Math.Pow(2, Math.Clamp(Exposure * strength, -6, 6));
        float red = (float)Math.Pow(2, Math.Clamp(Warmth * strength, -2, 2) * .55);
        float blue = 1 / red;
        float green = (float)Math.Pow(2, Math.Clamp(Tint * strength, -2, 2) * -.45);
        gain /= space.Luminance(red, green, blue);
        red *= gain;
        green *= gain;
        blue *= gain;
        float highlights = (float)Math.Clamp(Highlights * strength, 0, 1);
        float shadows = (float)Math.Clamp(Shadows * strength, -1, 1);
        float contrast = (float)Math.Clamp(Contrast * strength, -1, 1);
        float vibrance = (float)Math.Clamp(Vibrance * strength, -2, 2);
        float saturation = (float)Math.Clamp(1 + Saturation * strength, 0, 3);
        float peakGain = Math.Max(red, Math.Max(green, blue));
        float shoulder = 1 - .72f * highlights - .18f * Math.Clamp(peakGain - 1, 0, 1);
        var result = new ushort[pixels.Length];
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int p = y * width; p < (y + 1) * width; p++)
            {
                int i = p * 3;
                float amount = (1 - (mask?[p] ?? 0) / 255f) * (1 - protect * (face?[p] ?? 0) / 255f);
                if (amount <= 0)
                {
                    pixels.AsSpan(i, 3).CopyTo(result.AsSpan(i, 3));
                    continue;
                }
                float r = space.Decode(0, pixels[i]) * red;
                float g = space.Decode(1, pixels[i + 1]) * green;
                float b = space.Decode(2, pixels[i + 2]) * blue;
                float peak = Math.Max(r, Math.Max(g, b));
                if (peak <= 0) continue;

                // Roll off the peak once for all three channels to retain colored stage lighting.
                float tone = peak;
                if (tone > shoulder && shoulder < 1)
                    tone = shoulder + (tone - shoulder) * (1 - shoulder) / (tone - shoulder + 1 - shoulder);
                float dark = 1 - tone;
                tone *= 1 + shadows * dark * dark;
                tone += contrast * .8f * tone * (1 - tone) * (2 * tone - 1);
                float scale = tone / peak;
                float low = Math.Min(r, Math.Min(g, b)) * scale;
                float light = space.Luminance(r, g, b) * scale;
                float chroma = saturation * Math.Max(0, 1 + vibrance * Math.Min(r, Math.Min(g, b)) / peak);
                // Limit chroma along a constant-luminance line, instead of clipping R, G and B separately.
                if (tone > light) chroma = Math.Min(chroma, (1 - light) / (tone - light));
                if (low < light) chroma = Math.Min(chroma, light / (light - low));
                result[i] = Blend(0, pixels[i], light + (r * scale - light) * chroma, amount);
                result[i + 1] = Blend(1, pixels[i + 1], light + (g * scale - light) * chroma, amount);
                result[i + 2] = Blend(2, pixels[i + 2], light + (b * scale - light) * chroma, amount);
            }
        });
        return result;

        ushort Blend(int c, ushort original, float adjusted, float amount) =>
            space.Encode(c, amount == 1 ? adjusted : (1 - amount) * space.Decode(c, original) + amount * adjusted);
    }
}

internal readonly record struct SceneStats(float Median, float Bright, float NearWhite, float ColoredLights)
{
    internal static SceneStats Measure(ushort[] pixels, RgbSpace? space = null)
    {
        var brightness = new int[256];
        var peaks = new int[256];
        int nearWhite = 0, colored = 0, count = 0;
        int stride = 3 * Math.Max(1, pixels.Length / (3 * 100_000));
        for (int i = 0; i < pixels.Length; i += stride)
        {
            int r = pixels[i] >> 8, g = pixels[i + 1] >> 8, b = pixels[i + 2] >> 8;
            int peak = Math.Max(r, Math.Max(g, b));
            peaks[peak]++;
            int value = space is { Native: true } ? (int)space.Brightness(pixels, i) >> 8 :
                (54 * r + 183 * g + 19 * b) >> 8;
            brightness[value]++;
            if (Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) >= 65020) nearWhite++;
            if (peak >= 205 && peak - Math.Min(r, Math.Min(g, b)) > 95) colored++;
            count++;
        }
        if (count == 0) return default;
        return new(Percentile(brightness, .5), Percentile(peaks, .98), (float)nearWhite / count, (float)colored / count);

        float Percentile(int[] histogram, double fraction)
        {
            int remaining = (int)Math.Ceiling(count * fraction);
            for (int i = 0; i < histogram.Length; i++)
                if ((remaining -= histogram[i]) <= 0) return i / 255f;
            return 1;
        }
    }

    internal ColorGrade Balance(ColorGrade current)
    {
        // A dark venue should still read as night. Use bounded corrections and leave white balance alone.
        double target = Median < .2 ? .24 : .44;
        double stops = Math.Clamp(1.5 * Math.Log2(target / Math.Max(.04, Median)), -.65, .65);
        if (NearWhite > .04) stops = Math.Min(.1, stops);
        return current with
        {
            Exposure = Math.Round(stops, 2),
            Highlights = Math.Round(Math.Clamp((Bright - .8) * 1.6 + NearWhite * 2, 0, .7), 2),
            Shadows = Math.Round(Math.Clamp((.38 - Median) * .9, 0, .3), 2)
        };
    }

    internal string StyleId => ColoredLights > .035 ? "StageSpot" :
        Median < .22 ? "NightBlue" : NearWhite > .025 || Median > .6 ? "ConventionFlash" : "Portrait";
}
