using System.IO;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace CaptureOneGlow;

internal sealed class TiffDocument
{
    private static readonly string[] TiffTextTags =
    [
        "tiff:artist", "tiff:copyright", "tiff:document", "tiff:hostcomputer",
        "tiff:make", "tiff:model", "tiff:software", "tiff:timestamp"
    ];
    private readonly FileVersion version;
    private readonly MagickFormat format;

    private TiffDocument(string path, FileVersion version, MagickFormat format, bool roundTrip, DecodedImage decoded)
    {
        Path = path;
        this.version = version;
        this.format = format;
        var image = decoded.Image;
        bool turned = image.Orientation is Orientation.LeftTop or Orientation.RightTop or Orientation.RightBottom or Orientation.LeftBottom;
        Width = checked((int)(turned ? image.Height : image.Width));
        Height = checked((int)(turned ? image.Width : image.Height));
        BitDepth = (int)image.Depth;
        ReadProfile(image);
        CanApplyInPlace = roundTrip && decoded.Note == null;
        CompatibilityNote = decoded.Note;
    }

    internal string Path { get; }
    internal int Width { get; }
    internal int Height { get; }
    internal int BitDepth { get; }
    internal string ProfileName { get; private set; } = "";
    internal string PreviewColorNote { get; private set; } = "";
    internal RgbSpace WorkingSpace { get; private set; } = RgbSpace.Srgb;
    internal string ColorMode { get; private set; } = "";

    private void ReadProfile(IMagickImage<ushort> image)
    {
        var profile = image.GetColorProfile();
        ProfileName = profile?.Description ?? (image.ColorSpace == ColorSpace.Gray ? "灰度" : "未嵌入 ICC");
        WorkingSpace = SpaceFor(image, profile);
        ColorMode = WorkingSpace.Native ? "原生 ICC" : profile == null ? "假定 sRGB" :
            IsSrgb(profile) ? "sRGB" : "兼容处理";
        PreviewColorNote = ColorMode switch
        {
            "原生 ICC" => "在源 ICC 中处理，显示时转换成 sRGB。导出 16 位 TIFF 时请选择保留源 ICC。",
            "假定 sRGB" => "未检测到嵌入的 ICC。请在 Capture One 导出时嵌入色彩配置。",
            "兼容处理" => "此配置不支持原生矩阵处理。经 sRGB 兼容处理，建议在 Capture One 导出带 Adobe RGB 或 ProPhoto RGB 的 TIFF。",
            _ => "在 sRGB 中处理和显示。"
        };
    }

    private static RgbSpace SpaceFor(IMagickImage<ushort> image, IColorProfile? profile)
    {
        if (profile == null || image.ColorSpace is not (ColorSpace.sRGB or ColorSpace.RGB))
            return RgbSpace.Srgb;
        var space = RgbSpace.FromIcc(profile.ToByteArray());
        return space == null || space.MatchesSrgb() ? RgbSpace.Srgb : space;
    }
    internal bool CanApplyInPlace { get; }
    internal string? CompatibilityNote { get; }

    internal static TiffDocument Open(string path) => OpenCore(path, true);
    internal static TiffDocument OpenCopy(string path) => OpenCore(path, false);

    internal static bool IsSupportedPath(string path) => FormatForPath(path) != MagickFormat.Unknown;
    internal static bool IsTiffPath(string path) => FormatForPath(path) == MagickFormat.Tiff;

