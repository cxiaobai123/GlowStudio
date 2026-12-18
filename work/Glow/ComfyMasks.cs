using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

internal static class ComfyMasks
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:8191/"),
        Timeout = TimeSpan.FromSeconds(15)
    };

    internal static async Task<RegionMask> Run(BitmapSource image, bool refine, IReadOnlyList<double[]> corrections,
        CancellationToken token, bool faceOnly = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        var caller = token;
        token = deadline.Token;
        string maskRoot = Path.GetDirectoryName(SceneWorker.Models) ?? "";
        string? uploadName = null, promptId = null, outputFile = null, outputSubfolder = null;
        bool completed = false, outputKnown = false;
        try
        {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        bytes.Position = 0;
        using var form = new MultipartFormDataContent();
        form.Add(new StreamContent(bytes), "image", $"glow-{Guid.NewGuid():N}.png");
        var uploaded = await Post("upload/image", form, token);
        string filename = uploaded.GetProperty("name").GetString()!;
        uploadName = filename;
        var graph = new Dictionary<string, object>
        {
            ["1"] = Node("LoadImage", new { image = filename }),
            ["2"] = Node("LoadBackgroundRemovalModel", new { bg_removal_name = "birefnet.safetensors" }),
            ["3"] = Node("RemoveBackground", new { image = Link("1"), bg_removal_model = Link("2") }),
            ["4"] = Node("GlowMaskRefinement", new { image = Link("1"), mask = Link("3"), refine,
                corrections = JsonSerializer.Serialize(corrections) }),
            ["5"] = Node("MaskToImage", new { mask = Link("4") }),
            ["6"] = Node("SaveImage", new { images = Link("5"), filename_prefix = "glow-mask" })
        };
        if (faceOnly)
        {
            graph.Remove("2");
            graph.Remove("3");
            graph["4"] = Node("GlowFaceMask", new { image = Link("1") });
        }
        using var prompt = JsonContent.Create(new { prompt = graph });
        var accepted = await Post("prompt", prompt, token);
        string id = accepted.GetProperty("prompt_id").GetString()!;
        promptId = id;
        while (true)
        {
            await Task.Delay(450, token);
            var history = await Client.GetFromJsonAsync<JsonElement>("history/" + Uri.EscapeDataString(id), token);
            if (!history.TryGetProperty(id, out var job)) continue;
            if (!job.GetProperty("outputs").TryGetProperty("6", out var output))
                throw new InvalidDataException("ComfyUI 未生成蒙版。" + job.GetProperty("status").GetRawText());
            var file = output.GetProperty("images")[0];
            outputFile = file.GetProperty("filename").GetString()!;
            outputSubfolder = file.TryGetProperty("subfolder", out var folder) ? folder.GetString() ?? "" : "";
            outputKnown = true;
            string query = string.Join("&", new[] { "filename", "subfolder", "type" }.Select(
                key => key + "=" + Uri.EscapeDataString(file.GetProperty(key).GetString()!)));
            var result = await Client.GetByteArrayAsync("view?" + query, token);
            using var stream = new MemoryStream(result);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (frame.PixelWidth != image.PixelWidth || frame.PixelHeight != image.PixelHeight)
                throw new InvalidDataException("ComfyUI 返回的蒙版与照片尺寸不同。");
            var gray = new FormatConvertedBitmap(frame, PixelFormats.Gray8, null, 0);
            var coverage = new byte[checked(gray.PixelWidth * gray.PixelHeight)];
            gray.CopyPixels(coverage, gray.PixelWidth, 0);
            completed = true;
            return new RegionMask(coverage, gray.PixelWidth, gray.PixelHeight, default, default);
        }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !caller.IsCancellationRequested)
        {
            throw new TimeoutException("本地蒙版识别超过 4 分钟，已停止等待。可以重试或改用较小的图片。");
        }
        finally
        {
            if (promptId != null && !completed) await CancelRemoteAsync(promptId);
            DeleteMaskFile(maskRoot, "input", null, uploadName);
            if (outputKnown) DeleteMaskFile(maskRoot, "output", outputSubfolder, outputFile);
        }
    }

    private static async Task CancelRemoteAsync(string id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            using var remove = await Client.PostAsync("queue", new StringContent(
                JsonSerializer.Serialize(new { delete = new[] { id } }), Encoding.UTF8, "application/json"), timeout.Token);
            using var interrupt = await Client.PostAsync("interrupt", new StringContent(
                JsonSerializer.Serialize(new { prompt_id = id }), Encoding.UTF8, "application/json"), timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { }
    }

    private static void DeleteMaskFile(string maskRoot, string folder, string? subfolder, string? name)
    {
        if (string.IsNullOrWhiteSpace(maskRoot) || string.IsNullOrWhiteSpace(name)) return;
        try
        {
            string baseDir = Path.GetFullPath(Path.Combine(maskRoot, folder));
            string relative = Path.Combine(string.IsNullOrWhiteSpace(subfolder) ? "" : subfolder, Path.GetFileName(name));
            string target = Path.GetFullPath(Path.Combine(baseDir, relative));
            if (!target.StartsWith(baseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(target)) File.Delete(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    private static object Node(string type, object inputs) => new { class_type = type, inputs };
    private static object[] Link(string id) => [id, 0];

    private static async Task<JsonElement> Post(string route, HttpContent content, CancellationToken token)
    {
        using var response = await Client.PostAsync(route, content, token);
        string body = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode)
            throw new InvalidDataException($"ComfyUI {route} ({(int)response.StatusCode}) {body}");
        return JsonSerializer.Deserialize<JsonElement>(body);
    }
}
