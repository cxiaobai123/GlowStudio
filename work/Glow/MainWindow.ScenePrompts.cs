using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private sealed record PromptEntry(string Title, string? Category, string Content)
    {
        public override string ToString() => "像素起子 · "+Title;
    }

    private static readonly Lazy<PromptEntry[]> PromptLibrary = new(() =>
    {
        try
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var file = Path.Combine(folder,"CaptureOneGlow","PixelRunner","prompts.json");
            var entries = JsonSerializer.Deserialize<PromptEntry[]>(File.ReadAllText(file)) ?? [];
            string[] first = ["场照清场","灯具与溢光清理","去除路人","漫展去杂","背景-地面杂物清理",
                "背景-场照去穿帮","背景自然扩充","人物溶图","环境轮廓光优化","精修-假发质感升级"];
            return entries.Where(e=>!string.IsNullOrWhiteSpace(e?.Title) && !string.IsNullOrWhiteSpace(e.Content))
                .OrderBy(e=>Array.IndexOf(first,e.Title) is >=0 and var i ? i : first.Length).ToArray();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        {
            GlowLog.Write("scene.prompts",error:ex);
            return [];
        }
    });

    private static TextBox PromptBox(double height) => new() {
        AcceptsReturn=true, TextWrapping=TextWrapping.Wrap, MinHeight=height, MaxHeight=150,
        Padding=new Thickness(6), Foreground=Brushes.White,
        Background=new SolidColorBrush(Color.FromRgb(29,31,36)), VerticalScrollBarVisibility=ScrollBarVisibility.Auto };

    private void AddPromptPicker(Panel parent, TextBox target)
    {
        var open=ActionButton("分类提示词库  ·  搜索、收藏与组合…",()=>OpenPromptStudio(target));
        open.ToolTip="选择后可先修改，再替换或追加到本轮。不会改变处理范围。";
        if(target==scenePrompt && sceneOptions.Children.IndexOf(target) is >=0 and var at)
            sceneOptions.Children.Insert(at,open);
        else parent.Children.Add(open);
        var sourceTag=OriginTag(RunnerIcon());
        sourceTag.Children.Add(new TextBlock{Text="当前描述含原版提示词",Foreground=Brushes.LightGray});
        void SyncOrigin()=>sourceTag.Visibility=IsRunnerText(target.Text)?Visibility.Visible:Visibility.Collapsed;
        target.TextChanged+=(_,_)=>SyncOrigin();
        SyncOrigin();
        if(target==scenePrompt && sceneOptions.Children.IndexOf(target) is >=0 and var index)
            sceneOptions.Children.Insert(index,sourceTag);
        else parent.Children.Add(sourceTag);
        var entries = PromptLibrary.Value;
        var body = new StackPanel();
        var drawer = new Expander { Header=$"像素起子提示词 · {entries.Length} 条", Content=body,
            Foreground=Brushes.White, Margin=new Thickness(1,5,1,5) };
        var badge=OriginTag(RunnerIcon());
        badge.Children.Add(new TextBlock{Text=$"原版专区 · {entries.Length} 条",Foreground=Brushes.White});
        drawer.Header=badge;
        parent.Children.Add(drawer);
        if(entries.Length==0)
        {
            body.Children.Add(new TextBlock {Text="未载入独立提示词库，仍可手动填写描述。",TextWrapping=TextWrapping.Wrap});
            return;
        }
        body.Children.Add(new TextBlock {Text="搜标题、分类或正文", Style=(Style)FindResource("ParameterLabel")});
        var search=PromptBox(26);
        search.AcceptsReturn=false;
        body.Children.Add(search);
        var list=new ComboBox {Style=(Style)FindResource("PostSelect"), ItemsSource=entries, SelectedIndex=0};
        body.Children.Add(list);
        var previewText=PromptBox(56);
        previewText.IsReadOnly=true;
        previewText.MaxHeight=112;
        body.Children.Add(previewText);
        var actions=new UniformGrid { Columns=2 };
        body.Children.Add(actions);
        void Refresh()
        {
            var entry=list.SelectedItem as PromptEntry;
            actions.IsEnabled=entry!=null;
            previewText.Text=entry?.Content ?? "没有匹配的提示词，换个关键词试试。";
            previewText.ScrollToHome();
        }
        body.Children.Add(new TextBlock {Text="搜索和浏览只预览。选好后点替换或追加。",TextWrapping=TextWrapping.Wrap,FontSize=11});
        list.SelectionChanged+=(_,_)=>Refresh();
        search.TextChanged+=(_,_)=>{
            var query=search.Text.Trim();
            list.ItemsSource=entries.Where(e=>($"{e.Title} {e.Category} {e.Content}").Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            list.SelectedIndex=list.Items.Count>0 ? 0 : -1;
            Refresh();
        };
        Task Insert(bool append)
        {
            if(list.SelectedItem is PromptEntry e)
            {
                target.Select(append ? target.Text.Length : 0,append ? 0 : target.Text.Length);
                target.SelectedText=(append && target.Text.Length>0 ? Environment.NewLine : "")+e.Content;
                if(target==scenePrompt && sceneMode.SelectedIndex==0 && RequestsCleanup(e.Content)) sceneMode.SelectedIndex=6;
                drawer.IsExpanded=false;
                target.Focus();
                target.CaretIndex=target.Text.Length;
                target.ScrollToEnd();
            }
            return Task.CompletedTask;
        }
        actions.Children.Add(ActionButton("替换描述",()=>Insert(false)));
        actions.Children.Add(ActionButton("追加到末尾",()=>Insert(true)));
        body.Children.Add(new TextBlock {Text="© 2026 XIAOTsune · GPL-3.0-only", FontSize=11, Opacity=.75});
        Refresh();
    }

    private static readonly (string Title,string Text)[] ScenePhrases=[
        ("清场 · 保留原展馆",DefaultCleanup),
        ("去器材 · 保留顶灯","移除地面摄影灯架、柔光箱、支撑杆、拖线与它们的投影。保留天花板上的固定顶灯、墙上编号和门框，沿原有地砖缝补齐地面。"),
        ("清场后 · 柔和展馆光","保持场馆、编号与灯位，压低背景刺眼的灯斑。让远处轻微虚化，保留原有冷暖、地面反光与人物投影。"),
        ("舞台 · 逆光薄雾","只在人物后方的远景加入少量舞台薄雾，沿现有主光方向形成层次，光束不穿过人物，不遮挡眼睛和服饰。"),
        ("霓虹 · 冷暖夜色","背景设置为入夜的城市街巷，远处青蓝与暖橙灯光虚化，保留地面消失点，在湿润地面映出微弱反光。"),
        ("古风 · 朱红回廊","背景为古典朱红木质长廊，深处是暖色灯笼和微弱薄雾，柱列与地砖遵循同一消失点，前景留出人物站位。"),
        ("融合 · 光线与接地","保持前景主角不变，统一背景光向与白平衡，保留脚下柔软接触阴影，贴合地面的反光强弱，避免悬浮和发丝白边。"),
        ("局部 · 假发与衣料","只整理选区内的碎发或衣料纹理。保留原本发色、发型轮廓、面料组织、刺绣、金属细节和褶皱，不重塑五官。")
    ];

    private void AddSceneWritingTools(Panel parent)
    {
        var panel=new StackPanel();
        var drawer=new Expander {Header="常用描述 · 收藏与最近使用",Content=panel,Margin=new Thickness(1,4,1,3)};
        parent.Children.Add(drawer);
        var kind=Choice(panel,"来源",["Cos 场照","我的收藏","最近成功使用"]);
        var list=Choice(panel,"选择一条描述",[]);
        var signature=OriginTag(RunnerIcon());
        panel.Children.Add(signature);
        var previewText=PromptBox(48);
        previewText.IsReadOnly=true;
        panel.Children.Add(previewText);
        var actions=new UniformGrid{Columns=2};
        panel.Children.Add(actions);
        string[] texts=[];
        list.SelectionChanged+=(_,_)=>signature.Visibility=(uint)list.SelectedIndex<texts.Length && PromptLibrary.Value.Any(e=>e.Content==texts[list.SelectedIndex])?Visibility.Visible:Visibility.Collapsed;
        void Populate()
        {
            int k=kind.SelectedIndex;
            texts=k==0?ScenePhrases.Select(p=>p.Text).ToArray():
                k==2 && !preferences.RememberPrompts?[]:PromptShelf.Read(k==1);
            list.ItemsSource=k==0 ? ScenePhrases.Select(p=>p.Title).ToArray():
                texts.Select(t=>(PromptLibrary.Value.Any(e=>e.Content==t)?"像素起子 · ":"")+t.ReplaceLineEndings(" ")[..Math.Min(t.ReplaceLineEndings(" ").Length,25)]).ToArray();
            list.SelectedIndex=texts.Length>0?0:-1;
            if(texts.Length==0) previewText.Text=k==1?"收藏当前描述后可在这里复用。":
                preferences.RememberPrompts?"还没有成功使用的自填描述。":"可在「设置」开启本机历史记录。";
        }
        Task Insert(bool append)
        {
            if((uint)list.SelectedIndex>=texts.Length) return Task.CompletedTask;
            scenePrompt.Select(append?scenePrompt.Text.Length:0,append?0:scenePrompt.Text.Length);
            scenePrompt.SelectedText=(append && scenePrompt.Text.Length>0?Environment.NewLine:"")+texts[list.SelectedIndex];
            if(kind.SelectedIndex==0 && !append && sceneMode.SelectedIndex!=5)
            {
                if(list.SelectedIndex is 0 or 1) sceneMode.SelectedIndex=6;
                else if(list.SelectedIndex==7) sceneMode.SelectedIndex=2;
                else if(sceneMode.SelectedIndex is 4 or 6) sceneMode.SelectedIndex=7;
            }
            drawer.IsExpanded=false;
            scenePrompt.Focus();
            scenePrompt.CaretIndex=scenePrompt.Text.Length;
            scenePrompt.ScrollToEnd();
            return Task.CompletedTask;
        }
        Task ChangeShelf(bool remove)
        {
            if(remove && (kind.SelectedIndex==0 || (uint)list.SelectedIndex>=texts.Length)) return Task.CompletedTask;
            try
            {
                string text=remove?texts[list.SelectedIndex]:scenePrompt.Text.Trim();
                if(text.Length==0) {sceneHint.Text="写好描述后再收藏。";return Task.CompletedTask;}
                PromptShelf.Change(text,!remove || kind.SelectedIndex==1,remove);
                if(!remove) kind.SelectedIndex=1;
                Populate();
            }
            catch(Exception ex){sceneHint.Text="更新本机描述失败。"+ex.Message;}
            return Task.CompletedTask;
        }
        actions.Children.Add(ActionButton("替换描述",()=>Insert(false)));
        actions.Children.Add(ActionButton("追加到末尾",()=>Insert(true)));
        actions.Children.Add(ActionButton("收藏当前描述",()=>ChangeShelf(false)));
        var remove=ActionButton("移除此条",()=>ChangeShelf(true));
        actions.Children.Add(remove);
        list.SelectionChanged+=(_,_)=>{
            if((uint)list.SelectedIndex<texts.Length) previewText.Text=texts[list.SelectedIndex];
            bool available=list.SelectedIndex>=0;
            actions.Children[0].IsEnabled=actions.Children[1].IsEnabled=available;
            remove.IsEnabled=available && kind.SelectedIndex>0;
        };
        kind.SelectionChanged+=(_,_)=>Populate();
        drawer.Expanded+=(_,_)=>Populate();
    }
}