    internal static string CompareCopies(string first, string second)
    {
        var a = ReadRgb(first);
        var b = ReadRgb(second);
        if (a.Width != b.Width || a.Height != b.Height)
            return $"尺寸不同（{a.Width} × {a.Height} 和 {b.Width} × {b.Height}）。请按原尺寸导出。";
        if (a.Icc == null || b.Icc == null)
            return "至少一份 TIFF 没有嵌入 ICC，无法确认两个文件的颜色含义相同。";
        if (!a.Icc.AsSpan().SequenceEqual(b.Icc))
            return $"两份 ICC 文件内容不同。\n{a.Name} 与 {b.Name}\n请先检查导出时是否选择了「保留源 ICC」。";
        int changed = 0, maximum = 0;
        for (int i = 0; i < a.Pixels.Length; i += 3)
        {
            int error = 0;
            for (int c = 0; c < 3; c++)
                error = Math.Max(error, Math.Abs(a.Pixels[i + c] - b.Pixels[i + c]));
            if (error > 0) changed++;
            maximum = Math.Max(maximum, error);
        }
        return $"16 位 RGB · {a.Width} × {a.Height} · ICC 一致（{a.Name}）\n" +
            $"变化像素 {changed:N0} / {a.Pixels.Length / 3:N0} · 最大通道差 {maximum:N0} / 65,535\n" +
            (changed == 0 ? "按画面方向对齐后，所有 RGB 数值完全一致。" :
            "应用调节后数值会变化。要核对无调整导出，请使用未编辑的副本，关闭全局辉光并保持原尺寸。");

        static (uint Width, uint Height, byte[]? Icc, string? Name, ushort[] Pixels) ReadRgb(string path)
        {
            using var input = OpenInput(path);
            using var decoded = Decode(input, MagickFormat.Tiff);
            var image = decoded.Image;
            if (decoded.Note != null || image.Depth != 16 || image.HasAlpha ||
                image.ColorSpace is not (ColorSpace.RGB or ColorSpace.sRGB))
                throw new InvalidDataException($"请使用单页、无透明通道的 16 位 RGB TIFF。\n{System.IO.Path.GetFileName(path)}");
            var profile = image.GetColorProfile();
            image.AutoOrient();
            return (image.Width, image.Height, profile?.ToByteArray(), profile?.Description, ReadPixels(image, "RGB"));
        }
    }

    private static MagickFormat FormatForPath(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".tif" or ".tiff" => MagickFormat.Tiff,
        ".jpg" or ".jpeg" or ".jpe" => MagickFormat.Jpeg,
        ".png" => MagickFormat.Png,
        ".webp" => MagickFormat.WebP,
        ".bmp" => MagickFormat.Bmp,
        ".psd" => MagickFormat.Psd,
        ".psb" => MagickFormat.Psb,
        ".heic" or ".heif" => MagickFormat.Heic,
        ".avif" => MagickFormat.Avif,
        ".jxl" => MagickFormat.Jxl,
        ".gif" => MagickFormat.Gif,
        _ => MagickFormat.Unknown
    };

    private static TiffDocument OpenCore(string path, bool roundTrip)
    {
        path = System.IO.Path.GetFullPath(path);
        var format = FormatForPath(path);
        if (roundTrip && format != MagickFormat.Tiff)
            throw new InvalidDataException("Capture One 往返需要 TIFF。其他格式可从添加图片进入并另存导出。");
        if (format == MagickFormat.Unknown)
            throw new InvalidDataException("读取不了此格式。RAW 请在 Capture One 使用「编辑方式」生成 TIFF。");

        using var stream = OpenInput(path);
        var version = FileVersion.Read(path);
        using var decoded = Decode(stream, format, metadataOnly: true);
        EnsureVersion(path, version);
        return new TiffDocument(path, version, format, roundTrip, decoded);
    }

    internal (ushort[] Pixels, int Width, int Height) MakePreview(int maxEdge,bool generate4K=false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEdge);
        using var stream = OpenInput(Path);
        EnsureVersion(Path, version);
        using var decoded = Decode(stream, format);
        var image = decoded.Image;
        ReadProfile(image);
        image.AutoOrient();
        if (!WorkingSpace.Native) ConvertToSrgb(image);
        if(generate4K)
        {
            var (w,h)=GenerationGrid.Size((int)image.Width,(int)image.Height,maxEdge);
            int edge=Math.Max(w,h);
            if(edge>10000) throw new InvalidDataException("超宽画幅超出工程限制，请先裁剪。");
            image.Resize((uint)edge,(uint)edge,FilterType.Lanczos);
        }
        else Resize(image, maxEdge);
        if (image.HasAlpha)
            FlattenAlpha(image, new MagickColor("#14191F"));

