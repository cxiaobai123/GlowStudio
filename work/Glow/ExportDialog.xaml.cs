using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace CaptureOneGlow;

internal enum ExportFormat
{
    Tiff,
    Png,
    Jpeg,
    WebP
}

// Quality is 1–100 for JPEG/WebP or 0–9 PNG compression. TIFF is always lossless.
// Lossless selects ZIP compression for TIFF and lossless encoding for WebP.
internal sealed record ExportOptions(string Folder, string Name, ExportFormat Format, int Quality,
    bool SixteenBit, int LongEdge, bool PreserveProfile, bool Lossless)
{
    internal string Extension => GetExtension(Format);

    internal static string GetExtension(ExportFormat format) => format switch
    {
        ExportFormat.Tiff => ".tif",
        ExportFormat.Png => ".png",
        ExportFormat.Jpeg => ".jpg",
        ExportFormat.WebP => ".webp",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };
}

internal sealed partial class ExportDialog : Window
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    private readonly bool batch;
    private ExportFormat format = ExportFormat.Tiff;

    internal ExportDialog(string initialFolder, string initialStem, bool batch)
    {
        this.batch = batch;
        InitializeComponent();
        PngLevel.DefaultValue = PngLevel.Value;
        var prefs=StudioSettings.Load();
        new[]{TiffChoice,PngChoice,JpegChoice,WebpChoice}[prefs.ExportKind].IsChecked=true;
        (prefs.Deep?SixteenChoice:EightChoice).IsChecked=true;
        (prefs.Embed?PreserveSource:SrgbChoice).IsChecked=true;
        profileChosen=true;
        QualitySlider.Value=prefs.Quality;
        QualityValue.Text=prefs.Quality.ToString();
        QualitySlider.DefaultValue = QualitySlider.Value;
        PngLevel.ValueChanged += Number_Changed;
        QualitySlider.ValueChanged += Number_Changed;
        Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 16));
        FolderBox.Text = initialFolder;
        NameBox.Text = initialStem;
        if (batch)
        {
            Heading.Text = "批量导出";
            NameLabel.Content = "文件名后缀";
            AutomationProperties.SetName(NameBox, "文件名后缀");
        }
        UpdateFormat();
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    internal ExportOptions? Options { get; private set; }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择导出位置" };
        string currentFolder = FolderBox.Text.Trim();
        if (Directory.Exists(currentFolder))
            picker.InitialDirectory = currentFolder;
        if (picker.ShowDialog(this) == true)
            FolderBox.Text = picker.FolderName;
    }

    private void Format_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out ExportFormat value))
        {
            format = value;
            if (WebpLossless is not null)
                UpdateFormat();
        }
    }

    private bool profileChosen;
    private void Profile_Click(object sender, RoutedEventArgs e) => profileChosen = true;

    private void UpdateFormat()
    {
        bool tiff = format == ExportFormat.Tiff;
        if (!profileChosen)
            (tiff ? PreserveSource : SrgbChoice).IsChecked = true;
        bool png = format == ExportFormat.Png;
        bool webp = format == ExportFormat.WebP;
        DepthPanel.Visibility = tiff || png ? Visibility.Visible : Visibility.Collapsed;
        TiffZip.Visibility = tiff ? Visibility.Visible : Visibility.Collapsed;
        PngPanel.Visibility = png ? Visibility.Visible : Visibility.Collapsed;
        QualityPanel.Visibility = tiff || png ? Visibility.Collapsed : Visibility.Visible;
        WebpLossless.Visibility = webp ? Visibility.Visible : Visibility.Collapsed;
        QualitySlider.IsEnabled = !webp || WebpLossless.IsChecked != true;
        ExtensionLabel.Text = ExportOptions.GetExtension(format);
        UpdateNameExample();
    }

    private void Number_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ReferenceEquals(sender, PngLevel) && PngLevelValue is not null)
            PngLevelValue.Text = $"{e.NewValue:0} / 9";
        else if (ReferenceEquals(sender, QualitySlider) && QualityValue is not null)
            QualityValue.Text = $"{e.NewValue:0}";
    }

    private void WebpMode_Changed(object sender, RoutedEventArgs e)
    {
        if (QualitySlider is not null)
            QualitySlider.IsEnabled = WebpLossless.IsChecked != true;
    }

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        if (NameExample is not null)
            UpdateNameExample();
        if (ErrorText is not null)
            ErrorText.Text = "";
    }

    private void UpdateNameExample()
    {
        string extension = ExportOptions.GetExtension(format);
        if (!TryGetExportName(NameBox.Text, out string name))
        {
            NameExample.Text = $"当前格式使用 {extension}。请去掉文件名里的扩展名，或切换格式。";
            return;
        }
        NameExample.Text = batch ? $"每张图沿用原文件名，例如 照片{name}{extension}" : $"导出文件 {name}{extension}";
    }

    private bool TryGetExportName(string input, out string name)
    {
        name = input;
        if (batch)
            return true;

        string? extension = Path.GetExtension(input)?.ToLowerInvariant();
        ExportFormat? typedFormat = extension switch
        {
            ".tif" or ".tiff" => ExportFormat.Tiff,
            ".jpg" or ".jpeg" => ExportFormat.Jpeg,
            ".png" => ExportFormat.Png,
            ".webp" => ExportFormat.WebP,
            _ => null
        };
        if (!typedFormat.HasValue)
            return true;
        if (typedFormat != format)
            return false;
        name = input[..^extension!.Length];
        return true;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        string folder = FolderBox.Text.Trim();
        try
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                ShowError("请选择文件夹，或输入完整的文件夹路径。", FolderBox);
                return;
            }
            folder = Path.GetFullPath(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            ShowError("这个文件夹路径无效，请重新选择。", FolderBox);
            return;
        }
        if (File.Exists(folder))
        {
            ShowError("保存位置需要是文件夹。", FolderBox);
            return;
        }

        if (!TryGetExportName(NameBox.Text, out string name))
        {
            ShowError($"文件名的扩展名与 {ExportOptions.GetExtension(format)} 格式不同。", NameBox);
            return;
        }
        if ((!batch && string.IsNullOrWhiteSpace(name)) || !name.Equals(name.Trim(), StringComparison.Ordinal)
            || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            ShowError(batch ? "请输入可用的文件名后缀。" : "请输入可用的文件名，不含扩展名。", NameBox);
            return;
        }
        if (!batch && ReservedNames.Contains(name.Split('.', 2)[0].TrimEnd()))
        {
            ShowError("该名称由 Windows 保留，请换一个文件名。", NameBox);
            return;
        }

        int longEdge = 0;
        if (LimitEdge.IsChecked == true && (!int.TryParse(LongEdgeBox.Text.Trim(), NumberStyles.None,
            CultureInfo.InvariantCulture, out longEdge) || longEdge <= 0))
        {
            ShowError("请输入有效的长边像素数，例如 3000。", LongEdgeBox);
            return;
        }

        int quality = format == ExportFormat.Png ? (int)PngLevel.Value : (int)QualitySlider.Value;
        bool sixteenBit = format is ExportFormat.Tiff or ExportFormat.Png && SixteenChoice.IsChecked == true;
        bool lossless = format switch
        {
            ExportFormat.Tiff => TiffZip.IsChecked == true,
            ExportFormat.Png => true,
            ExportFormat.WebP => WebpLossless.IsChecked == true,
            _ => false
        };
        Options = new ExportOptions(folder, name, format, quality, sixteenBit, longEdge, PreserveSource.IsChecked == true, lossless);
        DialogResult = true;
    }

    private void ShowError(string message, Control control)
    {
        ErrorText.Text = message;
        control.Focus();
    }
}
