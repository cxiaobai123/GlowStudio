using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

internal enum BatchState
{
    Pending,
    Processing,
    Completed,
    Failed,
}

internal sealed class BatchItem : INotifyPropertyChanged
{
    private readonly object documentGate = new();
    private readonly object stateGate = new();
    private readonly FileVersion? version;
    private readonly Exception? enqueueError;
    private TiffDocument? document;
    private ProtectionHistory? protection;
    internal AdjustmentHistory? Adjustments { get; set; }
    internal int LastFxFocus { get; set; }=50;
    internal double LastGlowAmount { get; set; }=1;
    internal SceneStats? InputScene { get; set; }
    private bool included = true;
    private BitmapSource? thumbnail;

    internal BatchItem(string path, bool roundTrip, string? originalName = null, bool isTemporary = false)
    {
        InputPath = Path.GetFullPath(path);
        string? suppliedName = Path.GetFileName(originalName);
        FileName = string.IsNullOrWhiteSpace(suppliedName) ? Path.GetFileName(InputPath) : suppliedName;
        IsRoundTrip = roundTrip;
        IsTemporary = isTemporary;
        try
        {
            version = FileVersion.Read(InputPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            enqueueError = ex;
        }
    }

    public string InputPath { get; }
    public string FileName { get; }
    public bool IsRoundTrip { get; }
    public bool IsTemporary { get; }
    public BatchState State { get; private set; }
    public bool CanInclude => State is BatchState.Pending or BatchState.Failed;
    internal bool HasLocalEdits => Adjustments?.Edited == true || GetProtectionMask() != null ||
        Regions is { Active: true } or { LimitsGlow: true } or { Parsed: false,PendingPeople:false } or { Fixes.Count: > 0 } || RegionCorrections.Count > 0;
    public string StatusText => State switch
    {
        BatchState.Processing => "处理中",
        BatchState.Completed => "已完成",
        BatchState.Failed => "失败",
        _ when HasLocalEdits => "已调节",
        _ => "待处理",
    };

    public string? Error { get; private set; }
    public string? OutputPath { get; private set; }
    public BitmapSource? Thumbnail
    {
        get => thumbnail;
        internal set
        {
            if (ReferenceEquals(thumbnail, value))
                return;
            thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }
    internal ProtectionHistory Protection => protection ??= new ProtectionHistory();
    internal void RestoreProtection(ProtectionMask? saved)
    {
        protection=null;
        if(saved==null) return;
        foreach(var edit in saved.Edits) Protection.Add(edit);
        Protection.BlocksEmission=saved.BlocksEmission;
    }
    internal ProtectionMask? GetProtectionMask() => protection?.Snapshot();
    internal RegionMask? Regions { get; set; }
    internal SceneDraft CompositeDraft { get; } = new();
    internal GlowArea LocalArea { get; set; } = GlowArea.Person;
    internal int LocalPerson { get; set; }
    internal PartKey Part(GlowArea area) => new(area == GlowArea.Background ? 0 : LocalPerson, area);
    internal PartKey CurrentPart => Part(LocalArea);
    internal Dictionary<PartKey, LocalLook> PreviousLook { get; } = [];
    internal Dictionary<PartKey, PartHistory> PartHistories { get; } = [];
    internal List<double[]> RegionCorrections { get; } = [];
    internal (RegionMask? Face, bool Protected, GlowArea Target)? PreviousFace { get; set; }
    internal void NotifyAdjustments() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
    internal ProtectionMask? GetProcessingMask() => Regions is { } regions && (regions.Active || regions.LimitsGlow || regions.Face != null || regions.Parsed)
        ? (GetProtectionMask() ?? new ProtectionMask([], false)) with { Regions = regions }
        : GetProtectionMask();

    public bool IsIncluded
    {
        get => included;
        set
        {
            if (included == value)
                return;
            included = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsIncluded)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal TiffDocument OpenDocument()
    {
        lock (documentGate)
        {
            EnsureVersion();
            if (document != null)
                return document;

            var opened = IsRoundTrip ? TiffDocument.Open(InputPath) : TiffDocument.OpenCopy(InputPath);
            EnsureVersion();
            document = opened;
            return opened;
        }
    }

    internal bool Retry()
    {
        lock (stateGate)
        {
            if (State != BatchState.Failed)
                return false;

            State = BatchState.Pending;
            Error = null;
        }

        NotifyStateChanged();
        return true;
    }

    internal bool HasNewInputVersion()
    {
        try { return version != null && FileVersion.Read(InputPath) != version; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal bool TryStart()
    {
        lock (stateGate)
        {
            if (State != BatchState.Pending)
                return false;

            State = BatchState.Processing;
        }

        NotifyStateChanged();
        return true;
    }

    internal void Complete(string outputPath)
    {
        lock (stateGate)
        {
            State = BatchState.Completed;
            OutputPath = outputPath;
        }

        NotifyStateChanged();
    }

    internal void Fail(string message)
    {
        lock (stateGate)
        {
            State = BatchState.Failed;
            Error = message;
        }

        NotifyStateChanged();
    }

    private void EnsureVersion()
    {
        if (version == null)
            throw new IOException("加入队列时无法读取这张图。请重新添加。", enqueueError);

        if (FileVersion.Read(InputPath) != version)
            throw new IOException("这张图在加入队列后已被修改。请先移出，再重新加入确认后的图。");
    }

    private void NotifyStateChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanInclude)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Error)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OutputPath)));
    }
}

