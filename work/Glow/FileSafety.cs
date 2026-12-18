using System.IO;

namespace CaptureOneGlow;

internal static class FileSafety
{
    internal static void DeleteTemporary(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

internal readonly record struct FileVersion(long Length, DateTime CreationTime, DateTime LastWriteTime)
{
    internal static FileVersion Read(string path)
    {
        var info = new FileInfo(path);
        return new FileVersion(info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc);
    }
}
