using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly StackPanel fixTools = new() { Visibility = Visibility.Collapsed };
    private readonly UniformGrid fixBar = new() { Columns = 3, IsEnabled = false };
    private readonly Dictionary<PartKey, byte[]> fixedHits = [];
    private Button addPart = null!, subtractPart = null!, finishPart = null!, undoPart = null!, redoPart = null!, clearPart = null!;
    private bool fixing, subtracting, syncingFix;
    private byte[]? fixPreview;
    private CancellationTokenSource? pendingEdge;
    private readonly CheckBox showFix = new() { Content = "显示选区  M", IsChecked = true,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3,0,0,0) };

    private void CreateFixTools(Panel panel)
    {
        Button Add(Panel row, string name, Action action)
        {
            var button = ActionButton(name, () => { action(); return Task.CompletedTask; });
            row.Children.Add(button);
            return button;
        }
        panel.Children.Add(fixBar);
        addPart = Add(fixBar, "补选", () => BeginFix(false));
        subtractPart = Add(fixBar, "擦除", () => BeginFix(true));
        finishPart = Add(fixBar, "修边", () => { if (fixing) EndFix(); else BeginFix(false); });
        panel.Children.Add(fixTools);
        var options = new DockPanel { Margin = new Thickness(0,4,0,2) };
        var export = ActionButton("导出选区 PNG", ExportSelection);
        DockPanel.SetDock(export, Dock.Right);
        options.Children.Add(export);
        options.Children.Add(showFix);
        fixTools.Children.Add(options);
        showFix.Checked += (_, _) => UpdateProtectionVisibility();
        showFix.Unchecked += (_, _) => UpdateProtectionVisibility();
        var size = SliderRow(fixTools, "fixSize", "笔刷大小 %", .2, 24, 3, .1, recordSettings: false);
        DetachSettings(size);
        size.ValueChanged += MaskBrush_Changed;
        var hardness = SliderRow(fixTools, "fixHard", "笔刷硬度 %", 0, 100, 75, recordSettings: false);
        DetachSettings(hardness);
        hardness.ValueChanged += MaskBrush_Changed;
        Edge("fixGrow", "收缩  −   /   +  扩展", -20);
        Edge("fixFeather", "羽化", 0);
        var actions = new UniformGrid { Columns = 3 };
        fixTools.Children.Add(actions);
        undoPart = Add(actions, "撤销", () => StepFix(false));
        redoPart = Add(actions, "重做", () => StepFix(true));
        clearPart = Add(actions, "恢复 AI", () => SaveFix(PartFix.Empty));
        clearPart.ToolTip = "只恢复本区的 AI 边界，保留辉光和色彩。可撤销。";

        void DetachSettings(GlideSlider slider)
        {
            slider.GestureStarted -= SettingGesture_Started;
            slider.GestureCompleted -= SettingGesture_Completed;
        }
        void Edge(string key, string label, int min)
        {
            var slider = SliderRow(fixTools, key, label, min, 20, 0, recordSettings: false);
            DetachSettings(slider);
            bool sliding = false;
            slider.GestureStarted += (_, _) => sliding = true;
            slider.ValueChanged += (_, _) =>
            {
                if (!fixing || syncingFix) return;
                if (sliding) _ = PreviewEdge();
                else ApplyEdge();
            };
            slider.GestureCompleted += (_, _) => { sliding = false; ApplyEdge(); };
        }
        void ApplyEdge()
        {
            if (!fixing || syncingFix || Selected is not { Regions: { } r } item) return;
            pendingEdge?.Cancel();
            if (fixPreview != null) PaintMaskOverlay(fixPreview, PreviewBounds);
            SaveFix(r.Fix(EditPart(item)) with { Grow = (int)V("fixGrow"), Feather = (int)V("fixFeather") });
        }
    }

    private async Task PreviewEdge()
    {
        if (Selected is not { Regions: { } region } item) return;
        if (pendingEdge is { IsCancellationRequested: false }) return;
        showFix.IsChecked = true;
        using var request = pendingEdge = new CancellationTokenSource();
        var key = EditPart(item);
        int w = preview.Width, h = preview.Height;
        try
        {
            while (!request.IsCancellationRequested)
            {
                await Task.Delay(24, request.Token);
                var edge = region.Fix(key) with { Grow = (int)V("fixGrow"), Feather = (int)V("fixFeather") };
                var draft = region.SetFix(key, edge);
                var pixels = await Task.Run(() => draft.SampleArea(key.Area, w, h, request.Token, key.Owner)!, request.Token);
                if (request.IsCancellationRequested || !fixing || Selected != item || EditPart(item) != key) return;
                PaintMaskOverlay(pixels, PreviewBounds);
                if (edge.Grow == V("fixGrow") && edge.Feather == V("fixFeather")) return;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { GlowLog.Write("mask.edge.preview", error: ex); }
        finally { if (pendingEdge == request) pendingEdge = null; }
    }

    private async Task ExportSelection()
    {
        if (Busy || loading || !CanEditProtection || Selected is not { Regions: { } region } item || selectedDocument is not { } doc) return;
        var key = EditPart(item);
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出灰度蒙版 · 白色选中，黑色保留",
            Filter = "灰度 PNG|*.png", DefaultExt = ".png", OverwritePrompt = false,
            FileName = Path.GetFileNameWithoutExtension(item.FileName) + "_" + PartName(key) + "_mask.png"
        };
        if (picker.ShowDialog(this) != true) return;
        if (Busy || loading || Selected != item) return;
        string path = picker.FileName;
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || File.Exists(path))
        {
            StatusLabel.Text = "请使用新的 PNG 文件名，避免覆盖已有照片。";
            return;
        }
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var stop = new CancellationTokenSource();
        batchStop = stop;
        UpdateControls();
        StopButton.Visibility = Visibility.Collapsed;
        try
        {
            StatusLabel.Text = "正在导出 " + PartName(key) + "…";
            await Task.Run(() =>
            {
                int w = doc.Width, h = doc.Height;
                var mask = region.SampleArea(key.Area, w, h, default, key.Owner)!;
                if (!mask.Any(x => x != 0)) throw new InvalidOperationException("选区是空的，请先补选。");
                var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, mask, w);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = new FileStream(staging, FileMode.CreateNew)) encoder.Save(stream);
                File.Move(staging, path);
            });
            StatusLabel.Text = $"选区已保存 · {doc.Width} × {doc.Height} · " + Path.GetFileName(path);
        }
        catch (Exception ex) { StatusLabel.Text = "无法导出选区。" + ex.Message; }
        finally
        {
            if (ReferenceEquals(batchStop, stop)) batchStop = null;
            FileSafety.DeleteTemporary(staging);
            UpdateControls();
        }
    }

    private void BeginFix(bool erase)
    {
        if (!CanEditProtection || Selected is not { Regions: { } } item || activeBrush != null) return;
        facePick.IsChecked = false;
        ProtectionPanel.IsExpanded = false;
        regionClickMode = 0;
        showRegionMask.IsChecked = false;
        CompareEffect.IsChecked = true;
        HidePart();
        fixing = true;
        showFix.IsChecked = true;
        subtracting = erase;
        fixTools.Visibility = Visibility.Visible;
        finishPart.Content = cleaning ? "退出清场" : "完成";
        addPart.Content = erase ? "补选" : "✓ 补选";
        subtractPart.Content = erase ? "✓ 擦除" : "擦除";
        SyncFix(item);
        ImageViewport.Focus();
    }

    private void EndFix()
    {
        if (!fixing) return;
        if (activeBrush?.Target != null)
        {
            activeBrush = null;
            ImageViewport.ReleaseMouseCapture();
        }
        fixing = false;
        if(reviewingHero!=null)
        {
            reviewingHero=null;
            confirmHero.Visibility=Visibility.Collapsed;
        }
        CloseCleanup();
        pendingEdge?.Cancel();
        fixPreview = null;
        fixTools.Visibility = Visibility.Collapsed;
        finishPart.Content = "修边";
        addPart.Content = "补选";
        subtractPart.Content = "擦除";
        BrushCursor.Visibility = Visibility.Collapsed;
        if (displayedProtection != null) PaintMaskOverlay(displayedProtection, PreviewBounds);
        else MaskOverlayImage.Source = null;
        UpdateProtectionVisibility();
        if (Selected is { } item) SyncPart(item);
    }

    private void SyncFix(BatchItem item)
    {
        SyncCleanup(item);
        fixBar.IsEnabled = item.Regions != null && cleanupRequest == null;
        if (!fixing || item.Regions is not { } r) return;
        pendingEdge?.Cancel();
        var key = EditPart(item);
        var fix = r.Fix(key);
        syncingFix = true;
        try { Put("fixGrow", fix.Grow); Put("fixFeather", fix.Feather); }
        finally { syncingFix = false; }
        var history = item.PartHistories.GetValueOrDefault(key);
        undoPart.IsEnabled = history?.Undo.Count > 0;
        redoPart.IsEnabled = history?.Redo.Count > 0;
        clearPart.IsEnabled = fix.Active;
        partHint.Text = freePainting ? "自由重绘 · B 补选，E 擦除，[ ] 调大小。只改红区。" : cleaning ? "红色将清除 · Ctrl 点主角，Shift 点路人。B 补选，E 擦掉红区。" : $"{PartName(key)} · 绿色为选中区。B 补选，E 擦除，[ ] 调大小，Esc 完成。";
        if(reviewingHero==item) partHint.Text=$"绿色保留人物 {item.LocalPerson}，其余是背景。B 补选、E 擦除、Enter 确认。";
        fixPreview = r.SampleArea(key.Area, preview.Width, preview.Height, default, key.Owner)!;
        if (fix.Active && preview.Width == r.Width && preview.Height == r.Height) fixedHits[key] = fixPreview;
        PaintMaskOverlay(fixPreview, PreviewBounds);
        UpdateBrushCursor(Mouse.GetPosition(PreviewCanvas));
    }

    private void SaveFix(PartFix next, bool record = true)
    {
        if (!fixing || cleanupRequest != null || !CanEditProtection || Selected is not { Regions: { } r } item) return;
        var key = EditPart(item);
        var current = r.Fix(key);
        if (record && current == next) return;
        if (record)
        {
            if (!item.PartHistories.TryGetValue(key, out var history))
                item.PartHistories[key] = history = new();
            history.Undo.Push(current);
            history.Redo.Clear();
        }
        item.Regions = r.SetFix(key, next);
        partPreviews.Remove(key);
        fixedHits.Remove(key);
        if (!cleaning) MarkLocallyAdjusted(item);
        if (cleaning && next.Hero > 0 && item.LocalPerson != next.Hero)
        {
            item.LocalPerson = next.Hero;
            SyncPart(item);
        }
        else SyncFix(item);
        if (!cleaning) _ = RenderPreview(immediate: true);
    }

    private void StepFix(bool redo)
    {
        if (!CanEditProtection || Selected is not { Regions: { } r } item ||
            !item.PartHistories.TryGetValue(EditPart(item), out var h)) return;
        if (!(redo ? h.Redo : h.Undo).TryPop(out var next)) return;
        (redo ? h.Undo : h.Redo).Push(r.Fix(EditPart(item)));
        SaveFix(next, false);
    }

    private bool FixedHit(RegionMask r, PartKey key, int index)
    {
        if (!fixedHits.TryGetValue(key, out var mask))
            fixedHits[key] = mask = r.SampleArea(key.Area, r.Width, r.Height, default, key.Owner)!;
        return mask[index] >= 128;
    }

    private bool FixKey(Key key, ModifierKeys modifiers)
    {
        if (cleanupRequest != null)
        {
            if (key == Key.Escape) cleanupRequest.Cancel();
            return true;
        }
        if (modifiers == ModifierKeys.Control && key is Key.Z or Key.Y) StepFix(key == Key.Y);
        else if (modifiers != ModifierKeys.None) return false;
        else if (key == Key.Escape) EndFix();
        else if (key == Key.M) showFix.IsChecked = showFix.IsChecked != true;
        else if (key is Key.B or Key.E) BeginFix(key == Key.E);
        else if (key is Key.OemOpenBrackets or Key.OemCloseBrackets)
            postSliders["fixSize"].Value += key == Key.OemOpenBrackets ? -.5 : .5;
        else return false;
        return true;
    }
}
