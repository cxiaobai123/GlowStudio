using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private async void CheckCopy_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选一份输入 TIFF 和一份导出的副本，可按住 Ctrl 同时选两份",
            Filter = "TIFF 图片|*.tif;*.tiff", Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var paths = dialog.FileNames;
        if (paths.Length == 1)
        {
            dialog.Title = "再选择另一份 TIFF";
            dialog.Multiselect = false;
            dialog.FileName = "";
            if (dialog.ShowDialog(this) != true) return;
            paths = [paths[0], dialog.FileName];
        }
        if (paths.Length != 2 || BatchQueue.PathComparer.Equals(paths[0], paths[1]))
        {
            MessageBox.Show(this, "请选两份不同的 TIFF 文件。", "核对 TIFF 副本");
            return;
        }
        CheckCopyButton.IsEnabled = false;
        CheckCopyButton.Content = "正在核对…";
        try
        {
            string result = await Task.Run(() => TiffDocument.CompareCopies(paths[0], paths[1]));
            if (IsLoaded) MessageBox.Show(this, result, "核对 TIFF 副本");
        }
        catch (Exception ex)
        {
            if (IsLoaded) MessageBox.Show(this, ex.Message, "无法核对 TIFF");
        }
        finally
        {
            CheckCopyButton.Content = "核对 TIFF 副本";
            CheckCopyButton.IsEnabled = true;
        }
    }

    private SceneStats scene;
    private readonly CheckBox gamutWarning = new()
    {
        Content = "sRGB 超色域预警 · 洋红", Margin = new Thickness(0, 3, 0, 3),
        ToolTip = "洋红表示这些颜色转为 sRGB 时可能丢失层次。标记不会写进照片。"
    };
    private readonly TextBlock colorHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 5, 2, 8) };
    private readonly CheckBox showClipping = new()
    {
        Content = "亮暗预警 · 红亮蓝暗", Margin = new Thickness(0, 8, 0, 3),
        ToolTip = "红色代表至少一个通道接近最大值，蓝色代表至少一个通道接近零。只在预览显示。"
    };

    private StackPanel CreateColorTools()
    {
        var panel = new StackPanel();
        var balance = ActionButton("自动明暗", async () =>
        {
            var settings = GetSettings();
            await ShowPreset(settings with { Color = scene.Balance(settings.Color) });
        });
        balance.ToolTip = "根据原图重新估算曝光、压高光和提阴影。可以撤销。";
        panel.Children.Add(balance);
        colorHint.Foreground = (Brush)FindResource("Muted");
        panel.Children.Add(colorHint);
        SliderRow(panel, "colorEv", "曝光 EV", -3, 3, 0, .01, "调整整张照片的亮度。");
        SliderRow(panel, "highlights", "压高光", 0, 100, 0, tip: "压低舞台灯和亮衣服的亮度，原图纯白处无法恢复纹理。");
        SliderRow(panel, "vibrance", "自然饱和度", -100, 100, 0, tip: "优先调节颜色偏淡的部分。");
        async void ToggleWarning(object sender, RoutedEventArgs args)
        {
            if (sender == showClipping) gamutWarning.IsChecked = false;
            else showClipping.IsChecked = false;
            if (CompareEffect.IsChecked != true) CompareEffect.IsChecked = true;
            else await RenderPreview(immediate: true);
        }
        showClipping.Click += ToggleWarning;
        gamutWarning.Click += ToggleWarning;
        panel.Children.Add(showClipping);
        panel.Children.Add(gamutWarning);
        var details = AddMoreOptions(panel);
        SliderRow(details, "shadows", "阴影", -100, 100, 0, tip: "往右提亮假发和暗部衣料。");
        SliderRow(details, "colorContrast", "对比度", -100, 100, 0);
        SliderRow(details, "temperature", "冷暖", -100, 100, 0, tip: "向左偏冷，向右偏暖。");
        SliderRow(details, "colorTint", "色调", -100, 100, 0, tip: "向左偏绿，向右偏洋红。");
        SliderRow(details, "colorSaturation", "整体饱和度", -100, 100, 0);
        SliderRow(details, "keepFace", "保留脸部原色", 0, 100, 0, unit: "%",
            tip: "先在蒙版页识别人脸。100% 时脸部跳过色彩页调整，手绘保护也能局部保留原色。");
        return panel;
    }

    private ColorGrade ReadColor() => new(V("colorEv"), V("highlights") / 100, V("vibrance") / 100,
        V("shadows") / 100, V("colorContrast") / 100, V("temperature") / 100, V("colorTint") / 100,
        V("colorSaturation") / 100, V("keepFace") / 100);

    private void SetColorControls(ColorGrade grade)
    {
        Put("colorEv", grade.Exposure);
        Put("highlights", grade.Highlights * 100);
        Put("vibrance", grade.Vibrance * 100);
        Put("shadows", grade.Shadows * 100);
        Put("colorContrast", grade.Contrast * 100);
        Put("temperature", grade.Warmth * 100);
        Put("colorTint", grade.Tint * 100);
        Put("colorSaturation", grade.Saturation * 100);
        Put("keepFace", grade.FaceProtection * 100);
    }

    private static BloomSettings WithGlow(BloomSettings current, BloomSettings glow) => glow with
    {
        Space = current.Space, Lens = current.Lens, Portrait = current.Portrait, Color = current.Color,Mix=current.Mix
    };

    private static StylePreset SuggestGlow(SceneStats stats) =>
        PresetLibrary.BuiltIn.First(style => style.Id == stats.StyleId);

    private static BloomSettings SmartStart(SceneStats stats, BloomSettings settings)
    {
        var glow = SuggestGlow(stats).Settings;
        double threshold = Math.Clamp(Math.Min(glow.Threshold, stats.Bright - .1), .32, .9);
        return WithGlow(settings, glow) with
        {
            Threshold = Math.Round(threshold, 2),
            Color = stats.Balance(settings.Color)
        };
    }

    private void UpdateSceneHint(BatchItem item)
    {
        var space = selectedDocument?.WorkingSpace;
        scene = item.State == BatchState.Completed ? SceneStats.Measure(preview.Pixels, space) :
            item.InputScene ??= SceneStats.Measure(preview.Pixels, space);
        string tip = scene.StyleId switch
        {
            "StageSpot" => "彩灯较多，先看灯边有没有泛白。",
            "NightBlue" => "画面偏暗，先看假发和衣料纹理。",
            "ConventionFlash" => "亮部较多，先检查脸部高光。",
            _ => "先看肤色，再调光晕范围。"
        };
        SceneHint.Text = $"智能辉光建议「{SuggestGlow(scene).Name}」。{tip}";
        colorHint.Text = tip;
    }

    private void UpdateColorHint(float nearWhite, BatchItem item)
    {
        string summary = float.IsNaN(nearWhite) ? "切到「效果」查看亮部变化。" :
            $"接近过曝的像素（估算） · {scene.NearWhite:P1} → {nearWhite:P1}";
        string protection = item.Regions?.Face != null ? "已识别人脸，可在更多选项保留脸部原色。" :
            V("keepFace") > 0 ? "请在「蒙版」识别人脸，脸部原色保护才会生效。" : "红色预警过多时，试着提高「压高光」。";
        colorHint.Text = summary + "\n" + (gamutWarning.IsChecked == true
            ? "洋红处超出 sRGB 范围。保留源 ICC 可避免转换造成的损失。" : protection);
    }
}
