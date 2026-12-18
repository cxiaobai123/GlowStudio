using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private const int QuickTab = 7;
    private readonly StackPanel SimplePanel = new();
    private readonly Dictionary<string, Button> simpleLookButtons = new(), simpleComboButtons = new();
    private readonly Dictionary<string, Image> quickImages = new();
    private readonly List<Button> simpleFxButtons = new();
    private readonly CheckBox appendQuick = new() { Content = "叠加组合（仅本次；不勾选则替换）", IsChecked = false,
        ToolTip = "勾选后，本次点击的组合会叠加在当前特效后面；套用一次后自动取消勾选。不勾选时替换现有特效。", Margin = new Thickness(2,5,2,6) };
    private readonly ComboBox quickLayer = new() { Margin = new Thickness(2,4,2,6) };
    private readonly StackPanel quickDetails = new();
    private readonly CheckBox quickProtect = new() { Content = "本层避开人物", Margin = new Thickness(2,5,2,6) };
    private ComboBox quickOcclusion = null!;
    private GlideSlider simpleLight = null!, simpleFx = null!;
    private TextBlock simpleLightValue = null!, simpleFxValue = null!, simpleFxStatus = null!;
    private bool simpleReady, simpleSyncing;

    private void InitializeQuickTools()
    {
        var panel = SimplePanel;
        var accent = (Brush)FindResource("Accent");
        var muted = (Brush)FindResource("Muted");
        var headerStyle = (Style)FindResource("SectionHeader");
        var labelStyle = (Style)FindResource("ParameterLabel");

        TextBlock Note(string text, double top = 4)
        {
            var note = new TextBlock { Text = text, Foreground = muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, top, 2, 6) };
            panel.Children.Add(note);
            return note;
        }
        void Header(string text)
        {
            panel.Children.Add(new TextBlock { Text = text, Style = headerStyle, Margin = new Thickness(2, 12, 2, 4) });
        }
        Button Btn(string text, Func<Task> action, bool primary = false, string? tip = null)
        {
            var button = new Button
            {
                Content = text, Margin = new Thickness(2), Padding = new Thickness(8, 5, 8, 5), ToolTip = tip
            };
            if (primary) button.Style = (Style)FindResource("PrimaryButton");
            button.Click += async (_, _) =>
            {
                try { await action(); }
                catch (Exception ex) { StatusLabel.Text = ex.Message; }
            };
            return button;
        }
        WrapPanel Row(params UIElement[] elements)
        {
            var row = new WrapPanel();
            foreach (var element in elements) row.Children.Add(element);
            return row;
        }

        panel.Children.Add(Row(
            Btn("自动起调", ApplyQuickSmart, true, "根据照片亮暗推荐光感，保留其他分区。"),
            Btn("我的风格", () => OpenStyleLibrary(false)),
            Btn("保存风格", () => OpenStyleLibrary(true))));
        Header("光感风格");
        var looks = new WrapPanel();
        foreach (var preset in PresetLibrary.BuiltIn)
        {
            var id = preset.Id;
            var button = Btn(preset.Name, () => ApplyQuickGlow(id), tip: "套用这个内置光感，保留其他调整。");
            simpleLookButtons[id] = button;
            looks.Children.Add(button);
        }
        panel.Children.Add(looks);

        var lightHead = new DockPanel { Margin = new Thickness(2, 10, 2, 2) };
        simpleLightValue = new TextBlock { Foreground = accent, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(simpleLightValue, Dock.Right);
        lightHead.Children.Add(simpleLightValue);
        lightHead.Children.Add(new TextBlock { Text = "光晕亮度", Style = labelStyle, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(lightHead);
        var light = new GlideSlider
        {
            Minimum = 0, Maximum = 100, DefaultValue = StrengthSlider.DefaultValue ?? 48, Value = 48, TickFrequency = 1, SmallChange = 1, LargeChange = 5,
            IsSnapToTickEnabled = true, ToolTip = "双击圆点复位。半径和阈值在「辉光」页。"
        };
        AutomationProperties.SetName(light, "光晕亮度");
        simpleLight = light;
        light.GestureStarted += SettingGesture_Started;
        light.GestureCompleted += SettingGesture_Completed;
        light.ValueChanged += (_, _) =>
        {
            simpleLightValue.Text = $"{light.Value:0}%";
            if (simpleSyncing || Busy || loading) return;
            // A manual light change no longer equals any named preset.
            foreach (var pair in simpleLookButtons) Highlight(pair.Value, false);
            if (Math.Abs(StrengthSlider.Value - light.Value) > 0.0001) StrengthSlider.Value = light.Value;
        };
        panel.Children.Add(light);
        var restoreGlow = Btn("辉光已关闭 · 恢复强度", () =>
        {
            PresetAmountSlider.Value = (Selected?.LastGlowAmount ?? 1) * 100;
            return Task.CompletedTask;
        });
        void SyncLightSwitch()
        {
            bool muted = PresetAmountSlider.Value <= 0;
            restoreGlow.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
            light.IsEnabled = !muted;
        }
        PresetAmountSlider.ValueChanged += (_, _) => SyncLightSwitch();
        SyncLightSwitch();
        panel.Children.Add(restoreGlow);

        Header("场照特效");
        panel.Children.Add(Row(Btn("特效画廊", ShowSpaceGallery), Btn("＋ 叠加单层", () => ChooseFx(true))));
        panel.Children.Add(appendQuick);
        var combos = new UniformGrid { Columns = 3 };
        foreach (var set in CosStacks())
        {
            var name = set.Name;
            var image = new Image { Height = 58, Stretch = Stretch.UniformToFill, ClipToBounds = true };
            quickImages[name] = image;
            var tile = new StackPanel();
            tile.Children.Add(image);
            tile.Children.Add(new TextBlock { Text = name.Split('·')[0].Trim(), FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,3,0,0) });
            var button = Btn(name, () => ApplyQuickCombo(name), tip: name);
            AutomationProperties.SetName(button, name);
            button.Content = tile;
            button.Padding = new Thickness(3);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            simpleComboButtons[name] = button;
            combos.Children.Add(button);
        }
        panel.Children.Add(combos);
        simpleFxStatus = Note("点选组合，默认替换现有特效。");
        simpleFxStatus.Foreground = accent;
        var fxHead = new DockPanel { Margin = new Thickness(2, 8, 2, 2) };
        simpleFxValue = new TextBlock { Foreground = accent, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(simpleFxValue, Dock.Right);
        fxHead.Children.Add(simpleFxValue);
        fxHead.Children.Add(new TextBlock { Text = "特效强度", Style = labelStyle, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(fxHead);
        var fx = new GlideSlider
        {
            Minimum = 0, Maximum = 200, DefaultValue = 100, Value = 100, TickFrequency = 1, SmallChange = 1, LargeChange = 10,
            IsSnapToTickEnabled = true, ToolTip = "只调整空间特效的整体强弱；0% 暂时不显示，参数仍保留。"
        };
        AutomationProperties.SetName(fx, "氛围特效强度");
        simpleFx = fx;
        fx.GestureStarted += SettingGesture_Started;
        fx.GestureCompleted += SettingGesture_Completed;
        fx.ValueChanged += (_, _) =>
        {
            simpleFxValue.Text = $"{fx.Value:0}%";
            if (simpleSyncing || Busy || loading) return;
            if (sectionSliders.Count > 0 && Math.Abs(sectionSliders[0].Value - fx.Value) > 0.0001) sectionSliders[0].Value = fx.Value;
        };
        panel.Children.Add(fx);
        Button FxBtn(string text, Func<Task> action, string tip)
        {
            var button = Btn(text, action, tip: tip);
            simpleFxButtons.Add(button);
            return button;
        }
        panel.Children.Add(Row(
            FxBtn("轻", () => SetSimpleFxStrength(0.6), "保留当前特效，整体减弱。"),
            FxBtn("标准", () => SetSimpleFxStrength(1), "恢复这套特效的标准强度。"),
            FxBtn("强", () => SetSimpleFxStrength(1.35), "保留当前特效，整体加强。"),
            FxBtn("关闭", () => SetSimpleFxStrength(0), "暂时关闭空间特效，参数保留，点「标准」可恢复。")));
        panel.Children.Add(Row(
            FxBtn("换一组分布", ShuffleQuickFx, "保持当前特效和强度，只重新随机粒子位置。"),
            FxBtn("清除特效", ClearQuickFx, "移除当前空间特效层。")));

        panel.Children.Add(quickDetails);
        AddQuickSlider("fxFocus", "整组虚化");
        quickDetails.Children.Add(new TextBlock { Text = "0 清晰     ·     50 原设定     ·     100 柔焦", FontSize = 11, Foreground = muted, Margin = new Thickness(2,0,2,5) });
        quickDetails.Children.Add(quickLayer);
        quickLayer.SelectionChanged += async (_, _) =>
        {
            int slot = quickLayer.SelectedIndex;
            if (simpleSyncing || Busy || loading || slot < 0 || slot == fxSlot) return;
            await UseFx(ReadSpace().Layers(), slot);
        };
        AddQuickSlider("spaceAmount", "本层强度");
        AddQuickSlider("particleSize", "大小");
        AddQuickSlider("particleCount", "疏密");

        var occRow = new DockPanel { Margin = new Thickness(2,4,2,4), Tag = "occlusion" };
        occRow.Children.Add(new TextBlock { Text = "遮挡层次", Width = 62, VerticalAlignment = VerticalAlignment.Center });
        quickOcclusion = new ComboBox { Style = (Style)FindResource("PostSelect"),
            ItemsSource = new[] { "前景 · 可落在人物前面", "中景 · 自然穿插", "背景 · 中心人物遮挡" },
            ToolTip = "新增的三档遮挡；原来的‘本层景深’四档仍保留。" };
        AutomationProperties.SetName(quickOcclusion, "遮挡层次");
        quickOcclusion.SelectionChanged += async (_, _) =>
        {
            if (simpleSyncing || Busy || loading || quickOcclusion.SelectedIndex < 0) return;
            var scene = ReadSpace().Scene;
            var level = OcclusionFromIndex(quickOcclusion.SelectedIndex);
            if (scene.Occlusion != ParticleOcclusion.Legacy && scene.Occlusion == level) return;
            StatusLabel.Text = "正在调整遮挡层次…";
            await ChangeScene(scene with { Occlusion = level });
        };
        occRow.Children.Add(quickOcclusion);
        quickDetails.Children.Add(occRow);
        quickDetails.Children.Add(quickProtect);
        quickProtect.Click += async (_, _) =>
        {
            if (simpleSyncing || Busy || loading) return;
            var scene = ReadSpace().Scene;
            bool protect = quickProtect.IsChecked == true;
            await ChangeScene(scene with { Protect = protect, Occlusion=EffectiveOcclusion(scene) });
        };
        quickDetails.Children.Add(Row(
            Btn("本层蒙版", PaintFx),
            Btn("更多参数 →", () => { ((RadioButton)ToolTabs.Children[1]).IsChecked = true; return Task.CompletedTask; })));
        simpleReady = true;
        RestoreTool();
    }

    private void AddQuickSlider(string key, string label)
    {
        var target = postSliders[key];
        var row = new DockPanel { Margin = new Thickness(2,2,2,2), Tag = key };
        var value = new TextBlock { Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("Accent") };
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(new TextBlock { Text = label, Width = 62, VerticalAlignment = VerticalAlignment.Center });
        var slider = new GlideSlider { Minimum = target.Minimum, Maximum = target.Maximum, DefaultValue = target.DefaultValue,
            TickFrequency = target.TickFrequency, IsSnapToTickEnabled = true, SmallChange = target.SmallChange, LargeChange = target.LargeChange };
        AutomationProperties.SetName(slider, label);
        slider.GestureStarted += SettingGesture_Started;
        slider.GestureCompleted += SettingGesture_Completed;
        slider.SetBinding(GlideSlider.ValueProperty, new System.Windows.Data.Binding("Value")
            { Source = target, Mode = System.Windows.Data.BindingMode.TwoWay });
        value.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Value")
            { Source = target, StringFormat = key == "particleCount" ? "{0:0}" : "{0:0}%" });
        row.Children.Add(slider);
        quickDetails.Children.Add(row);
    }

    private void SyncSimplePanel()
    {
        if (!simpleReady || postTab != QuickTab || simpleSyncing) return;
        if (Selected is not { CanInclude: true } || original == null)
        {
            simpleFxStatus.Text = "先添加或拖入一张照片，再选择想要的感觉。";
            simpleFx.IsEnabled = false;
            foreach (var button in simpleFxButtons) button.IsEnabled = false;
            UpdateSimpleHighlights(null, null);
            return;
        }
        simpleSyncing = true;
        SpaceSettings space;
        SectionMix mix;
        BloomSettings current;
        try
        {
            simpleLight.Value = Math.Clamp(StrengthSlider.Value, 0, 100);
            space = ReadSpace();
            mix = ReadSectionMix();
            current = GetSettings();
            quickLayer.ItemsSource = fxRows.ItemsSource;
            quickLayer.SelectedIndex = fxSlot;
            quickDetails.Visibility = space.Layers().Any(x => x.Mode != SpaceEffect.None) ? Visibility.Visible : Visibility.Collapsed;
            bool particles = space.Mode >= SpaceEffect.Snow;
            foreach (var row in quickDetails.Children.OfType<DockPanel>())
                row.Visibility = particles || row.Tag as string is "spaceAmount" or "fxFocus" ? Visibility.Visible : Visibility.Collapsed;
            quickOcclusion.SelectedIndex = OcclusionIndex(EffectiveOcclusion(space.Scene));
            quickOcclusion.IsEnabled = particles;
            quickProtect.Visibility = particles ? Visibility.Visible : Visibility.Collapsed;
            quickProtect.IsChecked = space.Scene.Occlusion == ParticleOcclusion.Legacy ? space.Scene.HidePeople : space.Scene.Protect;
            quickProtect.IsEnabled = true;
            quickProtect.Content = "避开人物（全部）";
            simpleFx.Value = SectionMix.Level(mix.Space) * 100;
        }
        finally { simpleSyncing = false; }
        simpleLightValue.Text = $"{simpleLight.Value:0}%";
        simpleFxValue.Text = $"{simpleFx.Value:0}%";
        var names = space.Layers()
            .Where(layer => layer.Mode != SpaceEffect.None && layer.Amount > 0)
            .Select(layer => spaceMode.Items.Count > (int)layer.Mode ? spaceMode.Items[(int)layer.Mode]?.ToString() ?? "" : "")
            .Where(name => name.Length > 0).Distinct().ToList();
        simpleFx.IsEnabled = names.Count > 0;
        simpleFx.Opacity = names.Count > 0 ? 1 : 0.35;
        foreach (var button in simpleFxButtons) button.IsEnabled = names.Count > 0;
        string? activeLook = PresetLibrary.BuiltIn.FirstOrDefault(preset => MatchesGlow(current, preset.Settings))?.Id;
        string? activeCombo = CosStacks().FirstOrDefault(item => MatchesCombo(space, item.Stack))?.Name;
        string shownName = activeCombo ?? string.Join(" + ", names.Take(3)) + (names.Count > 3 ? " 等" : "");
        if (space.Layers().Any(x => x.Mode != SpaceEffect.None) && !space.Active)
            simpleFxStatus.Text = "所有层均隐藏或强度为零。可在下方调整本层，或到「特效」页显示图层。";
        else if (names.Count == 0) simpleFxStatus.Text = "当前没有氛围特效。先点一个组合，再调强弱。";
        else if (SectionMix.Level(mix.Space) <= 0) simpleFxStatus.Text = $"氛围特效已关闭（{shownName}）。点「标准」或调高强度恢复。";
        else simpleFxStatus.Text = $"已开启：{shownName}";
        UpdateSimpleHighlights(activeLook, activeCombo);
        StartQuickPreviews();
    }

    private static bool SameNumber(double left, double right) => Math.Abs(left - right) < 0.0005;

    private static bool MatchesGlow(BloomSettings current, BloomSettings preset)
    {
        double currentKnee = current.Knee < 0 ? current.Softness : current.Knee;
        double presetKnee = preset.Knee < 0 ? preset.Softness : preset.Knee;
        return SameNumber(current.Strength, preset.Strength) && SameNumber(current.RadiusPercent, preset.RadiusPercent) &&
            SameNumber(current.Threshold, preset.Threshold) && SameNumber(current.Softness, preset.Softness) &&
            SameNumber(current.Saturation, preset.Saturation) && SameNumber(current.HighlightProtection, preset.HighlightProtection) &&
            SameNumber(current.Streaks, preset.Streaks) && SameNumber(currentKnee, presetKnee) &&
            SameNumber(current.Warmth, preset.Warmth) && SameNumber(current.SourceCeiling, preset.SourceCeiling) &&
            current.LuminanceOnly == preset.LuminanceOnly && current.BlendMode == preset.BlendMode;
    }

    private static bool MatchesCombo(SpaceSettings current, SpaceSettings template)
    {
        var a = current.Layers();
        var b = template.Layers();
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Mode != b[i].Mode || a[i].Variant != b[i].Variant || a[i].Density != b[i].Density ||
                a[i].ParticleSize != b[i].ParticleSize || a[i].Scene.Plane != b[i].Scene.Plane ||
                a[i].Scene.Occlusion != b[i].Scene.Occlusion || a[i].Scene.Protect != b[i].Scene.Protect ||
                a[i].Scene.Blur != b[i].Scene.Blur) return false;
            if (!SameNumber(a[i].Amount, b[i].Amount) || !SameNumber(a[i].Range, b[i].Range) ||
                !SameNumber(a[i].Feather, b[i].Feather)) return false;
        }
        return true;
    }

    private void UpdateSimpleHighlights(string? lookId, string? comboName)
    {
        foreach (var pair in simpleLookButtons) Highlight(pair.Value, pair.Key == lookId);
        foreach (var pair in simpleComboButtons) Highlight(pair.Value, pair.Key == comboName);
    }

    private void Highlight(Button button, bool active)
    {
        if (active)
        {
            button.SetValue(Control.BorderBrushProperty, FindResource("Accent"));
            button.SetValue(Control.BorderThicknessProperty, new Thickness(1.5));
            button.SetValue(Control.FontWeightProperty, FontWeights.SemiBold);
        }
        else
        {
            button.ClearValue(Control.BorderBrushProperty);
            button.ClearValue(Control.BorderThicknessProperty);
            button.ClearValue(Control.FontWeightProperty);
        }
    }

    private async Task ApplyQuickGlow(string id)
    {
        if (Busy || loading || Selected is not { CanInclude: true } || original == null) return;
        var preset = PresetLibrary.BuiltIn.FirstOrDefault(p => p.Id == id);
        if (preset == null) return;
        StatusLabel.Text = $"正在套用光感：{preset.Name}…";
        await ShowPreset(WithGlow(GetSettings(), preset.Settings));
        StatusLabel.Text = $"已套用光感：{preset.Name}。可以继续调光晕亮度，或撤销。";
    }

    private async Task ApplyQuickSmart()
    {
        if (Busy || loading || Selected is not { CanInclude: true } || original == null) return;
        var current = GetSettings();
        StatusLabel.Text = "正在按当前照片自动起调…";
        await ShowPreset(WithGlow(current, SmartStart(scene, current)));
        StatusLabel.Text = "已按这张照片的亮暗和色彩自动起调光感，可继续微调或撤销。";
    }

    private async Task ApplyQuickCombo(string name)
    {
        if (Busy || loading || Selected is not { CanInclude: true } || original == null) return;
        var set = CosStacks().FirstOrDefault(item => item.Name == name);
        if (set == null) return;
        var current = GetSettings();
        StatusLabel.Text = $"正在套用氛围：{set.Name}…";
        bool append = appendQuick.IsChecked == true && current.Space.Layers().Any(x => x.Mode != SpaceEffect.None);
        var layers = append ? current.Space.Layers() : new List<SpaceSettings>();
        layers.AddRange(set.Stack.Layers());
        var mix = append && SectionMix.Level(current.Mix.Space) > 0 ? current.Mix : current.Mix with { Space = null };
        await ShowPreset(current with { Space = SpaceSettings.Pack(layers, layers.Count - 1), Mix = mix });
        // Stacking is deliberately one-shot: the next combo replaces unless the box is checked again.
        appendQuick.IsChecked = false;
        if (postTab == QuickTab) quickDetails.BringIntoView();
        StatusLabel.Text = (append ? $"已叠加氛围：{set.Name}。下次组合会单独替换。" : $"已套用氛围：{set.Name}。用「轻 / 标准 / 强」快速调强弱。");
    }

    private async Task SetSimpleFxStrength(double level)
    {
        if (Busy || loading || Selected is not { CanInclude: true } || original == null) return;
        var current = GetSettings();
        if (!current.Space.Active)
        {
            StatusLabel.Text = "先选一个氛围特效，再调强弱。";
            return;
        }
        StatusLabel.Text = level <= 0 ? "正在关闭氛围特效…" : "正在调整特效强度…";
        await ShowPreset(current with { Mix = current.Mix with { Space = level } });
        StatusLabel.Text = level <= 0 ? "氛围特效已关闭，参数仍保留；点「标准」可恢复。" : "氛围特效强度已调整。";
    }

    private async Task ShuffleQuickFx()
    {
        if (Busy || loading || Selected is not { CanInclude: true } || original == null) return;
        var current = GetSettings();
        var layers = current.Space.Layers();
        if (layers.All(layer => layer.Mode == SpaceEffect.None))
        {
            StatusLabel.Text = "先选一个氛围特效，再换分布。";
            return;
        }
        StatusLabel.Text = "正在换一组分布…";
        for (int i = 0; i < layers.Count; i++) layers[i] = layers[i] with { Pattern = (layers[i].Pattern + 137) % 1000 };
        await ShowPreset(current with { Space = SpaceSettings.Pack(layers, current.Space.Slot) });
        StatusLabel.Text = "已换一组分布，特效强度保持不变。";
    }

    private async Task ClearQuickFx()
    {
        if (Busy || loading || Selected is not { CanInclude: true } || original == null) return;
        var current = GetSettings();
        StatusLabel.Text = "正在清除氛围特效…";
        await ShowPreset(current with { Space = default, Mix = current.Mix with { Space = null, FxFocus = null } });
        StatusLabel.Text = "已清除氛围特效，可撤销。";
    }

}
