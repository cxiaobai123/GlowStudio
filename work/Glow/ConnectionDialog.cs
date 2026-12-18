using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace CaptureOneGlow;

internal sealed class ConnectionDialog : Window
{
    private static readonly Brush ForegroundBrush = Brush("#E2EAF1");
    private static readonly Brush Muted = Brush("#AEC0CD");
    private static readonly Brush Accent = Brush("#88DFCF");
    private readonly TextBox inbox = new();
    private readonly TextBox output = new();
    private readonly CheckBox automatic = new() { Content = "启用收到 TIFF 后自动导出", Foreground = ForegroundBrush };
    private readonly CheckBox useCurrent = new() { Content = "以当前辉光参数作为自动预设", Foreground = ForegroundBrush };
    private readonly TextBlock status = new() { Foreground = Brush("#F0BD6A"), TextWrapping = TextWrapping.Wrap };
    private readonly CaptureOneConnection oldSettings;
    private readonly BloomSettings currentSettings;

    internal ConnectionDialog(CaptureOneConnection settings, BloomSettings pending)
    {
        oldSettings = settings;
        currentSettings = pending;
        Title = "Capture One 接入";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 680;
        Height = Math.Min(705, Math.Max(520, SystemParameters.WorkArea.Height - 28));
        MinWidth = 600;
        MinHeight = 480;
        Background = Brush("#14191F");
        Foreground = ForegroundBrush;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        UseLayoutRounding = true;

        var root = new DockPanel { Margin = new Thickness(20) };
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        var cancel = MakeButton("关闭", () => DialogResult = false);
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        var save = MakeButton("保存接入设置", Save, primary: true);
        save.IsDefault = true;
        save.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(save);
        footer.Children.Add(buttons);
        footer.Children.Add(status);
        root.Children.Add(footer);

        var body = new StackPanel();
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body });
        body.Children.Add(Text("Capture One 接入", 25, ForegroundBrush, important: true));
        body.Children.Add(Card("快捷送图 · 先看效果",
            "首次在 Capture One 用「图像 → 编辑方式 → 其他」选择本程序，格式选 TIFF。需要批量时开启「编辑所有已选变体」。\n"
            + "在「编辑键盘快捷键 → 自定义快捷键」为这个编辑器设一个键。以后在 Capture One 按这个键送图，在辉光工作台按 Enter 写回。", manual: true));

        var autoCard = Card("自动配方 · 一次设置，以后直接导出",
            "在 Capture One 新建 TIFF 导出配方，位置选下方收图文件夹。仅勾选此配方后，按 Ctrl+D 沿用上次设置。辉光工作台打开时会自动收图。"
            + "若希望 Capture One 同时启动本工具，可在配方「打开方式」选择本程序。", manual: false);
        body.Children.Add(autoCard);
        var autoFields = (StackPanel)autoCard.Child;
        automatic.IsChecked = settings.AutoProcess;
        automatic.Margin = new Thickness(0, 10, 0, 10);
        useCurrent.IsChecked = !settings.AutoProcess;
        useCurrent.Margin = new Thickness(0, 10, 0, 2);
        inbox.Text = settings.InboxFolder ?? "";
        output.Text = settings.OutputFolder ?? "";
        autoFields.Children.Add(automatic);
        autoFields.Children.Add(FolderRow("收图文件夹", inbox));
        autoFields.Children.Add(FolderRow("成品文件夹", output));
        autoFields.Children.Add(useCurrent);
        autoFields.Children.Add(Text("自动配方使用可复用参数。单图蒙版和空间路径须在工作台里逐图绘制。", 11, Muted));
        Content = root;
    }

    internal CaptureOneConnection? Settings { get; private set; }

    private Border Card(string title, string description, bool manual)
    {
        var list = new StackPanel();
        list.Children.Add(Text(title, 15, ForegroundBrush, important: true));
        var copy = Text(description, 12, Muted);
        copy.Margin = new Thickness(0, 9, 0, 0);
        list.Children.Add(copy);
        if (manual)
        {
            var button = MakeButton("复制本程序路径", () => CopyPath(Environment.ProcessPath));
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 10, 0, 0);
            list.Children.Add(button);
        }
        return new Border
        {
            Child = list, Background = Brush("#1C252E"), BorderBrush = Brush("#3B4B57"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(14),
            Margin = new Thickness(0, 13, 0, 0)
        };
    }

    private FrameworkElement FolderRow(string label, TextBox box)
    {
        var line = new DockPanel { Margin = new Thickness(0, 3, 0, 6) };
        var caption = Text(label, 12, ForegroundBrush);
        caption.Width = 84;
        caption.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(caption);
        var picker = MakeButton("选择…", () =>
        {
            var dialog = new OpenFolderDialog { Title = label, InitialDirectory = Directory.Exists(box.Text) ? box.Text : null };
            if (dialog.ShowDialog(this) == true)
                box.Text = dialog.FolderName;
        });
        picker.Margin = new Thickness(5, 0, 0, 0);
        DockPanel.SetDock(picker, Dock.Right);
        line.Children.Add(picker);
        var copy = MakeButton("复制", () => CopyPath(box.Text));
        copy.Margin = new Thickness(5, 0, 0, 0);
        DockPanel.SetDock(copy, Dock.Right);
        line.Children.Add(copy);
        box.Background = Brush("#131B22");
        box.BorderBrush = Brush("#465864");
        box.Foreground = ForegroundBrush;
        box.CaretBrush = ForegroundBrush;
        box.Padding = new Thickness(6, 4, 6, 4);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        line.Children.Add(box);
        return line;
    }

    private void CopyPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            status.Text = "请先选择文件夹。";
            return;
        }
        try { Clipboard.SetText(path); status.Text = "路径已复制。"; }
        catch (ExternalException) { status.Text = "暂时无法访问剪贴板，请重试。"; }
    }

    private void Save()
    {
        try
        {
            var settings = new CaptureOneConnection(inbox.Text.Trim(), output.Text.Trim(), automatic.IsChecked == true,
                useCurrent.IsChecked == true ? currentSettings : oldSettings.AutoSettings);
            Settings = settings.Save();
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            status.Text = ex.Message;
        }
    }

    private static Button MakeButton(string label, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = label, Padding = new Thickness(10, 6, 10, 6),
            Background = primary ? Accent : Brush("#2B3945"),
            Foreground = primary ? Brush("#102824") : ForegroundBrush, BorderBrush = Brush("#536873")
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Text(string value, double size, Brush foreground, bool important = false) => new()
    {
        Text = value, FontSize = size, Foreground = foreground, TextWrapping = TextWrapping.Wrap,
        FontWeight = important ? FontWeights.SemiBold : FontWeights.Normal
    };

    private static SolidColorBrush Brush(string s) => new((Color)ColorConverter.ConvertFromString(s));
}
