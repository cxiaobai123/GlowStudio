using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private static readonly string[] PartNames = ["全图", "人物", "背景", "脸部", "头发", "衣服"];
    private readonly Dictionary<GlowArea, RadioButton> partButtons = [];
    private readonly Dictionary<PartKey, BitmapSource> partPreviews = [];
    private readonly CheckBox autoParts = new() { Content = "AI 悬停选区", IsChecked = true };
    private readonly TextBlock partHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2,6,2,8) };
    private readonly StackPanel localPanel = new();
    private CancellationTokenSource? partRequest;
    private bool settingLocal;
    private bool localGestureSaved;
    private Button backPart = null!;
    private PartKey hovered;
    private ComboBox personChoice = null!;
    private bool changingPerson;
    private static string PersonName(int id) => id == 0 ? "全员" : $"人物 {id}";
    private static string PartName(PartKey key) => key.Area == GlowArea.Freehand ? "自由重绘" : key.Area == GlowArea.Cleanup ? "清场" : key.Area == GlowArea.Background ? "背景" :
        PersonName(key.Owner) + (key.Area == GlowArea.Person ? "" : " · " + PartNames[(int)key.Area]);
    private void PartsShortcut_Click(object sender, RoutedEventArgs args)
    {
        ((RadioButton)ToolTabs.Children[4]).IsChecked = true;
        autoParts.IsChecked = true;
        CompareEffect.IsChecked = true;
    }
    private bool PickingParts => !fixing && postTab == 4 && autoParts.IsChecked == true && facePick.IsChecked != true &&
        !ProtectionPanel.IsExpanded && regionClickMode == 0 && !loading && !Busy && !holdingOriginal &&
        Selected is { CanInclude: true } && CompareEffect.IsChecked == true;

    private void CreateParts(Panel panel)
    {
        var bar = new DockPanel();
        var reset = ActionButton("复位本区", () =>
        {
            if (Selected is { Regions: { } r } item)
            {
                item.PreviousLook[item.CurrentPart] = r.Look(item.CurrentPart);
                item.Regions = r.SetLook(item.CurrentPart, LocalLook.Neutral);
                SyncPart(item);
                MarkLocallyAdjusted(item);
            }
            return RenderPreview(immediate: true);
        });
        DockPanel.SetDock(reset, Dock.Right);
        bar.Children.Add(reset);
        backPart = ActionButton("还原本区", () =>
        {
            if (Selected is { Regions: { } r } item && item.PreviousLook.TryGetValue(item.CurrentPart, out var previous))
            {
                item.PreviousLook[item.CurrentPart] = r.Look(item.CurrentPart);
                item.Regions = r.SetLook(item.CurrentPart, previous);
                SyncPart(item);
                MarkLocallyAdjusted(item);
            }
            return RenderPreview(immediate: true);
        });
        DockPanel.SetDock(backPart, Dock.Right);
        bar.Children.Add(backPart);
        bar.Children.Add(autoParts);
        panel.Children.Add(bar);
        partHint.Foreground = (Brush)FindResource("Accent");
        panel.Children.Add(partHint);
        confirmHero=ActionButton("确认主角",ConfirmHero);
        confirmHero.Visibility=Visibility.Collapsed;
        panel.Children.Add(confirmHero);
        personChoice = Choice(panel, "当前人物 · 从左到右编号", []);
        personChoice.SelectionChanged += (_, _) =>
        {
            if (changingPerson || personChoice.SelectedIndex < 0 || Selected is not { } selected) return;
            if (cleaning)
            {
                _ = ChangeHero(selected, personChoice.SelectedIndex + 1);
                return;
            }
            selected.LocalPerson = personChoice.SelectedIndex + 1;
            if (selected.LocalArea == GlowArea.Background) selected.LocalArea = GlowArea.Person;
            SyncPart(selected);
            ChoosePart(selected.LocalArea);
        };
        var choices = new UniformGrid { Columns = 5, Margin = new Thickness(0,0,0,4) };
        foreach (var area in new[] { GlowArea.Person, GlowArea.Hair, GlowArea.Clothes, GlowArea.Face, GlowArea.Background })
        {
            var button = new RadioButton { Content = PartNames[(int)area], GroupName = "LocalParts",
                Style = (Style)FindResource("ViewTab"), Padding = new Thickness(1,6,1,6) };
            button.Click += (_, _) => ChoosePart(area);
            choices.Children.Add(button);
            partButtons[area] = button;
        }
        panel.Children.Add(choices);
        CreateCleanup(panel);
        CreateFixTools(panel);
        panel.Children.Add(localPanel);
        Add(localPanel, "partGlow", "本区辉光", 0, 100, 0);
        Add(localPanel, "partRadius", "光晕范围 %", .2, 10, 2.2, .1);
        Add(localPanel, "partEv", "曝光 EV", -3, 3, 0, .05);
        Add(localPanel, "partSat", "饱和度", -100, 100, 0);
        Add(localPanel, "partWarm", "冷暖", -100, 100, 0);
        var details = AddMoreOptions(localPanel);
        Add(details, "partTint", "色调", -100, 100, 0);
        Add(details, "partHigh", "高光保护", 0, 100, 0);
        Add(details, "partThreshold", "发光阈值", 0, 100, 48);
        localPanel.Children.Add(ActionButton("全图辉光归零 · 保留各区", () =>
        {
            StrengthSlider.Value = 0;
            showRegionMask.IsChecked = false;
            return Task.CompletedTask;
        }));
        panel.Children.Add(new TextBlock { Text = "精修与全图辉光", Style = (Style)FindResource("SectionHeader"),
            Margin = new Thickness(0,16,0,8) });
        autoParts.Checked += async (_, _) =>
        {
            facePick.IsChecked = false;
            ProtectionPanel.IsExpanded = false;
            regionClickMode = 0;
            CompareEffect.IsChecked = true;
            await PrepareParts();
        };
        autoParts.Unchecked += (_, _) => StopParts();
        PreviewCanvas.MouseLeave += (_, _) => HidePart();

        void Add(Panel parent, string key, string title, double min, double max, double initial, double step = 1)
        {
            var slider = SliderRow(parent, key, title, min, max, initial, step, recordSettings: false);
            slider.GestureStarted += (_, _) => localGestureSaved = false;
            slider.GestureCompleted += (_, _) => localGestureSaved = false;
            slider.ValueChanged += (_, _) =>
            {
                if (settingLocal || settingPreset || Busy || loading || Selected is not { Regions: { } r } item) return;
                if (!localGestureSaved)
                {
                    item.PreviousLook[item.CurrentPart] = r.Look(item.CurrentPart);
                    backPart.IsEnabled = true;
                    localGestureSaved = draggingSetting;
                }
                var color = new ColorGrade(V("partEv"), V("partHigh") / 100, 0, 0, 0, V("partWarm") / 100,
                    V("partTint") / 100, V("partSat") / 100, 0);
                item.Regions = r.SetLook(item.CurrentPart, new LocalLook(V("partGlow") / 100, V("partRadius"),
                    V("partThreshold") / 100, color));
                partButtons[item.LocalArea].Content = PartNames[(int)item.LocalArea] +
                    (item.Regions.Look(item.CurrentPart).Active ? " •" : "");
                MarkLocallyAdjusted(item);
                showRegionMask.IsChecked = false;
                CompareEffect.IsChecked = true;
                if (draggingSetting) draftPending = true;
                else _ = RenderPreview();
            };
        }
    }

    private void SyncPart(BatchItem item)
    {
        var r = item.Regions;
        int count = r?.People ?? 0;
        item.LocalPerson = count > 0 ? Math.Clamp(item.LocalPerson, 1, count) : 0;
        changingPerson = true;
        try
        {
            if (personChoice.Items.Count != count)
                personChoice.ItemsSource = Enumerable.Range(1, count).Select(PersonName).ToArray();
            personChoice.SelectedIndex = item.LocalPerson - 1;
            personChoice.IsEnabled = count > 0;
        }
        finally { changingPerson = false; }
        foreach (var (key, button) in partButtons)
        {
            button.IsEnabled = count > 0 || (key switch {
                GlowArea.Face => Has(r?.ParsedFaces ?? r?.Face), GlowArea.Hair => Has(r?.Hair),
                GlowArea.Clothes => Has(r?.Clothes), _ => r != null });
            button.Content = PartNames[(int)key] + (r?.Look(item.Part(key)).Active == true ? " •" : "");
        }
        if (r is { Parsed: true, People: 0 })
        {
            foreach (var entry in partButtons) entry.Value.IsEnabled = entry.Key == GlowArea.Background;
            item.LocalArea = GlowArea.Background;
        }
        if (!partButtons[item.LocalArea].IsEnabled) item.LocalArea = GlowArea.Person;
        backPart.IsEnabled = item.PreviousLook.ContainsKey(item.CurrentPart);
        partButtons[item.LocalArea].IsChecked = true;
        localPanel.IsEnabled = r != null;
        var look = r?.Look(item.CurrentPart) ?? LocalLook.Neutral;
        settingLocal = true;
        try
        {
            Put("partGlow", look.Glow * 100);
            Put("partRadius", look.Radius);
            Put("partThreshold", look.Threshold * 100);
            Put("partEv", look.Color.Exposure);
            Put("partSat", look.Color.Saturation * 100);
            Put("partWarm", look.Color.Warmth * 100);
            Put("partTint", look.Color.Tint * 100);
            Put("partHigh", look.Color.Highlights * 100);
        }
        finally { settingLocal = false; }
        partHint.Text = r == null ? "开启 AI 悬停选区，或在下方识别人物。" :
            r.Parsed && count == 0 ? "未分清人物。已暂停人物点选，避免同时改到多个人。" :
            $"正在调整{PartName(item.CurrentPart)} · Ctrl 点整个人，Esc 暂停悬停。";
        SyncFix(item);

        bool Has(RegionMask? part)
        {
            if (part == null) return false;
            if (r?.Owners is not { } ids) return true;
            for (int i = 0; i < ids.Length; i++)
                if (ids[i] == item.LocalPerson && part.Coverage[i] >= 128) return true;
            return false;
        }
    }

    private void ChoosePart(GlowArea area)
    {
        if (cleaning || reviewingHero!=null && area!=GlowArea.Person) EndFix();
        if (Selected is not { Regions: { } } item || !partButtons[area].IsEnabled) return;
        item.LocalArea = area;
        HidePart();
        SyncPart(item);
        CompareEffect.IsChecked = true;
        settingLocal = true;
        try { overlayArea.SelectedIndex = (int)area - 1; }
        finally { settingLocal = false; }
        showRegionMask.IsChecked = false;
    }

    private async Task PrepareParts()
    {
        if ((postTab != 6 && (postTab != 4 || autoParts.IsChecked != true)) || loading || Busy || original is not { } source ||
            Selected is not { CanInclude: true } item || partRequest != null) return;
        if(!PartParser.Available){
            item.Regions??=new RegionMask(new byte[source.PixelWidth*source.PixelHeight],source.PixelWidth,source.PixelHeight,default,default){PendingPeople=true};
            SyncPart(item);
            if(item.Regions.PendingPeople)partHint.Text="点「API 人物蒙版」识别主体，也可以直接手绘。";
            return;
        }
        if (item.Regions?.Parsed == true) { SyncPart(item); return; }
        using var request = new CancellationTokenSource();
        partRequest = request;
        partHint.Text = "正在逐人识别服装和发丝，多人合照需要更长时间…";
        localPanel.IsEnabled = false;
        try
        {
            var parsed = await PartParser.Parse(source, request.Token);
            if (request.IsCancellationRequested || Selected != item || Busy || !item.CanInclude) return;
            var current = item.Regions ?? parsed;
            if (current.People == 0 && item.LocalPerson == 0) item.LocalPerson = parsed.CentralPerson();
            if(current.PendingPeople) current=current with {Coverage=parsed.Coverage,Width=parsed.Width,Height=parsed.Height,
                Interior=parsed.Interior,PendingPeople=false};
            item.Regions = current with { Parsed = true, Hair = parsed.Hair, Clothes = parsed.Clothes,
                Owners = parsed.Owners, People = parsed.People, ParsedFaces = parsed.Face,
                Face = current.Face ?? (item.PreviousFace == null ? parsed.Face : null) };
            UpdateRegionControls(item);
            if (PickingParts) HoverPart(Mouse.GetPosition(PreviewCanvas));
            await RenderPreview(immediate: true);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            GlowLog.Write("parts.failed", error: ex);
            if (Selected == item) partHint.Text = "本机分区失败，可重新勾选重试。下方仍可用 ComfyUI 识别。";
        }
        finally
        {
            if (partRequest == request)
            {
                partRequest = null;
                localPanel.IsEnabled = Selected?.Regions != null;
            }
        }
    }

    private void StopParts()
    {
        EndFix();
        fixedHits.Clear();
        partRequest?.Cancel();
        partRequest = null;
        localPanel.IsEnabled = Selected?.Regions != null;
        HidePart();
        partPreviews.Clear();
    }

    private void HidePart()
    {
        hovered = default;
        PartHover.Source = null;
        PartLabel.Visibility = Visibility.Collapsed;
    }

    private GlowArea HitPart(Point p, out int owner)
    {
        owner = 0;
        if (!PickingParts || Selected?.Regions is not { Parsed: true } r || !IsOnPhoto(p)) return GlowArea.Whole;
        int x = Math.Clamp((int)(p.X * r.Width / PreviewCanvas.ActualWidth), 0, r.Width - 1);
        int y = Math.Clamp((int)(p.Y * r.Height / PreviewCanvas.ActualHeight), 0, r.Height - 1);
        return HitRegion(r,x,y,out owner);
    }

    private GlowArea HitRegion(RegionMask r,int x,int y,out int owner)
    {
        owner=0;
        int i = y * r.Width + x;
        bool wholePerson = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        foreach (var key in r.Fixes.Keys.Reverse())
        {
            if (wholePerson || key.Area < GlowArea.Face || key.Area >= GlowArea.Cleanup) continue;
            if (!FixedHit(r, key, i)) continue;
            owner = key.Owner;
            return key.Area;
        }
        owner = r.Owners?[i] ?? 0;
        if (!wholePerson && owner != 0 && r.Coverage[i] >= 128)
        {
            if ((r.ParsedFaces ?? r.Face)?.Coverage[i] >= 128 && !r.Fixes.ContainsKey(new(owner, GlowArea.Face))) return GlowArea.Face;
            if (r.Hair?.Coverage[i] >= 128 && !r.Fixes.ContainsKey(new(owner, GlowArea.Hair))) return GlowArea.Hair;
            if (r.Clothes?.Coverage[i] >= 128 && !r.Fixes.ContainsKey(new(owner, GlowArea.Clothes))) return GlowArea.Clothes;
        }
        foreach (var key in r.Fixes.Keys)
            if (key.Area == GlowArea.Person && FixedHit(r, key, i))
            {
                owner = key.Owner;
                return key.Area;
            }
        if (r.Coverage[i] < 128)
        {
            owner = 0;
            var background = new PartKey(0, GlowArea.Background);
            return !r.Fixes.ContainsKey(background) || FixedHit(r, background, i) ? GlowArea.Background : GlowArea.Whole;
        }
        return owner == 0 || r.Fixes.ContainsKey(new(owner, GlowArea.Person)) ? GlowArea.Whole : GlowArea.Person;
    }

    private bool ClickPart(Point p)
    {
        var area = HitPart(p, out int owner);
        if (area == GlowArea.Whole)
        {
            if (!PickingParts || !IsOnPhoto(p) || Selected?.Regions?.Parsed != true) return false;
            partHint.Text = "这里的人物归属不清，未切换。请点选靠内的位置或用上方人物列表。";
            return true;
        }
        if (owner > 0 && Selected is { } item && item.LocalPerson != owner)
        {
            item.LocalPerson = owner;
            SyncPart(item);
        }
        ChoosePart(area);
        ToolScroll.ScrollToTop();
        return true;
    }

    private void HoverPart(Point p)
    {
        var area = HitPart(p, out int owner);
        if (area == GlowArea.Whole || Selected?.Regions is not { } r) { HidePart(); return; }
        var key = new PartKey(owner, area);
        if (key != hovered)
        {
            if (!partPreviews.TryGetValue(key, out var tint))
            {
                var alpha = r.SampleArea(area, r.Width, r.Height, default, owner)!;
                var palette = new BitmapPalette(Enumerable.Range(0, 256)
                    .Select(i => Color.FromArgb((byte)(i * .43), 80, 239, 200)).ToList());
                tint = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Indexed8, palette, alpha, r.Width);
                tint.Freeze();
                if (partPreviews.Count >= 6) partPreviews.Remove(partPreviews.Keys.First());
                partPreviews[key] = tint;
            }
            PartHover.Source = tint;
            hovered = key;
            PartLabel.Text = PartName(key) + " · 点击调整";
            PartLabel.Visibility = Visibility.Visible;
        }
        Canvas.SetLeft(PartLabel, Math.Clamp(p.X + 14, 0, Math.Max(0, PreviewCanvas.ActualWidth - 175)));
        Canvas.SetTop(PartLabel, Math.Max(0, p.Y - 36));
    }
}
