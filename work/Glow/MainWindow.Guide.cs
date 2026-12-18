using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    internal void OfferGuide()
    {
        string marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GlowStudio", "OpenEdition", "guide.seen");
        if (File.Exists(marker)) return;
        EventHandler? first = null;
        first = (_, _) =>
        {
            ContentRendered -= first;
            if (!IsVisible || !IsEnabled) return;
            ShowGuide(this);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
                File.WriteAllText(marker, "1");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.WriteLine(ex.Message);
            }
        };
        ContentRendered += first;
    }

    private void ShowGuide(Window owner)
    {
        using var file = typeof(MainWindow).Assembly.GetManifestResourceStream("Glow.Guide.md");
        if (file == null) { MessageBox.Show(owner, "请查看解压目录中的「开始使用.txt」。"); return; }
        using var reader = new StreamReader(file);
        var area = SystemParameters.WorkArea;
        var dialog = new Window
        {
            Owner=owner, Title=reader.ReadLine()?.TrimStart('#',' '), Width=Math.Min(660,area.Width*.92),
            Height=Math.Min(680,area.Height*.88), WindowStartupLocation=WindowStartupLocation.CenterScreen,
            ShowInTaskbar=false, Background=Background, Foreground=Foreground, FontFamily=FontFamily,
            Topmost=owner.Topmost, UseLayoutRounding=true
        };
        dialog.Resources.MergedDictionaries.Add(Resources);
        var root=new DockPanel { Margin=new Thickness(24,16,18,16) };
        var close=new Button { Content=owner==this ? "开始修图" : "返回设置", IsDefault=true,
            IsCancel=true, MinWidth=110, HorizontalAlignment=HorizontalAlignment.Right,
            Style=(Style)FindResource("PrimaryButton"), Margin=new Thickness(0,12,8,0) };
        close.Click+=(_,_)=>dialog.Close();
        DockPanel.SetDock(close,Dock.Bottom);
        root.Children.Add(close);
        var body=new StackPanel { Margin=new Thickness(0,0,14,0) };
        while(reader.ReadLine() is string line)
        {
            if(string.IsNullOrWhiteSpace(line)) continue;
            bool title=line.StartsWith("## ");
            body.Children.Add(new TextBlock {
                Text=title ? line[3..] : line.Replace("- ","• "), TextWrapping=TextWrapping.Wrap,
                Foreground=title ? (Brush)FindResource("Accent") : Foreground,
                FontSize=title ? 19 : 15, LineHeight=title ? 30 : 25,
                FontWeight=title ? FontWeights.SemiBold : FontWeights.Normal,
                Margin=new Thickness(0,title ? 14 : 3,0,4)
            });
        }
        root.Children.Add(new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
        dialog.Content=root;
        dialog.ShowDialog();
    }
}