internal static class BatchQueue
{
    internal static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    internal static async Task<bool> ProcessItemAsync(
        BatchItem item, BloomSettings settings, CancellationToken cancellationToken,
        ExportOptions? exportOptions, bool batchNames)
    {
        if (cancellationToken.IsCancellationRequested || !item.TryStart())
            return false;

        string result;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        GlowLog.Write("image.start", new { item.InputPath, settings });
        try
        {
            var mask = item.GetProcessingMask();
            // Once an image starts, finish saving it before the UI can stop the queue.
            result = await Task.Run(() => ProcessItem(item, settings, mask, exportOptions, batchNames));
        }
        catch (Exception ex)
        {
            GlowLog.Write("image.failed", new { item.InputPath, milliseconds = timer.ElapsedMilliseconds }, ex);
            item.Fail(ex.Message);
            return true;
        }

        item.Complete(result);
        GlowLog.Write("image.saved", new { item.InputPath, output = result, milliseconds = timer.ElapsedMilliseconds });
        return true;
    }

    private static string ProcessItem(BatchItem item, BloomSettings settings, ProtectionMask? mask, ExportOptions? export, bool batchNames)
    {
        var document = item.OpenDocument();
        if (export == null)
        {
            if (!item.IsRoundTrip)
                throw new InvalidOperationException("请先选择导出位置和格式。");
            document.ApplySettings(settings, mask);
            return item.InputPath;
        }

        string folder = Path.GetFullPath(export.Folder);
        Directory.CreateDirectory(folder);
        string stem = batchNames ? Path.GetFileNameWithoutExtension(item.FileName) + export.Name : export.Name;
        return SaveUnique(folder, GetOutputStem(stem), export.Extension,
            destination => document.SaveExport(destination, settings, export, mask));
    }

    private static string SaveUnique(string folder, string stem, string extension, Action<string> save)
    {
        for (int ordinal = 1; ordinal < int.MaxValue; ordinal++)
        {
            string suffix = ordinal == 1 ? extension : $"_{ordinal}{extension}";
            string destination = Path.Combine(folder, stem + suffix);
            if (File.Exists(destination) || Directory.Exists(destination))
                continue;

            try
            {
                save(destination);
                return destination;
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 80 or 183 || File.Exists(destination) || Directory.Exists(destination))
            {
                // Another process created the candidate after the existence check. Try the next name.
            }
        }

        throw new IOException("无法生成可用的导出文件名。请换一个保存文件夹。");
    }

    private static string GetOutputStem(string fileName)
    {
        string stem = string.Join('_', fileName.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.');
        const int maxStemLength = 230;
        if (stem.Length > maxStemLength)
        {
            int length = char.IsHighSurrogate(stem[maxStemLength - 1]) ? maxStemLength - 1 : maxStemLength;
            stem = stem[..length].TrimEnd(' ', '.');
        }

        return stem.Length == 0 ? "照片" : stem;
    }
}
