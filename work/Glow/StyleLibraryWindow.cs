using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CaptureOneGlow;

internal sealed class StyleLibraryWindow : Window
{
    private readonly PresetLibrary library = PresetLibrary.Current;
    private readonly ListBox list = new() { DisplayMemberPath = "Name", MinHeight = 210 };
    private readonly TextBox name = new() { MaxLength = 64 };
    private readonly TextBox category = new() { MaxLength = 40, Text = "个人" };
    private readonly Image thumbnail = new() { Height = 110, Stretch = Stretch.Uniform };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock example = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StylePreset draft;
    private readonly Button rename;
    private readonly Button remove;
    private readonly Button apply;

    internal StyleLibraryWindow(StylePreset draft, bool save)
    {
        this.draft = draft;
        Title = "辉光风格库";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        Width = 640;
        Background = new SolidColorBrush(Color.FromRgb(27, 34, 42));
        Foreground = Brushes.WhiteSmoke;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        var root = new StackPanel { Margin = new Thickness(16) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(list);
        var detail = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        Grid.SetColumn(detail, 1);
        grid.Children.Add(detail);
        detail.Children.Add(thumbnail);
        detail.Children.Add(example);
        detail.Children.Add(new TextBlock { Text = "名称", Margin = new Thickness(0, 8, 0, 3) });
        detail.Children.Add(name);
        detail.Children.Add(new TextBlock { Text = "分类", Margin = new Thickness(0, 8, 0, 3) });
        detail.Children.Add(category);
        root.Children.Add(grid);

        var commands = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
        root.Children.Add(commands);
        apply = AddButton(commands, "应用", Apply);
        AddButton(commands, "另存当前效果", Save);
        rename = AddButton(commands, "更新名称与分类", Rename);
        remove = AddButton(commands, "删除", Remove);
        AddButton(commands, "导入库", Import);
        AddButton(commands, "导出库", Export);
        root.Children.Add(status);
        Content = root;
        list.SelectionChanged += (_, _) => ShowSelection();
        list.MouseDoubleClick += (_, _) => Apply();
        Loaded += (_, _) => Safely(() =>
        {
            Reload();
            if (save)
            {
                list.SelectedItem = null;
                ShowSelection();
                name.Focus();
            }
        });
    }

    internal StylePreset? Result { get; private set; }
    private StylePreset? Selected => list.SelectedItem as StylePreset;

    private void Reload(string? id = null)
    {
        var entries = library.Read();
        list.ItemsSource = entries;
        list.SelectedItem = entries.FirstOrDefault(p => p.Id == id);
        ShowSelection();
    }

    private void ShowSelection()
    {
        var shown = Selected ?? draft;
        name.Text = Selected?.Name ?? "";
        category.Text = shown.Category;
        example.Text = string.Join(" · ", new[] { shown.Category, shown.Example }.Where(s => !string.IsNullOrEmpty(s)));
        rename.IsEnabled = remove.IsEnabled = Selected != null && Selected.Id != "legacy";
        apply.IsEnabled = Selected != null;
        thumbnail.Source = null;
        if (shown.Thumbnail is not { } encoded) return;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(encoded));
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 160;
            bitmap.EndInit();
            thumbnail.Source = bitmap;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or IOException or ArgumentException)
        { GlowLog.Write("preset.thumbnail", error: ex); }
    }

    private void Apply()
    {
        if (Selected == null) return;
        Result = Selected;
        DialogResult = true;
    }

    private void Save() => Safely(() =>
    {
        var entry = draft with { Id = Guid.NewGuid().ToString("N"), Name = name.Text.Trim(), Category = category.Text.Trim() };
        library.Save(entry);
        Reload(entry.Id);
        status.Text = $"已保存「{entry.Name}」。";
    });

    private void Rename() => Safely(() =>
    {
        if (Selected is not { Id: not "legacy" } entry) return;
        library.Save(entry with { Name = name.Text.Trim(), Category = category.Text.Trim() });
        Reload(entry.Id);
        status.Text = "已更新。";
    });

    private void Remove() => Safely(() =>
    {
        if (Selected is not { Id: not "legacy" } entry ||
            MessageBox.Show(this, $"删除「{entry.Name}」？", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        library.Delete(entry);
        Reload();
    });

    private void Import() => Safely(() =>
    {
        var picker = new OpenFileDialog { Filter = "辉光风格库 (*.json)|*.json" };
        if (picker.ShowDialog(this) != true) return;
        int added = library.Import(picker.FileName);
        Reload();
        status.Text = $"导入 {added} 套新风格，已有条目保留。";
    });

    private void Export() => Safely(() =>
    {
        var picker = new SaveFileDialog { Filter = "辉光风格库 (*.json)|*.json", FileName = "辉光风格库.json" };
        if (picker.ShowDialog(this) != true) return;
        library.Export(picker.FileName);
        status.Text = "已导出风格、缩略图和示例文件名。";
    });

    private void Safely(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        {
            status.Text = ex.Message;
            GlowLog.Write("preset.library", error: ex);
        }
    }

    private static Button AddButton(Panel parent, string caption, Action action)
    {
        var button = new Button { Content = caption, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(6, 4, 6, 4) };
        button.Click += (_, _) => action();
        parent.Children.Add(button);
        return button;
    }
}
