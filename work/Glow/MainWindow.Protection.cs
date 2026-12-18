using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private sealed class ActiveBrush(BatchItem item, MaskBrush brush, byte[] baseline)
    {
        internal BatchItem Item { get; } = item;
        internal PartKey? Target { get; init; }
        internal MaskBrush Brush { get; } = brush;
        internal byte[] Baseline { get; } = baseline;
        internal byte[] Pixels { get; } = (byte[])baseline.Clone();
        internal byte[] Coverage { get; } = new byte[baseline.Length];
        internal List<MaskPoint> Points { get; } = [];
    }

    private ActiveBrush? activeBrush;
    private byte[]? displayedProtection;
    private byte[]? overlayColors;
    private WriteableBitmap? overlayBitmap;
    private bool updatingProtectionControls;

    private bool CanEditProtection => !loading && !Busy && original != null && Selected is { CanInclude: true };
    private bool BrushIsActive => cleanupRequest == null && CanEditProtection && postTab == 4 && (fixing || ProtectionPanel.IsExpanded && MaskPan.IsChecked != true);
    private MaskBounds PreviewBounds => new(0, 0, preview.Width, preview.Height);

    private void InitializeProtectionControls()
    {
        MaskSize.DefaultValue = MaskSize.Value;
        MaskHardness.DefaultValue = MaskHardness.Value;
        MaskOpacity.DefaultValue = MaskOpacity.Value;
        MaskSize.ValueChanged += MaskBrush_Changed;
        MaskHardness.ValueChanged += MaskBrush_Changed;
        PreviewCanvas.MouseLeave += (_, _) => BrushCursor.Visibility = Visibility.Collapsed;
        UpdateProtectionControls();
    }

    private void ResetProtectionPreview()
    {
        if (activeBrush != null)
        {
            activeBrush = null;
            if (ImageViewport.IsMouseCaptured)
                ImageViewport.ReleaseMouseCapture();
        }
        displayedProtection = null;
        overlayColors = null;
        overlayBitmap = null;
        MaskOverlayImage.Source = null;
        BrushCursor.Visibility = Visibility.Collapsed;
        UpdateProtectionVisibility();
    }

    private void RefreshProtectionPreview()
    {
        displayedProtection = original == null ? null : MaskRaster.Render(Selected?.GetProtectionMask(), preview.Width, preview.Height);
        if (displayedProtection != null)
            PaintMaskOverlay(displayedProtection, PreviewBounds);
        else
            MaskOverlayImage.Source = null;

        updatingProtectionControls = true;
        MaskBlockEmission.IsChecked = Selected?.Protection.BlocksEmission == true;
        updatingProtectionControls = false;
        UpdateProtectionControls();
        UpdateProtectionVisibility();
    }

    private void UpdateProtectionControls()
    {
        var mask = Selected?.GetProtectionMask();
        Selected?.NotifyAdjustments();
        MaskIndicator.Visibility = mask != null ? Visibility.Visible : Visibility.Collapsed;
        MaskUndo.IsEnabled = Selected?.Protection.CanUndo == true;
        MaskRedo.IsEnabled = Selected?.Protection.CanRedo == true;
        MaskClear.IsEnabled = mask != null;
    }

    private void UpdateProtectionVisibility()
    {
        if (MaskOverlayImage == null || MaskOverlayToggle == null || ProtectionPanel == null)
            return;
        MaskOverlayImage.Visibility = original != null && MaskOverlayImage.Source != null &&
            postTab == 4 && (fixing ? CompareEffect.IsChecked == true && showFix.IsChecked == true : ProtectionPanel.IsExpanded && MaskOverlayToggle.IsChecked == true) && !holdingOriginal && CurrentInspection != Inspection.Mask &&
            Selected?.State != BatchState.Completed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MaskMode_Changed(object sender, RoutedEventArgs e)
    {
        UpdateProtectionVisibility();
        if (BrushCursor != null && MaskPan != null && ProtectionPanel != null)
            UpdateBrushCursor(Mouse.GetPosition(PreviewCanvas));
    }

    private void MaskBrush_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (BrushCursor != null && MaskHardness != null && MaskPan != null && ProtectionPanel != null)
            UpdateBrushCursor(Mouse.GetPosition(PreviewCanvas));
    }

    private void MaskEmission_Changed(object sender, RoutedEventArgs e)
    {
        if (updatingProtectionControls || QueueList == null || !CanEditProtection || Selected is not { } item)
            return;
        item.Protection.BlocksEmission = MaskBlockEmission.IsChecked == true;
        _ = RenderPreview(immediate: true);
    }

    private bool StartMaskAt(Point point)
    {
        if (!BrushIsActive || holdingOriginal || !IsOnPhoto(point) || !ImageViewport.CaptureMouse())
            return false;
        ImageViewport.Focus();
        BeginMaskStroke(ToMaskPoint(point));
        return true;
    }

    private void BeginMaskStroke(MaskPoint point)
    {
        if (Selected is not { } item)
            return;
        if (CompareOriginal.IsChecked == true || CompareSources.IsChecked == true || CompareGlow.IsChecked == true)
            CompareEffect.IsChecked = true;
        if (fixing)
        {
            if (fixPreview == null) return;
            CompareEffect.IsChecked = true;
            activeBrush = new ActiveBrush(item, new MaskBrush(V("fixSize"), V("fixHard") / 100, 1, subtracting),
                fixPreview) { Target = EditPart(item) };
            ExtendMaskStroke(point);
            return;
        }
        var brush = new MaskBrush(MaskSize.Value, MaskHardness.Value / 100, MaskOpacity.Value / 100, MaskErase.IsChecked == true);
        var baseline = displayedProtection ?? new byte[checked(preview.Width * preview.Height)];
        activeBrush = new ActiveBrush(item, brush, baseline);
        if (MaskOverlayImage.Source == null)
            PaintMaskOverlay(baseline, PreviewBounds);
        ExtendMaskStroke(point);
    }

    private void ExtendMaskStroke(MaskPoint point)
    {
        if (activeBrush is not { } stroke)
            return;
        var start = stroke.Points.Count == 0 ? point : stroke.Points[^1];
        if (stroke.Points.Count != 0 && start == point)
            return;
        stroke.Points.Add(point);
        var bounds = MaskRaster.Stamp(stroke.Coverage, preview.Width, preview.Height, stroke.Brush, start, point);
        MaskRaster.Blend(stroke.Pixels, stroke.Baseline, stroke.Coverage, preview.Width, bounds, stroke.Brush);
        if (stroke.Target is { } key)
            stroke.Item.Regions?.ClipOthers(stroke.Pixels, key, preview.Width, preview.Height, bounds);
        PaintMaskOverlay(stroke.Pixels, bounds);
    }

    private void FinishMaskStroke(bool commit)
    {
        if (activeBrush is not { } stroke)
            return;
        activeBrush = null;
        if (stroke.Target is { } key)
        {
            if (commit && fixing && Selected == stroke.Item && key == EditPart(stroke.Item) &&
                stroke.Item.Regions is { } region && !stroke.Pixels.AsSpan().SequenceEqual(stroke.Baseline))
            {
                var fix = region.Fix(key);
                var edit = new MaskEdit(MaskChange.Stroke, new MaskStroke(stroke.Brush, stroke.Points.ToArray()));
                if(!fix.Active) fix=fix with {Grow=preferences.Grow,Feather=preferences.Feather};
                SaveFix(fix with { Strokes = [.. fix.Strokes, edit] });
            }
            else if (fixing && fixPreview != null) PaintMaskOverlay(fixPreview, PreviewBounds);
            return;
        }
        if (commit && Selected == stroke.Item && !stroke.Pixels.AsSpan().SequenceEqual(stroke.Baseline))
        {
            stroke.Item.Protection.Add(new MaskEdit(MaskChange.Stroke, new MaskStroke(stroke.Brush, stroke.Points.ToArray())));
            displayedProtection = stroke.Pixels;
            UpdateProtectionControls();
            _ = RenderPreview(immediate: true);
        }
        else if (displayedProtection != null)
            PaintMaskOverlay(displayedProtection, PreviewBounds);
        else
            MaskOverlayImage.Source = null;
        UpdateProtectionVisibility();
    }

    private void PaintMaskOverlay(byte[] mask, MaskBounds bounds)
    {
        if (bounds.Empty)
            return;
        int width = preview.Width;
        if (overlayBitmap == null)
        {
            overlayBitmap = new WriteableBitmap(width, preview.Height, 96, 96, PixelFormats.Bgra32, null);
            overlayColors = new byte[checked(mask.Length * 4)];
            bounds = PreviewBounds;
        }
        byte[] colors = overlayColors!;
        var selectedRegion=Selected?.Regions;
        var protectId=cleaning && !freePainting ? selectedRegion?.Fix(RegionMask.CleanupKey).Hero??0:0;
        int tint=cleaning?0:fixing || preferences.Overlay==0?3:preferences.Overlay;
        for (int y = bounds.Top; y < bounds.Bottom; y++)
        {
            int index = y * width + bounds.Left;
            int end = index + bounds.Width;
            for (; index < end; index++)
            {
                int offset = index * 4;
                colors[offset] = (byte)(tint==1?240:tint==2?45:116);
                colors[offset + 1] = (byte)(tint==0?61:210);
                colors[offset + 2] = (byte)(tint==3?35:tint==1?32:245);
                colors[offset + 3] = (byte)(mask[index] * 164 / 255);
                if(cleaning && (displayedProtection?[index]==255 || (protectId>0 && selectedRegion?.Owners is {} owners &&
                    owners[(int)((y+.5)*selectedRegion.Height/preview.Height)*selectedRegion.Width+(int)((index%width+.5)*selectedRegion.Width/width)]==protectId && mask[index]==0)))
                {colors[offset]=115;colors[offset+1]=220;colors[offset+2]=30;colors[offset+3]=94;}
            }
        }
        if(cleaning && bounds==PreviewBounds && rebuildScene.IsChecked==true && refineScene.IsChecked==true &&
            cleanEngine.SelectedIndex!=1 && SelectedSize(cleanSize)>=3) MarkContext(colors,mask,width,preview.Height);
        overlayBitmap.WritePixels(new Int32Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height), colors,
            width * 4, (bounds.Top * width + bounds.Left) * 4);
        MaskOverlayImage.Source = overlayBitmap;
        UpdateProtectionVisibility();
    }

    private bool IsOnPhoto(Point point) => point.X >= 0 && point.Y >= 0 &&
        point.X < PreviewCanvas.ActualWidth && point.Y < PreviewCanvas.ActualHeight;

    private MaskPoint ToMaskPoint(Point point) => new(
        Math.Clamp(point.X / PreviewCanvas.ActualWidth, -0.4, 1.4),
        Math.Clamp(point.Y / PreviewCanvas.ActualHeight, -0.4, 1.4));

    private void UpdateBrushCursor(Point point)
    {
        bool visible = BrushIsActive && !holdingOriginal && IsOnPhoto(point);
        BrushCursor.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
            return;
        double size = activeBrush?.Brush.DiameterPercent ?? (fixing ? V("fixSize") : MaskSize.Value);
        double diameter = Math.Max(3, size * Math.Min(PreviewCanvas.ActualWidth, PreviewCanvas.ActualHeight) / 100);
        double hardness = activeBrush?.Brush.Hardness ?? (fixing ? V("fixHard") : MaskHardness.Value) / 100;
        BrushInnerCursor.Visibility = hardness is > 0.12 and < 0.92 && diameter > 16 ? Visibility.Visible : Visibility.Collapsed;
        BrushInnerCursor.Width = BrushInnerCursor.Height = diameter * hardness;
        BrushCursor.Width = BrushCursor.Height = diameter;
        Canvas.SetLeft(BrushCursor, point.X - diameter / 2);
        Canvas.SetTop(BrushCursor, point.Y - diameter / 2);
    }

    private void MaskUndo_Click(object sender, RoutedEventArgs e) => StepMaskHistory(redo: false);
    private void MaskRedo_Click(object sender, RoutedEventArgs e) => StepMaskHistory(redo: true);
    private void MaskInvert_Click(object sender, RoutedEventArgs e) => EditMask(MaskChange.Invert);
    private void MaskClear_Click(object sender, RoutedEventArgs e) => EditMask(MaskChange.Clear);

    private void EditMask(MaskChange change)
    {
        if (!CanEditProtection || activeBrush != null || Selected is not { } item)
            return;
        item.Protection.Add(new MaskEdit(change));
        RefreshProtectionPreview();
        _ = RenderPreview(immediate: true);
    }

    private void StepMaskHistory(bool redo)
    {
        if (!CanEditProtection || activeBrush != null || Selected is not { } item)
            return;
        if (redo ? item.Protection.Redo() : item.Protection.Undo())
        {
            RefreshProtectionPreview();
            _ = RenderPreview(immediate: true);
        }
    }

    private bool HandleMaskKey(Key key, ModifierKeys modifiers)
    {
        if (!CanEditProtection)
            return false;
        if (activeBrush != null)
        {
            if (key == Key.Escape)
            {
                FinishMaskStroke(commit: false);
                ImageViewport.ReleaseMouseCapture();
            }
            return true;
        }
        if (fixing) return FixKey(key, modifiers);
        if (BrushIsActive && modifiers == ModifierKeys.Control && key is Key.Z or Key.Y)
        {
            StepMaskHistory(key == Key.Y);
            return true;
        }
        if (modifiers != ModifierKeys.None)
            return false;
        switch (key)
        {
            case Key.B:
            case Key.E:
                OpenHandMask();
                (key == Key.B ? MaskPaint : MaskErase).IsChecked = true;
                return true;
            case Key.Escape when ProtectionPanel.IsExpanded:
                ProtectionPanel.IsExpanded = false;
                return true;
            case Key.M when ProtectionPanel.IsExpanded:
                MaskOverlayToggle.IsChecked = MaskOverlayToggle.IsChecked != true;
                return true;
            case Key.OemOpenBrackets or Key.OemCloseBrackets when BrushIsActive:
                MaskSize.Value += key == Key.OemOpenBrackets ? -MaskSize.LargeChange : MaskSize.LargeChange;
                return true;
            default:
                return false;
        }
    }

    private void OpenHandMask()
    {
        ((RadioButton)ToolTabs.Children[4]).IsChecked = true;
        ProtectionPanel.IsExpanded = true;
    }
}
