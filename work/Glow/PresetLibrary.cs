using System.IO;
using System.Text.Json;

namespace CaptureOneGlow;

internal sealed record StylePreset(string Id, string Name, string Category, BloomSettings Settings,
    string? Thumbnail = null, string? Example = null, SceneSignature? Scene = null);

internal sealed class AdjustmentHistory(BloomSettings initial)
{
    internal List<BloomSettings> Entries { get; } = [initial];
    internal int Index { get; set; }
    internal bool Edited { get; set; }
    internal BloomSettings Current => Entries[Index];

    internal bool Record(BloomSettings settings)
    {
        if (settings == Current) return false;
        Edited = true;
        Entries.RemoveRange(Index + 1, Entries.Count - Index - 1);
        Entries.Add(settings);
        if (Entries.Count > 60) Entries.RemoveAt(0);
        Index = Entries.Count - 1;
        return true;
    }

    internal AdjustmentHistory Copy()
    {
        var copy = new AdjustmentHistory(Entries[0]) { Index = Index, Edited = Edited };
        copy.Entries.AddRange(Entries.Skip(1));
        return copy;
    }
}

internal readonly record struct SceneSignature(double Brightness, double Highlights, double Color)
{
    internal static SceneSignature From(ushort[] pixels, RgbSpace? space = null)
    {
        double sum = 0;
        int light = 0, colorful = 0, count = 0;
        for (int i = 0; i < pixels.Length; i += 51)
        {
            double r = pixels[i] / 65535.0, g = pixels[i + 1] / 65535.0, b = pixels[i + 2] / 65535.0;
            double peak = Math.Max(r, Math.Max(g, b));
            sum += space is { Native: true } ? space.Brightness(pixels, i) / 65535d : r * .2126 + g * .7152 + b * .0722;
            if (peak >= .8) light++;
            if (peak - Math.Min(r, Math.Min(g, b)) >= .4) colorful++;
            count++;
        }
        return count == 0 ? default : new(sum / count, (double)light / count, (double)colorful / count);
    }

    internal double Distance(SceneSignature other) => Math.Abs(Brightness - other.Brightness)
        + Math.Abs(Highlights - other.Highlights) + Math.Abs(Color - other.Color);
}

internal sealed class PresetLibrary(string folder)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const long MaxPackBytes = 24 * 1024 * 1024;
    private sealed record PresetPack(int Version, StylePreset[] Presets);
    internal static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CaptureOneGlow");
    internal static PresetLibrary Current => new(Path.Combine(Home, "Presets"));
    internal static IReadOnlyList<StylePreset> BuiltIn { get; } = ReadBuiltIn();
    internal static BloomSettings Default => BuiltIn[0].Settings;

    private static StylePreset[] ReadBuiltIn()
    {
        using var stream = typeof(PresetLibrary).Assembly.GetManifestResourceStream("CaptureOneGlow.BuiltInPresets")!;
        return JsonSerializer.Deserialize<StylePreset[]>(stream) ?? throw new InvalidDataException("内置预设为空。");
    }

    internal IReadOnlyList<StylePreset> Read()
    {
        var entries = new List<StylePreset>();
        if (Directory.Exists(folder))
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                try
                {
                    if (new FileInfo(path).Length > 256 * 1024) continue;
                    var entry = JsonSerializer.Deserialize<StylePreset>(File.ReadAllText(path));
                    if (entry != null && string.Equals(entry.Id, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
                        entries.Add(Validate(entry));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
                { GlowLog.Write("preset.read", new { path }, ex); }
            }
        }
        string legacy = Path.Combine(Path.GetDirectoryName(folder)!, "preset-v3.json");
        if (File.Exists(legacy))
        {
            try
            {
                var settings = JsonSerializer.Deserialize<BloomSettings>(File.ReadAllText(legacy));
                entries.Add(Validate(new("legacy", "旧版个人预设", "旧版", settings), requireGuid: false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
            { GlowLog.Write("preset.legacy", error: ex); }
        }
        return entries.OrderBy(p => p.Category).ThenBy(p => p.Name).ToArray();
    }

    internal void Save(StylePreset entry)
    {
        Validate(entry);
        Directory.CreateDirectory(folder);
        Write(Path.Combine(folder, entry.Id + ".json"), entry);
    }

    internal void Delete(StylePreset entry)
    {
        Validate(entry);
        File.Delete(Path.Combine(folder, entry.Id + ".json"));
    }

    internal void Export(string path)
    {
        var entries = Read().Select(p => p.Id == "legacy" ? p with { Id = Guid.NewGuid().ToString("N") } : p).ToArray();
        Write(path, new PresetPack(1, entries));
    }

    internal int Import(string path)
    {
        if (new FileInfo(path).Length > MaxPackBytes)
            throw new InvalidDataException("预设库文件超过 24 MB。");
        var pack = JsonSerializer.Deserialize<PresetPack>(File.ReadAllText(path));
        if (pack is not { Version: 1, Presets: not null })
            throw new InvalidDataException("无法识别这个预设库文件。");
        var entries = pack.Presets.Select(p => Validate(p)).DistinctBy(p => p.Id).ToArray();
        int added = 0;
        Directory.CreateDirectory(folder);
        foreach (var entry in entries)
        {
            string target = Path.Combine(folder, entry.Id + ".json");
            if (Write(target, entry, overwrite: false)) added++;
        }
        return added;
    }

    private static StylePreset Validate(StylePreset? entry, bool requireGuid = true)
    {
        if (entry == null || (requireGuid && !Guid.TryParseExact(entry.Id, "N", out _)) ||
            string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 64 ||
            string.IsNullOrWhiteSpace(entry.Category) || entry.Category.Length > 40 ||
            entry.Example?.Length > 255 || entry.Thumbnail?.Length > 180000 ||
            entry.Settings.RadiusPercent is < .2 or > 10 || !Enum.IsDefined(entry.Settings.BlendMode))
            throw new InvalidDataException("预设名称、分类或参数无效。");
        return entry;
    }

    private static bool Write<T>(string path, T value, bool overwrite = true)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
            try { File.Move(temporary, path, overwrite); }
            catch (IOException) when (!overwrite && File.Exists(path)) { return false; }
            return true;
        }
        finally
        {
            FileSafety.DeleteTemporary(temporary);
        }
    }
}
