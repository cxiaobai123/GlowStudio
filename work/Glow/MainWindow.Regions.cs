using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private CancellationTokenSource? regionRequest;
    private CheckBox showRegionMask = null!;
    private CheckBox protectFace = null!;
    private ComboBox overlayArea = null!, glowArea = null!;
    private TextBlock regionStatus = null!;
    private bool updatingRegions;
    private int regionClickMode;
    private bool ShowRegionMask => postTab == 4 && showRegionMask.IsChecked == true;
    private GlowArea OverlayArea => (GlowArea)(overlayArea.SelectedIndex + 1);

    private StackPanel CreateRegionTools()
    {
        var panel = new StackPanel();
        var actions = new UniformGrid { Columns = 2 };
        actions.Children.Add(ActionButton("识别人物", () => RunRegionMask(false, reset: true)));
        actions.Children.Add(ActionButton("精修发丝", () => RunRegionMask(true)));
        actions.Children.Add(ActionButton("点选补回", () => SelectCorrection(1)));
        actions.Children.Add(ActionButton("点选排除", () => SelectCorrection(-1)));
        panel.Children.Add(ActionButton("API 人物蒙版 · 免装 ComfyUI",()=>RunRegionMask(false,reset:true,online:true)));
        CreateParts(panel);
        panel.Children.Add(actions);
        var faces = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 4) };
        facePick = new CheckBox { Content = "AI 拖选脸部", Padding = new Thickness(6), ToolTip = "移到脸上或拖框选择。Shift 加选，Alt 减选，Esc 退出。" };
        facePick.Checked += async (_, _) =>
        {
            StopParts();
            ProtectionPanel.IsExpanded = false;
            regionClickMode = 0;
            CompareEffect.IsChecked = true;
            PreviewCanvas.Cursor = System.Windows.Input.Cursors.Cross;
            await PrepareFaces(false);
        };
        facePick.Unchecked += (_, _) => EndFacePick();
        PreviewCanvas.MouseLeave += (_, _) => FaceHover.Children.Clear();
        faces.Children.Add(facePick);
        faces.Children.Add(ActionButton("保护全部脸部", async () =>
        {
            facePick.IsChecked = false;
            await PrepareFaces(true);
        }));
        panel.Children.Add(faces);
        var editFace = new UniformGrid { Columns = 2 };
        undoFace = ActionButton("还原上次选脸", () => ChangeFace(true));
        clearFace = ActionButton("清除脸部选区", () => ChangeFace(false));
        editFace.Children.Add(undoFace);
        editFace.Children.Add(clearFace);
        panel.Children.Add(editFace);
        var progress = new ProgressBar { Height = 2, Margin = new Thickness(2, 2, 2, 6),
            Foreground = (System.Windows.Media.Brush)FindResource("Accent"), Visibility = Visibility.Collapsed };
        maskProgress = progress;
        panel.Children.Add(progress);
        ProtectionPanel.Expanded += (_, _) => { EndFix(); facePick.IsChecked = false; HidePart(); };
        showRegionMask = new CheckBox { Content = "显示选区叠层", Margin = new Thickness(0, 6, 0, 2) };
        showRegionMask.Checked += async (_, _) => { EndFix(); await RenderPreview(); };
        showRegionMask.Unchecked += async (_, _) => await RenderPreview();
        panel.Children.Add(showRegionMask);
        regionStatus = new TextBlock { Text = "拖选脸部时会自动识别人物。", TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 6, 2, 6), Foreground = (System.Windows.Media.Brush)FindResource("Accent") };
        panel.Children.Add(regionStatus);
        overlayArea = Choice(panel, "叠层显示", ["人物", "背景", "脸部", "头发", "衣服"]);
        overlayArea.SelectionChanged += async (_, _) =>
        {
            if (settingLocal) return;
            if (!ShowRegionMask) showRegionMask.IsChecked = true;
            else await RenderPreview();
        };
        glowArea = Choice(panel, "原有辉光作用范围", ["全图", "仅人物", "仅背景", "仅脸部", "仅头发", "仅衣服"]);
        glowArea.SelectionChanged += (_, _) => SetGlowArea();
        protectFace = new CheckBox { Content = "保护脸部，避免脸上起光晕", Margin = new Thickness(0, 6, 0, 2) };
        protectFace.Checked += (_, _) => SetGlowArea();
        protectFace.Unchecked += (_, _) => SetGlowArea();
        panel.Children.Add(protectFace);
        var faceColor = SliderRow(panel, "faceColor", "保留脸部原色", 0, 100, 0, unit: "%", recordSettings: false);
        faceColor.SetBinding(RangeBase.ValueProperty, new Binding(nameof(GlideSlider.Value))
            { Source = postSliders["keepFace"], Mode = BindingMode.TwoWay });
        faceColor.ValueChanged += ShowAdjustedPhoto;
        var scopedStrength = SliderRow(panel, "scopedStrength", "辉光强度", 0, 100, 48, unit: "%", recordSettings: false);
        scopedStrength.SetBinding(RangeBase.ValueProperty, new Binding(nameof(GlideSlider.Value))
            { Source = StrengthSlider, Mode = BindingMode.TwoWay });
        var scopedRadius = SliderRow(MaskRegionDetails, "scopedRadius", "辉光范围（短边 %）", .2, 10, 2.2, .1, recordSettings: false);
        scopedRadius.SetBinding(RangeBase.ValueProperty, new Binding(nameof(GlideSlider.Value))
            { Source = RadiusSlider, Mode = BindingMode.TwoWay });
        scopedStrength.ValueChanged += ShowAdjustedPhoto;
        scopedRadius.ValueChanged += ShowAdjustedPhoto;
        AddRegionSlider(panel, "personEv", "人物曝光 EV", -3, 3, .1);
        AddRegionSlider(panel, "backgroundEv", "背景曝光 EV", -3, 3, .1);
        AddRegionSlider(MaskRegionDetails, "personSat", "人物饱和度", -100, 100, 1);
        AddRegionSlider(MaskRegionDetails, "backgroundSat", "背景饱和度", -100, 100, 1);
        return panel;

        void ShowAdjustedPhoto(object sender, RoutedPropertyChangedEventArgs<double> args)
        {
            if (postTab == 4 && !settingPreset && !updatingRegions && !loading)
                showRegionMask.IsChecked = false;
        }

        void AddRegionSlider(Panel section, string key, string label, double min, double max, double step)
        {
            var slider = SliderRow(section, key, label, min, max, 0, step, recordSettings: false);
            slider.ValueChanged += (_, _) =>
            {
                if (updatingRegions || Selected is not { Regions: { } region } item || loading || Busy) return;
                item.Regions = region with
                {
                    Person = new RegionTone(V("personEv"), V("personSat") / 100),
                    Background = new RegionTone(V("backgroundEv"), V("backgroundSat") / 100)
                };
                MarkLocallyAdjusted(item);
                if (showRegionMask.IsChecked == true) showRegionMask.IsChecked = false;
                if (draggingSetting) draftPending = true;
                else _ = RenderPreview();
            };
        }
    }

    private void UpdateRegionControls(BatchItem item)
    {
        HidePart();
        partPreviews.Clear();
        fixedHits.Clear();
        SyncPart(item);
        updatingRegions = true;
        var region = item.Regions;
        glowArea.IsEnabled = region != null;
        if (glowArea.ItemContainerGenerator.ContainerFromIndex(3) is ComboBoxItem faceOption)
            faceOption.IsEnabled = region?.Face != null;
        glowArea.SelectedIndex = (int)(region?.GlowTarget ?? GlowArea.Whole);
        protectFace.IsChecked = region?.ProtectFace == true;
        protectFace.IsEnabled = region?.Face != null && region.GlowTarget != GlowArea.Face;
        Put("personEv", region?.Person.Exposure ?? 0);
        Put("personSat", (region?.Person.Saturation ?? 0) * 100);
        Put("backgroundEv", region?.Background.Exposure ?? 0);
        Put("backgroundSat", (region?.Background.Saturation ?? 0) * 100);
        foreach (string key in new[] { "personEv", "personSat", "backgroundEv", "backgroundSat" })
            postSliders[key].IsEnabled = region != null;
        postSliders["faceColor"].IsEnabled = region?.Face != null;
        undoFace.IsEnabled = region != null && item.PreviousFace.HasValue;
        clearFace.IsEnabled = region?.Face != null;
        regionStatus.Text = region == null ? "拖选脸部时会自动识别人物。" : region.Face != null ? "已选脸部，可分别保护原色和辉光。" : "人物和背景已分开。";
        updatingRegions = false;
    }

    private void SetGlowArea()
    {
        if (updatingRegions || loading || Busy || Selected is not { Regions: { } region } item) return;
        var area = (GlowArea)glowArea.SelectedIndex;
        if (area != GlowArea.Whole && !partButtons[area].IsEnabled)
        {
            glowArea.SelectedIndex = (int)region.GlowTarget;
            regionStatus.Text = "请先识别对应的选区。";
            return;
        }
        item.Regions = region with { GlowTarget = area, ProtectFace = protectFace.IsChecked == true };
        protectFace.IsEnabled = region.Face != null && area != GlowArea.Face;
        MarkLocallyAdjusted(item);
        if (showRegionMask.IsChecked == true) showRegionMask.IsChecked = false;
        else _ = RenderPreview();
    }

    private void MarkLocallyAdjusted(BatchItem item)
    {
        adjustments.Edited = true;
        ForgetSeriesItem(item);
        item.NotifyAdjustments();
    }

    private Task SelectCorrection(int mode)
    {
        if (Selected?.Regions == null || regionRequest != null)
        {
            regionStatus.Text = regionRequest != null ? "正在识别，请稍候。" : "先识别人物，再点击补回或排除。";
            return Task.CompletedTask;
        }
        EndFix();
        regionClickMode = mode;
        HidePart();
        facePick.IsChecked = false;
        overlayArea.SelectedIndex = 0;
        showRegionMask.IsChecked = true;
        ProtectionPanel.IsExpanded = false;
        regionStatus.Text = mode > 0 ? "点击图中漏选的人物区域。" : "点击图中误选的背景区域。";
        return Task.CompletedTask;
    }

    private bool CorrectRegion(Point point)
    {
        if (regionClickMode == 0 || Selected is not { } item || !PreviewCanvas.IsMouseOver || loading || Busy)
            return false;
        if (item.RegionCorrections.Count >= 32)
        {
            regionStatus.Text = "点选已达 32 个。可重新识别后继续纠错。";
            regionClickMode = 0;
            return true;
        }
        var position = ToMaskPoint(point);
        double[] correction = [position.X, position.Y, regionClickMode > 0 ? 1 : 0];
        regionClickMode = 0;
        _ = RunRegionMask(true, correction: correction);
        return true;
    }

    private async Task RunRegionMask(bool refine, bool reset = false, double[]? correction = null,bool online=false)
    {
        if (Selected is not { CanInclude: true } item || original == null || Busy || loading || regionRequest != null) return;
        if(online && (partRequest!=null||cleaning||fixing)){regionStatus.Text="请等待当前识别结束或先完成画笔修正。";return;}
        var cloud=online?FalDialog(this,"API 人物蒙版 · BiRefNet","发送一张当前照片的预览副本，识别整体人物前景。结果会更新人物和背景选区。"):null;
        if(online&&(cloud==null||Selected!=item||regionRequest!=null))return;
        facePick.IsChecked = false;
        using var request = new CancellationTokenSource();
        regionRequest = request;
        MaskBusy(true);
        var points = reset ? new List<double[]>() : item.RegionCorrections.ToList();
        if (correction != null) points.Add(correction);
        regionStatus.Text = online?"正在获取云端人物蒙版…":"本地 ComfyUI 正在处理…";
        try
        {
            var image=original;
            var w=item.Regions?.Width??image.PixelWidth;
            var h=item.Regions?.Height??image.PixelHeight;
            var result = cloud==null?await ComfyMasks.Run(image,refine,points,request.Token):
                await Task.Run(()=>cloud.Portrait(image,w,h,request.Token),request.Token);
            if (request.IsCancellationRequested || Selected != item || Busy || !item.CanInclude) return;
            var prior = item.Regions;
            item.Regions = prior == null ? result : prior with { Coverage = result.Coverage,PendingPeople=false };
            if(online){
                if(item.Regions.People==0 || !PartParser.Available && item.Regions.People==1){
                    var owners=Array.ConvertAll(result.Coverage,v=>(byte)(v>0?1:0));
                    item.Regions=item.Regions with {Parsed=true,People=1,Owners=owners,Interior=null};
                    item.LocalPerson=1;
                }
                item.LocalArea=GlowArea.Person;
                overlayArea.SelectedIndex=0;
                item.CompositeDraft.Subject=0;
                MarkLocallyAdjusted(item);
            }
            item.RegionCorrections.Clear();
            item.RegionCorrections.AddRange(points);
            UpdateRegionControls(item);
            item.NotifyAdjustments();
            if (online || prior == null) showRegionMask.IsChecked = true;
            await RenderPreview(immediate: true);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (Selected != item) return;
            GlowLog.Write("comfy.mask.failed", error: ex);
            regionStatus.Text = ex is TimeoutException or InvalidDataException
                ? "蒙版未更新。" + ex.Message
                : online?"API 蒙版未更新，请检查服务商记录。":"蒙版未更新。请确认本地 ComfyUI 已启动，再重试。";
        }
        finally { regionRequest = null; MaskBusy(false); }
    }

    private ProgressBar maskProgress = null!;
    private void MaskBusy(bool active)
    {
        maskProgress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        maskProgress.IsIndeterminate = active;
    }
}
