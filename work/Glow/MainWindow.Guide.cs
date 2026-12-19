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

    private static readonly string[] GuideTopics =
        ["glow","effects","lens","portrait","mask","color","ai","quick"];

    private void ExportHelp_Click(object sender, RoutedEventArgs e) => OpenHelp(this,"export");

    private void HelpHome_Click(object sender, RoutedEventArgs e) => OpenHelp(this,"start");

    private void TopicHelp_Click(object sender, RoutedEventArgs e) =>
        OpenHelp(this, (sender as Button)?.Tag as string ?? (postTab==2 && studioDrawer.IsExpanded ? "studio" : GuideTopics[postTab]));

    // A local file per entry also works with browsers that strip fragments from file URLs.
    private static void OpenHelp(Window owner, string topic)
    {
        try
        {
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GlowStudio","OpenEdition","Help","5.3.1");
            Directory.CreateDirectory(Path.Combine(root,"media"));
            var assembly=typeof(MainWindow).Assembly;
            Stream Read(string name)=>assembly.GetManifestResourceStream("Glow.Help."+name)
                ?? throw new IOException("帮助文件缺失");
            foreach(var photo in new[]{"journey.webp","light.webp","seasons.webp","embers.webp"})
            {
                using var source=Read(photo);
                using var output=File.Create(Path.Combine(root,"media",photo));
                source.CopyTo(output);
            }
            var folder=Path.Combine(root,"steps");
            Directory.CreateDirectory(folder);
            const string prefix="Glow.Help.steps.";
            foreach(var name in assembly.GetManifestResourceNames().Where(n=>n.StartsWith(prefix,StringComparison.Ordinal)))
            {
                var target=Path.Combine(folder,name[prefix.Length..]);
                using var input=assembly.GetManifestResourceStream(name)!;
                if(File.Exists(target) && new FileInfo(target).Length==input.Length) continue;
                using var output=File.Create(target);
                input.CopyTo(output);
            }
            using var reader=new StreamReader(Read("index.html"));
            var page=Path.Combine(root,topic+".html");
            File.WriteAllText(page,reader.ReadToEnd().Replace("const initialTopic='start'", "const initialTopic='"+topic+"'"));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page){UseShellExecute=true});
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(owner,"无法打开默认浏览器。请用浏览器打开解压目录中的「帮助中心/index.html」。","帮助中心");
        }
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
        var help=new Button { Content="打开图文帮助中心", HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,12,0,0) };
        help.Click+=(_,_)=>OpenHelp(dialog,"start");
        var actions=new DockPanel();
        DockPanel.SetDock(actions,Dock.Bottom);
        root.Children.Add(actions);
        var close=new Button { Content=owner==this ? "开始修图" : "返回设置", IsDefault=true,
            IsCancel=true, MinWidth=110, HorizontalAlignment=HorizontalAlignment.Right,
            Style=(Style)FindResource("PrimaryButton"), Margin=new Thickness(0,12,8,0) };
        close.Click+=(_,_)=>dialog.Close();
        DockPanel.SetDock(close,Dock.Right);
        actions.Children.Add(close); actions.Children.Add(help);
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
