using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private const int FilmstripEdge = 300;
    private readonly Dictionary<FrameworkElement, BatchItem> filmstripTiles = [];
    private readonly Dictionary<BatchItem, CancellationTokenSource> filmstripRequests = [];
    private readonly SemaphoreSlim filmstripReader = new(1);
    private readonly HashSet<BatchItem> unavailableThumbnails = [];
    private (ushort[] Pixels, int Width, int Height) filmstripSample;
    private (BatchItem Item, BloomSettings Settings, ProtectionMask? Mask, RegionMask? Regions)? liveThumbnail;
    private bool filmstripClosed;

    private void FilmstripTile_Loaded(object sender, RoutedEventArgs e) => BindFilmstripTile((FrameworkElement)sender);
    private void FilmstripTile_Unloaded(object sender, RoutedEventArgs e) => UnbindFilmstripTile((FrameworkElement)sender);
    private void FilmstripTile_ContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var tile = (FrameworkElement)sender;
        UnbindFilmstripTile(tile);
        if (tile.IsLoaded)
            BindFilmstripTile(tile);
    }

    private void BindFilmstripTile(FrameworkElement tile)
    {
        if (filmstripClosed || tile.DataContext is not BatchItem item || !filmstripTiles.TryAdd(tile, item))
            return;
        if (item == Selected && original != null && !loading)
            RefreshLiveThumbnail(item, GetSettings());
        else
            QueueFilmstripThumbnail(item);
    }

    private void UnbindFilmstripTile(FrameworkElement tile)
    {
        if (!filmstripTiles.Remove(tile, out var item) || filmstripTiles.ContainsValue(item))
            return;
        InvalidateThumbnail(item);
    }

    private void InvalidateThumbnail(BatchItem item)
    {
        CancelFilmstripRequest(item);
        item.Thumbnail = null;
        if (liveThumbnail?.Item == item)
            liveThumbnail = null;
    }

    private void CancelFilmstripRequest(BatchItem item)
    {
        if (filmstripRequests.Remove(item, out var request))
            request.Cancel();
    }

    private void QueueFilmstripThumbnail(BatchItem item)
    {
        if (filmstripClosed || !filmstripTiles.ContainsValue(item) || item.Thumbnail != null ||
            filmstripRequests.ContainsKey(item) || unavailableThumbnails.Contains(item))
            return;
        bool completed = item.State == BatchState.Completed;
        string? outputPath = item.OutputPath;
        var settings = !completed && item.Adjustments is { } own ? own.Current : default;
        var mask = completed ? null : item.GetProtectionMask();
        var regions = completed ? null : item.Regions;
        _ = GenerateFilmstripThumbnail(item, async token =>
        {
            // Give navigation and the primary preview first access to the decoder.
            await Dispatcher.Yield(DispatcherPriority.Background);
            await filmstripReader.WaitAsync(token);
            try
            {
                return await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var document = completed && outputPath != null ? TiffDocument.OpenCopy(outputPath) : item.OpenDocument();
                    var sample = document.MakePreview(FilmstripEdge);
                    return MakeFilmstripBitmap(sample, settings, mask, regions, token, document.WorkingSpace);
                }, token);
            }
            finally { filmstripReader.Release(); }
        });
    }

    private void RefreshLiveThumbnail(BatchItem item, BloomSettings settings)
    {
        if (filmstripClosed || filmstripSample.Pixels == null || !filmstripTiles.ContainsValue(item))
            return;
        if (item.State == BatchState.Completed)
            settings = default;
        var mask = item.State == BatchState.Completed ? null : item.GetProtectionMask();
        var regions = item.State == BatchState.Completed ? null : item.Regions;
        var snapshot = (item, settings, mask, regions);
        if (liveThumbnail == snapshot && (item.Thumbnail != null || filmstripRequests.ContainsKey(item)))
            return;
        liveThumbnail = snapshot;
        unavailableThumbnails.Remove(item);
        var sample = filmstripSample;
        var space = selectedDocument?.WorkingSpace ?? RgbSpace.Srgb;
        CancelFilmstripRequest(item);
        _ = GenerateFilmstripThumbnail(item, token =>
            Task.Run(() => MakeFilmstripBitmap(sample, settings, mask, regions, token, space), token));
    }

    private async Task GenerateFilmstripThumbnail(BatchItem item, Func<CancellationToken, Task<BitmapSource>> make)
    {
        using var request = new CancellationTokenSource();
        filmstripRequests[item] = request;
        try
        {
            var image = await make(request.Token);
            if (!request.IsCancellationRequested && !filmstripClosed && filmstripTiles.ContainsValue(item))
                item.Thumbnail = image;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or NotSupportedException or ImageMagick.MagickException)
        {
            if (!request.IsCancellationRequested && !filmstripClosed && unavailableThumbnails.Add(item))
                GlowLog.Write("thumbnail.failed", new { item.InputPath }, ex);
        }
        finally
        {
            if (filmstripRequests.TryGetValue(item, out var current) && request == current)
                filmstripRequests.Remove(item);
        }
    }

    private void RefreshCompletedThumbnail(BatchItem item)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => RefreshCompletedThumbnail(item));
            return;
        }
        if (filmstripClosed || !filmstripTiles.ContainsValue(item))
            return;
        unavailableThumbnails.Remove(item);
        InvalidateThumbnail(item);
        QueueFilmstripThumbnail(item);
    }

    private void CloseFilmstrip()
    {
        filmstripClosed = true;
        foreach (var request in filmstripRequests.Values)
            request.Cancel();
        filmstripRequests.Clear();
        filmstripTiles.Clear();
        unavailableThumbnails.Clear();
    }

    private static BitmapSource DownsampleDisplay(BitmapSource image)
    {
        double scale = Math.Min(1, FilmstripEdge / (double)Math.Max(image.PixelWidth, image.PixelHeight));
        if (scale == 1)
            return image;
        double scaleX = Math.Max(1, Math.Round(image.PixelWidth * scale)) / image.PixelWidth;
        double scaleY = Math.Max(1, Math.Round(image.PixelHeight * scale)) / image.PixelHeight;
        var resized = new TransformedBitmap(image, new ScaleTransform(scaleX, scaleY));
        int stride = checked(resized.PixelWidth * 3);
        var rgb = new byte[checked(stride * resized.PixelHeight)];
        resized.CopyPixels(rgb, stride, 0);
        var thumbnail = BitmapSource.Create(resized.PixelWidth, resized.PixelHeight, 96, 96, PixelFormats.Rgb24, null, rgb, stride);
        thumbnail.Freeze();
        return thumbnail;
    }

    private BitmapSource MakeFilmstripBitmap((ushort[] Pixels, int Width, int Height) sample,
        BloomSettings settings, ProtectionMask? mask, RegionMask? regions, CancellationToken token, RgbSpace space)
    {
        byte[]? coverage = settings.HasAdjustments || regions?.Active == true
            ? MaskRaster.Render(mask, sample.Width, sample.Height, cancellationToken: token) : null;
        var pixels = PhotoEffects.Render(sample.Pixels, sample.Width, sample.Height, settings, coverage,
            mask?.BlocksEmission == true, token, regions: regions, space: space);
        return MakeBitmap(space.ForMonitor(pixels, sample.Width, sample.Height, monitor, token), sample.Width, sample.Height, preferences.Dither);
    }
}
