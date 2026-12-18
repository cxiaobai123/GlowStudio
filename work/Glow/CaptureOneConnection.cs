using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace CaptureOneGlow;

internal sealed record CaptureOneConnection(string? InboxFolder, string? OutputFolder, bool AutoProcess, BloomSettings AutoSettings)
{
    internal static CaptureOneConnection Default => new(null, null, false, new BloomSettings(0.48, 2.2, 0.68, 0.45, 1, 0.6));

    private static string SettingsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CaptureOneGlow");
    private static string SettingsPath => Path.Combine(SettingsFolder, "connection-v41.json");

    internal static CaptureOneConnection Load()
    {
        try
        {
            string path = File.Exists(SettingsPath) ? SettingsPath : Path.Combine(SettingsFolder, "connection-v4.json");
            if (!File.Exists(path))
                return Default;
            var loaded = JsonSerializer.Deserialize<CaptureOneConnection>(File.ReadAllText(path));
            return loaded?.Validated() ?? Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            return Default;
        }
    }

    internal CaptureOneConnection Save()
    {
        var settings = Validated();
        string folder = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, $"connection-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, settings);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, SettingsPath, overwrite: true);
        }
        finally
        {
            FileSafety.DeleteTemporary(temporary);
        }
        return settings;
    }

    internal bool ShouldAutomaticallyProcess(string path)
    {
        if (!AutoProcess || InboxFolder == null || OutputFolder == null || !TiffDocument.IsTiffPath(path))
            return false;

        try
        {
            string? parent = Path.GetDirectoryName(Path.GetFullPath(path));
            return parent != null && BatchQueue.PathComparer.Equals(FolderIdentity(parent), FolderIdentity(InboxFolder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private CaptureOneConnection Validated()
    {
        string? inbox = NormalizeFolder(InboxFolder);
        string? output = NormalizeFolder(OutputFolder);
        if (AutoProcess)
        {
            if (inbox == null || output == null)
                throw new ArgumentException("请分别选择 Capture One 的收图文件夹和成品文件夹。");
            if (BatchQueue.PathComparer.Equals(FolderIdentity(inbox), FolderIdentity(output)))
                throw new ArgumentException("收图文件夹和成品文件夹必须是不同的目录。");
        }
        return this with { InboxFolder = inbox, OutputFolder = output };
    }

    private static string? NormalizeFolder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (!Path.IsPathFullyQualified(value) || !Directory.Exists(value))
            throw new DirectoryNotFoundException($"找不到文件夹，请重新选择。{value}");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
    }

    private static string FolderIdentity(string path)
    {
        const uint shareAll = 7;
        const uint backupSemantics = 0x02000000;
        using var handle = CreateFile(path, 0, shareAll, IntPtr.Zero, 3, backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException($"无法确认文件夹位置。{path}");
        var name = new StringBuilder(512);
        uint count = GetFinalPathNameByHandle(handle, name, (uint)name.Capacity, 0);
        if (count >= name.Capacity)
        {
            name.EnsureCapacity(checked((int)count + 1));
            count = GetFinalPathNameByHandle(handle, name, (uint)name.Capacity, 0);
        }
        if (count == 0 || count >= name.Capacity)
            throw new IOException($"无法确认文件夹位置。{path}");
        return Path.TrimEndingDirectorySeparator(name.ToString());
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint capacity, uint flags);
}
