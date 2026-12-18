using System.IO;
using System.Text.Json;

namespace CaptureOneGlow;

internal static class GlowLog
{
    private static readonly object Gate = new();

    internal static void Write(string operation, object? details = null, Exception? error = null)
    {
        try
        {
            var now = DateTimeOffset.Now;
            string directory = Path.Combine(PresetLibrary.Home, "logs");
            Directory.CreateDirectory(directory);
            string line = JsonSerializer.Serialize(new { time = now, operation, details, error = error?.ToString() });
            lock (Gate)
            {
                using var stream = new FileStream(Path.Combine(directory, $"glow-{now:yyyyMMdd}-{Environment.ProcessId}.log"),
                    FileMode.Append, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream);
                writer.WriteLine(line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }
}
