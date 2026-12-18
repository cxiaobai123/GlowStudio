using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private IReadOnlyList<StylePreset>? personalStyles;

    private void BuildPresetButtons()
    {
        var smart = ActionButton("智能辉光", () => {
            var current=GetSettings();
            return ShowPreset(WithGlow(current,SmartStart(scene,current)));
        });
        smart.Style = (Style)FindResource("PrimaryButton");
        smart.ToolTip = "分析当前照片，只选择辉光模板和发光阈值。自动曝光请到色彩页。";
        CommonStyles.Children.Add(smart);
        foreach (var style in PresetLibrary.BuiltIn)
        {
            var button = new Button { Content = style.Name, Tag = style.Id, Margin = new Thickness(2), Padding = new Thickness(4, 5, 4, 5) };
            button.Click += Preset_Click;
            (style.Category == "Cos 场照" ? CosStyles : CommonStyles).Children.Add(button);
        }
    }

    private async void SavePreset_Click(object sender, RoutedEventArgs e) => await OpenStyleLibrary(save: true);
    private async void RecallPreset_Click(object sender, RoutedEventArgs e) => await OpenStyleLibrary(save: false);

    private async Task OpenStyleLibrary(bool save)
    {
        if (Selected is not { CanInclude: true } item || original == null || Busy || loading)
            return;
        var settings = GetSettings().WithoutPosition();
        var sample = draftPreview;
        var space = selectedDocument?.WorkingSpace ?? RgbSpace.Srgb;
        int version = previewLoadVersion;
        string? image = null;
        try
        {
            image = await Task.Run(() =>
            {
                var pixels = PhotoEffects.Render(sample.Pixels, sample.Width, sample.Height, settings, space: space);
                var bitmap = MakeBitmap(space.ForDisplay(pixels, sample.Width, sample.Height), sample.Width, sample.Height);
                double factor = Math.Min(1.0, 160.0 / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
                var thumb = new TransformedBitmap(bitmap, new ScaleTransform(factor, factor));
                var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
                encoder.Frames.Add(BitmapFrame.Create(thumb));
                using var stream = new MemoryStream();
                encoder.Save(stream);
                return Convert.ToBase64String(stream.ToArray());
            });
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        { GlowLog.Write("preset.thumbnail.make", error: ex); }
        if (version != previewLoadVersion || !IsLoaded || Busy)
            return;
        var draft = new StylePreset("", "", "个人", settings, image, item.FileName, SceneSignature.From(sample.Pixels, space));
        var dialog = new StyleLibraryWindow(draft, save) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is { } chosen)
            await ShowPreset(chosen.Settings);
        personalStyles = null;
        RefreshStyleSuggestion();
    }

    private void RefreshStyleSuggestion()
    {
        recommendedStyle = null;
        SuggestedStyle.Visibility = Visibility.Collapsed;
        if (Selected is not { CanInclude: true } || preview.Pixels == null) return;
        try
        {
            personalStyles ??= PresetLibrary.Current.Read();
            var signature = SceneSignature.From(preview.Pixels, selectedDocument?.WorkingSpace);
            recommendedStyle = personalStyles.Where(p => p.Scene.HasValue)
                .Select(p => (Preset: p, Distance: signature.Distance(p.Scene!.Value)))
                .Where(x => x.Distance <= .16)
                .OrderBy(x => x.Distance).FirstOrDefault().Preset;
            if (recommendedStyle is { } match)
            {
                SuggestedStyle.Content = "试用相似风格 · " + match.Name;
                SuggestedStyle.ToolTip = "根据亮暗、高光比例与色彩匹配你保存过的风格";
                SuggestedStyle.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { GlowLog.Write("preset.suggestion", error: ex); }
    }

    private async void SuggestedStyle_Click(object sender, RoutedEventArgs e)
    {
        if (recommendedStyle is { } style)
            await ShowPreset(style.Settings);
    }
}