        return (ReadPixels(image, "RGB"), checked((int)image.Width), checked((int)image.Height));
    }

    internal void Apply(double strength, double radiusPercent) =>
        ApplySettings(new BloomSettings(strength, radiusPercent, 0.68, 0.45, 1, 0.60));

    internal void ApplySettings(BloomSettings settings, ProtectionMask? mask = null)
    {
        if (!CanApplyInPlace)
            throw new InvalidOperationException(CompatibilityNote ?? "请使用「导出」生成新文件。");
        if (settings.NeedsRender(mask?.Regions))
            Save(Path, settings, null, mask);
    }

    internal void SaveExport(string destination, BloomSettings settings, ExportOptions options, ProtectionMask? mask = null)
    {
        destination = System.IO.Path.GetFullPath(destination);
        if (!System.IO.Path.GetExtension(destination).Equals(options.Extension, StringComparison.OrdinalIgnoreCase)
            && !(options.Format == ExportFormat.Tiff && destination.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("文件扩展名与导出格式不符。");
        if (File.Exists(destination))
            throw new IOException("输出文件已存在。请使用另一个文件名。");
        Save(destination, settings, options, mask);
    }

    // Optional larger canvas belongs only to a new copy. The normal C1 return never resizes.
    internal void SaveSuperCopy(string destination,BloomSettings settings,ProtectionMask? mask,int edge)
    {
        destination=System.IO.Path.GetFullPath(destination);
        if(!IsTiffPath(destination) || File.Exists(destination))
            throw new IOException("请另选一个尚不存在的 TIFF 文件名。");
        int original=Math.Max(Width,Height);
        if(edge>original && (edge>10000 || (double)Width*Height*edge*edge/original/original>48_000_000))
            throw new InvalidDataException("扩大画布后超过限制。可按原片尺寸导出。");
        var options=new ExportOptions(System.IO.Path.GetDirectoryName(destination)!,System.IO.Path.GetFileNameWithoutExtension(destination),
            ExportFormat.Tiff,100,true,0,true,true);
        Save(destination,settings,options,mask,edge);
    }

    private void Save(string destination, BloomSettings settings, ExportOptions? options, ProtectionMask? mask, int enlargeEdge=0)
    {
        bool replace = options == null;
        var directory = System.IO.Path.GetDirectoryName(destination)!;
        var temporary = System.IO.Path.Combine(directory, $".capture-one-glow-{Guid.NewGuid():N}.tmp");
        using var stream = OpenInput(Path);
        EnsureVersion(Path, version);
        using var decoded = Decode(stream, format);
        var image = decoded.Image;
        if (replace && decoded.Note != null)
            throw new InvalidDataException(decoded.Note);

        uint depth = image.Depth;
        bool preserve = replace || options!.PreserveProfile;
        byte[]? expectedIcc = preserve && (replace || options!.Format == ExportFormat.Tiff) &&
            image.ColorSpace is ColorSpace.sRGB or ColorSpace.RGB ? image.GetColorProfile()?.ToByteArray() : null;
        if(!replace && enlargeEdge>Math.Max(Width,Height))
        {
            image.AutoOrient();
            image.Resize((uint)enlargeEdge,(uint)enlargeEdge,FilterType.Lanczos);
        }
        if (!ApplyPixels(image, settings, preserve, mask) && replace)
            return;
        if (!preserve)
            ConvertToSrgb(image);

        MagickFormat writeFormat;
        if (replace)
        {
            writeFormat = MagickFormat.Tiff;
            image.Depth = depth <= 8 ? 8U : 16U;
            image.SetCompression(CompressionMethod.Zip);
        }
        else
        {
            image.AutoOrient();
            Resize(image, options!.LongEdge);
            writeFormat = SetExportFormat(image, options);
        }
        if (writeFormat == MagickFormat.Tiff)
        {
            foreach (var tag in TiffTextTags)
                if (image.GetAttribute(tag) is { } text)
                    image.SetArtifact(tag, text);
        }

        uint expectedDepth = image.Depth;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                image.Write(output, writeFormat);
                output.Flush(flushToDisk: true);
            }
            if (writeFormat == MagickFormat.Tiff && expectedIcc != null)
                CheckTiff(temporary, expectedDepth, expectedIcc);
            EnsureVersion(Path, version);
            if (replace)
            {
                File.Replace(temporary, Path, null);
                // Some editors watch LastWrite rather than the rename event emitted by atomic replacement.
                try { File.SetLastWriteTimeUtc(Path, DateTime.UtcNow); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            else
                File.Move(temporary, destination);
        }
        finally
        {
            FileSafety.DeleteTemporary(temporary);
        }
    }

    // Check the actual file before committing an in-place edit. No second pixel decode.
    private static void CheckTiff(string path, uint depth, byte[] profile)
    {
        using var stream = OpenInput(path);
        using var pages = new MagickImageCollection();
        pages.Ping(stream, new MagickReadSettings { Format = MagickFormat.Tiff, FrameCount = 1 });
        if (pages.Count == 0 || pages[0].Depth != depth ||
            pages[0].GetColorProfile() is not { } saved || !profile.AsSpan().SequenceEqual(saved.ToByteArray()))
            throw new InvalidDataException("输出 TIFF 的位深或 ICC 校验失败，已停止保存。原文件未改动。");
    }

    private static MagickFormat SetExportFormat(IMagickImage<ushort> image, ExportOptions options)
    {
        image.Depth = options.SixteenBit && options.Format is ExportFormat.Png or ExportFormat.Tiff ? 16U : 8U;
        switch (options.Format)
        {
            case ExportFormat.Jpeg:
                FlattenAlpha(image, MagickColors.White);
                image.Quality = (uint)Math.Clamp(options.Quality, 1, 100);
                if (options.Quality >= 90)
                    image.Settings.SetDefine(MagickFormat.Jpeg, "sampling-factor", "4:4:4");
                return MagickFormat.Jpeg;
            case ExportFormat.Png:
                image.Settings.SetDefine(MagickFormat.Png, "compression-level", Math.Clamp(options.Quality, 0, 9).ToString());
                return MagickFormat.Png;
            case ExportFormat.WebP:
                image.Settings.SetDefine(MagickFormat.WebP, "lossless", options.Lossless ? "true" : "false");
                image.Quality = (uint)Math.Clamp(options.Quality, 1, 100);
                return MagickFormat.WebP;
            default:
                image.SetCompression(options.Lossless ? CompressionMethod.Zip : CompressionMethod.NoCompression);
                return MagickFormat.Tiff;
        }
    }

    private static bool ApplyPixels(IMagickImage<ushort> image, BloomSettings settings, bool preserve, ProtectionMask? mask)
    {
        var nativeProfile = image.GetColorProfile();
        var space = SpaceFor(image, nativeProfile);
        bool transferDelta = !space.Native && preserve && nativeProfile is not null && !IsSrgb(nativeProfile)
            && image.ColorSpace is ColorSpace.sRGB or ColorSpace.RGB;
        var regional = mask?.Regions;
        if (!settings.NeedsRender(regional))
            return false;

        using var converted = space.Native ? null : image.Clone();
        var working = converted ?? image;
        if (!space.Native) ConvertToSrgb(working);
        var source = ReadPixels(working, "RGB");
        var alpha = working.HasAlpha ? ReadPixels(working, "A") : null;
        var renderInput = source;
        if (alpha != null)
        {
            renderInput = new ushort[source.Length];
            for (int pixel = 0, i = 0; pixel < alpha.Length; pixel++)
            {
                uint coverage = alpha[pixel];
                for (int channel = 0; channel < 3; channel++, i++)
                    renderInput[i] = (ushort)((source[i] * coverage + 32767U) / 65535U);
            }
        }
        int width = checked((int)image.Width);
        int height = checked((int)image.Height);
        byte[]? protection = MaskRaster.Render(mask, width, height, (int)image.Orientation);
        if(PartParser.Available && (settings.Space.NeedsPeople || settings.StudioActive) && regional?.Parsed!=true){
            var oriented=(int)image.Orientation;
            bool turn=oriented is >=5 and <=8;
            var draft=MainWindow.BuildDraft((renderInput,width,height),1700);
            var data=oriented is >=2 and <=8?PhotoEffects.Reorient(draft.Pixels,draft.Width,draft.Height,3,oriented):draft.Pixels;
            int dw=turn?draft.Height:draft.Width,dh=turn?draft.Width:draft.Height;
            if(regional!=null && (dw!=regional.Width || dh!=regional.Height)){
                data=GenerationGrid.Resize(data,dw,dh,regional.Width,regional.Height);
                dw=regional.Width;dh=regional.Height;
            }
            var bitmap=MainWindow.MakeBitmap(space.ForAi(data,dw,dh,default),dw,dh);
            var parsed=Task.Run(()=>PartParser.Parse(bitmap,default)).GetAwaiter().GetResult();
            regional=FxScene.Merge(regional,parsed);
        }
        var rendered = PhotoEffects.Render(renderInput, width, height, settings, protection,
            blockEmission: mask?.BlocksEmission == true, orientation: (int)image.Orientation, regions: regional, space: space);
        if (renderInput.AsSpan().SequenceEqual(rendered))
            return false;

        if (alpha != null)
        {
            for (int i = 0; i < rendered.Length; i++)
                rendered[i] = alpha[i / 3] == 0 ? source[i] : AddDelta(source[i], rendered[i], renderInput[i]);
        }

        if (space.Native)
        {
            ImportRgb(image, rendered, alpha);
            image.SetProfile(nativeProfile!);
        }
        else if (transferDelta)
        {
            // Compatibility path for RGB profiles that require a multidimensional LUT.
            using var modified = working.Clone();
            ImportRgb(modified, rendered, alpha);
            if (!working.TransformColorSpace(nativeProfile!) || !modified.TransformColorSpace(nativeProfile!))
                throw new InvalidDataException("无法把光晕转换回嵌入的 ICC。可在导出选择 sRGB。");
            var before = ReadPixels(working, "RGB");
            var after = ReadPixels(modified, "RGB");
            var native = ReadPixels(image, "RGB");
            for (int i = 0; i < native.Length; i += 3)
            {
                if (rendered[i] == source[i] && rendered[i + 1] == source[i + 1] && rendered[i + 2] == source[i + 2])
                    continue;
                for (int channel = 0; channel < 3; channel++)
                    native[i + channel] = AddDelta(native[i + channel], after[i + channel], before[i + channel]);
            }
            ImportRgb(image, native, alpha);
        }
        else
        {
            ConvertToSrgb(image);
            ImportRgb(image, rendered, alpha);
        }

        return true;
    }

    private static ushort AddDelta(ushort original, ushort after, ushort before) =>
        (ushort)Math.Clamp((int)original + after - before, 0, ushort.MaxValue);

    private static void ImportRgb(IMagickImage<ushort> image, ushort[] rgb, ushort[]? alpha)
    {
        image.ColorType = alpha == null ? ColorType.TrueColor : ColorType.TrueColorAlpha;
        if (alpha == null)
        {
            image.ImportPixels(rgb, new PixelImportSettings(image.Width, image.Height, StorageType.Quantum, "RGB"));
            return;
        }

        var rgba = new ushort[checked(alpha.Length * 4)];
        for (int a = 0, o = 0, i = 0; a < alpha.Length; a++, i += 3, o += 4)
        {
            rgba[o] = rgb[i];
            rgba[o + 1] = rgb[i + 1];
            rgba[o + 2] = rgb[i + 2];
            rgba[o + 3] = alpha[a];
        }
        image.ImportPixels(rgba, new PixelImportSettings(image.Width, image.Height, StorageType.Quantum, "RGBA"));
    }

    private static bool IsSrgb(IColorProfile profile) => RgbSpace.FromIcc(profile.ToByteArray())?.MatchesSrgb() == true;

    private static void ConvertToSrgb(IMagickImage<ushort> image)
    {
        if (image.GetColorProfile() is { } profile)
        {
            if (!IsSrgb(profile) && !image.TransformColorSpace(ColorProfiles.SRGB))
                throw new InvalidDataException($"无法转换 ICC「{profile.Description}」。请导出一份带有效 sRGB ICC 的文件。");
            return;
        }

        image.ColorSpace = ColorSpace.sRGB;
        image.SetProfile(ColorProfiles.SRGB);
    }

    private static void Resize(IMagickImage<ushort> image, int maxEdge)
    {
        if (maxEdge > 0 && Math.Max(image.Width, image.Height) > maxEdge)
            image.Resize((uint)maxEdge, (uint)maxEdge, FilterType.Lanczos);
    }

    private static void FlattenAlpha(IMagickImage<ushort> image, IMagickColor<ushort> background)
    {
        if (!image.HasAlpha)
            return;
        image.BackgroundColor = background;
        image.Alpha(AlphaAction.Remove);
    }

    private static DecodedImage Decode(Stream stream, MagickFormat format, bool metadataOnly = false)
    {
        try
        {
            using var images = new MagickImageCollection();
            const uint tiffMetadataCount = 8;
            bool inspectTiff = format == MagickFormat.Tiff;
            var read = new MagickReadSettings { Format = format, FrameCount = inspectTiff ? tiffMetadataCount : 1U };
            if (inspectTiff || metadataOnly)
                images.Ping(stream, read);
            else
                images.Read(stream, read);
            if (images.Count == 0)
                throw new InvalidDataException("文件里没有可读取的图像。");
            var fullPages = Enumerable.Range(0, images.Count).Where(index =>
                images[index].GetAttribute("tiff:subfiletype") is not ("REDUCEDIMAGE" or "MASK")).ToArray();
            int first = fullPages.Length > 0 ? fullPages[0] : 0;
            var image = images[first];
            string? note = inspectTiff && (fullPages.Length != 1 || images.Count == tiffMetadataCount)
                ? "此 TIFF 含多页。可预览并导出主页面。"
                : null;
            if (inspectTiff && (image.Depth > 16 || image.GetAttribute("quantum:format") == "floating-point"))
                note = "此 TIFF 使用浮点或高于 16 位的通道。可预览并导出副本。";
            if (format is MagickFormat.Psd or MagickFormat.Psb)
                note = "预览和导出基于 PSD/PSB 的合成图。";
            if (format == MagickFormat.Gif)
                note = "GIF 预览和导出使用首帧。";
            ValidateDimensions(image);
            if (inspectTiff && !metadataOnly)
            {
                using var page = new MagickImageCollection();
                stream.Position = 0;
                page.Read(stream, new MagickReadSettings { Format = format, FrameCount = 1, FrameIndex = (uint)first });
                return new DecodedImage(page[0].Clone(), note);
            }
            return new DecodedImage(image.Clone(), note);
        }
        catch (MagickException first)
        {
            if (format is (MagickFormat.Tiff or MagickFormat.Heic or MagickFormat.Avif) && stream.CanSeek)
            {
                try
                {
                    stream.Position = 0;
                    var frames = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames;
                    BitmapEncoder encoder = format == MagickFormat.Tiff ? new TiffBitmapEncoder() : new PngBitmapEncoder();
                    encoder.Frames.Add(frames[0]);
                    using var normalized = new MemoryStream();
                    encoder.Save(normalized);
                    normalized.Position = 0;
                    var image = new MagickImage(normalized, format == MagickFormat.Tiff ? MagickFormat.Tiff : MagickFormat.Png);
                    try
                    {
                        ValidateDimensions(image);
                        return new DecodedImage(image, "图片已通过 Windows 兼容解码器打开，可以预览并导出副本。");
                    }
                    catch
                    {
                        image.Dispose();
                        throw;
                    }
                }
                catch (Exception fallback) when (fallback is IOException or FormatException or NotSupportedException or MagickException or ArgumentException)
                {
                    // Report the original decoder message, which names the failing TIFF property.
                }
            }
            string detail = first.Message.Split('\n')[0];
            throw new InvalidDataException($"读取 {format} 失败。{detail}", first);
        }
    }

    private static void ValidateDimensions(IMagickImage<ushort> image)
    {
        if (image.Width == 0 || image.Height == 0 || (ulong)image.Width * image.Height * 4 > (ulong)Array.MaxLength)
            throw new InvalidDataException("图像尺寸超出了可处理的范围。");
    }

    private static ushort[] ReadPixels(IMagickImage<ushort> image, string mapping)
    {
        using var pixels = image.GetPixels();
        return pixels.ToShortArray(mapping) ?? throw new InvalidDataException("无法读取图像像素。");
    }

    private static FileStream OpenInput(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private static void EnsureVersion(string path, FileVersion expected)
    {
        if (FileVersion.Read(path) != expected)
            throw new IOException("打开后图片已被其他程序修改，请移出队列并重新添加。");
    }

    private sealed record DecodedImage(IMagickImage<ushort> Image, string? Note) : IDisposable
    {
        public void Dispose() => Image.Dispose();
    }
}
