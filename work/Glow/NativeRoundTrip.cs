using System.IO;

namespace CaptureOneGlow;

internal sealed class NativeRoundTrip
{
    internal const string Argument = "--capture-one-native";
    private readonly string request;

    private NativeRoundTrip(string request, string[] paths)
    {
        this.request = request;
        Paths = paths;
    }

    internal string[] Paths { get; }
    internal bool IsCancelled => File.Exists(Path.ChangeExtension(request, ".cancel"));

    internal static NativeRoundTrip Open(string filename)
    {
        string request = Path.GetFullPath(filename);
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptureOneGlow", "NativeJobs");
        if (!BatchQueue.PathComparer.Equals(Path.GetDirectoryName(request), root) ||
            !Path.GetExtension(request).Equals(".request", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(request), "N", out _))
            throw new InvalidDataException("Capture One 往返任务路径无效。");

        string[] paths = LaunchInbox.NormalizeArguments(File.ReadAllLines(request));
        if (paths.Length == 0 || !paths.All(path => File.Exists(path) && TiffDocument.IsTiffPath(path)))
            throw new InvalidDataException("Capture One 往返任务需要 TIFF 副本。");
        return new NativeRoundTrip(request, paths);
    }

    internal void Submit(IEnumerable<string> savedPaths)
    {
        if (IsCancelled)
            return;
        var allowed = Paths.ToHashSet(BatchQueue.PathComparer);
        string[] completed = savedPaths.Where(path => allowed.Contains(path) && File.Exists(path))
            .Distinct(BatchQueue.PathComparer).ToArray();
        string result = Path.ChangeExtension(request, ".result");
        string temporary = Path.ChangeExtension(request, ".pending");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var output = new StreamWriter(file))
            {
                foreach (string path in completed)
                    output.WriteLine(path);
                output.Flush();
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, result);
            GlowLog.Write("native.result", new { request, completed });
        }
        finally
        {
            FileSafety.DeleteTemporary(temporary);
        }
    }
}
