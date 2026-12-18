using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private CheckBox facePick = null!;
    private Button undoFace = null!, clearFace = null!;
    private Task ChangeFace(bool restore)
    {
        if (Selected is not { Regions: { } current } item || Busy || loading || regionRequest != null)
            return Task.CompletedTask;
        facePick.IsChecked = false;
        var next = restore ? item.PreviousFace : null;
        item.PreviousFace = (current.Face, current.ProtectFace, current.GlowTarget);
        item.Regions = current with
        {
            Face = next?.Face, ProtectFace = next?.Protected ?? false,
            GlowTarget = next?.Target ?? (current.GlowTarget == GlowArea.Face ? GlowArea.Whole : current.GlowTarget)
        };
        MarkLocallyAdjusted(item);
        UpdateRegionControls(item);
        showRegionMask.IsChecked = next?.Face != null;
        if (next?.Face != null) overlayArea.SelectedIndex = 2;
        return RenderPreview(immediate: true);
    }
    private Point? faceStart;
    private List<FacePart>? faceCandidates;
    private (Rect Box, ModifierKeys Keys)? pendingFace;
    private CancellationTokenSource? faceWork;
    private void FaceShortcut_Click(object sender, RoutedEventArgs args)
    {
        ((RadioButton)ToolTabs.Children[4]).IsChecked = true;
        facePick.IsChecked = true;
        Dispatcher.InvokeAsync(() => facePick.BringIntoView());
    }
    private sealed record FacePart(Int32Rect Bounds, byte[] Alpha, BitmapSource Tint)
    {
        public bool Hit(Rect box)
        {
            var r = Bounds;
            if (box.Width < 5 && box.Height < 5)
            {
                int x = (int)box.X - r.X, y = (int)box.Y - r.Y;
                return x >= 0 && y >= 0 && x < r.Width && y < r.Height && Alpha[y * r.Width + x] > 32;
            }
            return box.Contains(r.X + r.Width / 2d, r.Y + r.Height / 2d) ||
                Hit(new Rect(box.X + box.Width / 2, box.Y + box.Height / 2, 0, 0));
        }
    }

    // The local face node returns one soft matte for all faces. Keep each connected
    // island and its feathered edge independent, without another model invocation on hover.
    private static List<FacePart> SplitFaces(RegionMask mask, int dx = 0, int dy = 0)
    {
        var parts = new List<FacePart>();
        int w = mask.Width, h = mask.Height;
        var pixels = (byte[])mask.Coverage.Clone();
        var island = new List<(int Index, byte Value)>();
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == 0) continue;
            island.Clear();
            int left = i % w, right = left, top = i / w, bottom = top;
            Visit(i);
            for (int k = 0; k < island.Count; k++)
            {
                int p = island[k].Index, x = p % w, y = p / w;
                left = Math.Min(x, left); right = Math.Max(x, right); bottom = Math.Max(y, bottom);
                if (x > 0) Visit(p - 1);
                if (x + 1 < w) Visit(p + 1);
                if (y > 0) Visit(p - w);
                if (y + 1 < h) Visit(p + w);
            }
            if (island.Count < 16) continue;
            int width = right - left + 1, height = bottom - top + 1;
            var alpha = new byte[width * height];
            var color = new byte[alpha.Length * 4];
            foreach (var (p, value) in island)
            {
                int n = (p / w - top) * width + p % w - left;
                alpha[n] = value;
                color[n * 4] = 209; color[n * 4 + 1] = 240; color[n * 4 + 2] = 83; color[n * 4 + 3] = value;
            }
            var tint = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, color, width * 4);
            tint.Freeze();
            parts.Add(new FacePart(new Int32Rect(left + dx, top + dy, width, height), alpha, tint));
        }
        return parts;

        void Visit(int p)
        {
            if (pixels[p] == 0) return;
            island.Add((p, pixels[p]));
            pixels[p] = 0;
        }
    }

    private void ClearFaceDrag()
    {
        faceStart = null;
        FaceBox.Visibility = Visibility.Collapsed;
        FaceHover.Children.Clear();
    }

    private void EndFacePick()
    {
        faceWork?.Cancel();
        pendingFace = null;
        if (faceStart != null) ImageViewport.ReleaseMouseCapture();
        ClearFaceDrag();
        PreviewCanvas.ClearValue(CursorProperty);
        if (Selected is { } item && !loading) UpdateRegionControls(item);
    }

    private bool BeginFaceDrag(Point p)
    {
        if (facePick.IsChecked != true || !PreviewCanvas.IsMouseOver || Busy || loading) return false;
        if (ImageViewport.CaptureMouse()) faceStart = p;
        return true;
    }

    private Rect FaceBounds(Point p)
    {
        var box = new Rect(faceStart ?? p, p);
        box.Scale((original?.PixelWidth??preview.Width) / PreviewCanvas.ActualWidth, (original?.PixelHeight??preview.Height) / PreviewCanvas.ActualHeight);
        return box;
    }

    private void MoveFaceDrag(Point p)
    {
        if (faceStart is { } start)
        {
            var box = new Rect(start, p);
            Canvas.SetLeft(FaceBox, box.X); Canvas.SetTop(FaceBox, box.Y);
            FaceBox.Width = box.Width; FaceBox.Height = box.Height;
            FaceBox.Visibility = Visibility.Visible;
        }
        var area = FaceBounds(p);
        if (faceCandidates == null) return;
        double sx = PreviewCanvas.ActualWidth / (original?.PixelWidth??preview.Width), sy = PreviewCanvas.ActualHeight / (original?.PixelHeight??preview.Height);
        int index = 0;
        foreach (var part in faceCandidates)
        {
            if (!part.Hit(area)) continue;
            if (FaceHover.Children.Count == index)
                FaceHover.Children.Add(new Image { Stretch = Stretch.Fill });
            var marker = (Image)FaceHover.Children[index++];
            marker.Source = part.Tint;
            Canvas.SetLeft(marker, part.Bounds.X * sx);
            Canvas.SetTop(marker, part.Bounds.Y * sy);
            marker.Width = part.Bounds.Width * sx;
            marker.Height = part.Bounds.Height * sy;
        }
        if (FaceHover.Children.Count > index) FaceHover.Children.RemoveRange(index, FaceHover.Children.Count - index);
    }

    private void FinishFaceDrag(Point p)
    {
        pendingFace = (FaceBounds(p), Keyboard.Modifiers);
        ClearFaceDrag();
        if (faceWork == null) _ = PrepareFaces(false);
        else regionStatus.Text = "已记下位置，识别后自动选中…";
    }

    private async Task PrepareFaces(bool all)
    {
        if (Selected is not { CanInclude: true } item || original is not { } image || loading || Busy ||
            regionRequest != null)
        {
            facePick.IsChecked = false;
            regionStatus.Text = "请等当前识别完成后再选脸。";
            return;
        }
        using var request = new CancellationTokenSource();
        faceWork = regionRequest = request;
        MaskBusy(true);
        var token = request.Token;
        try
        {
            var person = item.Regions;
            if (person == null)
            {
                regionStatus.Text = "正在分离人物，可以先框脸…";
                person = await ComfyMasks.Run(image, false, [], token);
                if (!Current()) return;
                item.Regions = person;
                UpdateRegionControls(item);
            }
            if (faceCandidates == null)
            {
                regionStatus.Text = "正在识别人脸，可以先框脸…";
                var mask = await ComfyMasks.Run(image, false, [], token, true);
                var parts = await Task.Run(() => SplitFaces(mask), token);
                if (!Current()) return;
                faceCandidates = parts;
            }
            if (!Current()) return;
            UpdateRegionControls(item);
            if (!all && pendingFace == null)
            {
                regionStatus.Text = faceCandidates.Count == 0 ? "请紧贴脸部拖框，尝试局部识别。" :
                    "移到脸上预览，点选或拖框。Shift 加选，Alt 减选，Esc 退出。";
                MoveFaceDrag(Mouse.GetPosition(PreviewCanvas));
                return;
            }
            do
            {
                var pick = pendingFace;
                pendingFace = null;
                var hits = all ? faceCandidates : faceCandidates.Where(f => f.Hit(pick!.Value.Box)).ToList();
                if (hits.Count == 0 && pick is { } retry && retry.Box.Width >= 8 && retry.Box.Height >= 8)
                {
                    var rect = retry.Box;
                    rect.Inflate(rect.Width * .35, rect.Height * .35);
                    rect.Intersect(new Rect(0, 0, image.PixelWidth, image.PixelHeight));
                    if (rect.Width >= 8 && rect.Height >= 8)
                    {
                        regionStatus.Text = "正在放大框内区域，重新找脸…";
                        var crop = new Int32Rect((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
                        var small = new CroppedBitmap(image, crop);
                        small.Freeze();
                        var detail = await ComfyMasks.Run(small, false, [], token, true);
                        if (!Current()) return;
                        if (pendingFace != null) continue;
                        hits = SplitFaces(detail, crop.X, crop.Y).Where(f => f.Hit(retry.Box)).ToList();
                        faceCandidates.AddRange(hits);
                    }
                }
                if (hits.Count == 0)
                {
                    regionStatus.Text = "没选中脸。请框住整张脸，或使用手绘保护。";
                    continue;
                }
                var current = item.Regions!;
                var keys = pick?.Keys ?? ModifierKeys.None;
                bool subtract = keys.HasFlag(ModifierKeys.Alt);
                var data = (subtract || keys.HasFlag(ModifierKeys.Shift)) && current.Face != null
                    ? (byte[])current.Face.Coverage.Clone() : new byte[current.Coverage.Length];
                bool matched = false;
                foreach (var hit in hits)
                {
                    var b = hit.Bounds;
                    for (int i = 0; i < hit.Alpha.Length; i++)
                    {
                        if (hit.Alpha[i] == 0) continue;
                        int j = (b.Y + i / b.Width) * current.Width + b.X + i % b.Width;
                        matched |= current.Coverage[j] > 128 && hit.Alpha[i] > 128;
                        data[j] = subtract ? (byte)0 : Math.Max(data[j], hit.Alpha[i]);
                    }
                }
                if (!matched && !subtract) { regionStatus.Text = "选区在人物外，请先点选补回人物。"; continue; }
                if (current.Face == null ? subtract : current.ProtectFace && current.Face.Coverage.AsSpan().SequenceEqual(data))
                {
                    overlayArea.SelectedIndex = 2;
                    showRegionMask.IsChecked = current.Face != null;
                    regionStatus.Text = "选区没有变化。Shift 加选，Alt 减选。";
                    continue;
                }
                var face = data.Any(v => v > 128) ? new RegionMask(data, current.Width, current.Height, default, default) : null;
                item.PreviousFace = (current.Face, current.ProtectFace, current.GlowTarget);
                item.Regions = current with { Face = face, ProtectFace = face != null,
                    GlowTarget = face == null && current.GlowTarget == GlowArea.Face ? GlowArea.Whole : current.GlowTarget };
                MarkLocallyAdjusted(item);
                UpdateRegionControls(item);
                overlayArea.SelectedIndex = face == null ? 0 : 2;
                showRegionMask.IsChecked = face != null;
                CompareEffect.IsChecked = true;
                regionStatus.Text = face == null ? "脸部保护已清除。" : item.Regions.GlowTarget == GlowArea.Face
                    ? "已选脸部，辉光仅作用于脸部。" : "已保护脸部。调节时自动隐藏叠层。";
                await RenderPreview(immediate: true);
            } while (!all && pendingFace != null && Current());
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            GlowLog.Write("face.pick.failed", error: ex);
            if (Current()) regionStatus.Text = "识别失败，请检查本地 ComfyUI 和人脸节点，或使用手绘保护。";
        }
        finally { pendingFace = null; faceWork = regionRequest = null; MaskBusy(false); }

        bool Current() => !token.IsCancellationRequested && Selected == item && item.CanInclude && !Busy;
    }
}
