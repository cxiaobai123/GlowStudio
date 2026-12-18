using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private Task OpenPromptStudio(TextBox target)
    {
        const string all="全部提示词", stars="我的收藏", recent="最近使用", runner="像素起子";
        var builtIn=StudioPhrases.Concat(ScenePhrases.Select(p=>new PromptEntry(p.Title,"常用短句",p.Text))).ToArray();
        var external=PromptLibrary.Value;
        var catalog=external.Concat(builtIn).ToArray();
        var names=new[]{all,runner,stars,recent}.Concat(builtIn.Select(e=>e.Category!).Distinct()).ToArray();
        var root=new DockPanel{Margin=new Thickness(16)};
        var win=SceneDialog("分类提示词库   /   "+(target==scenePrompt?"场照大合成":"局部处理"),1150,860,root);
        win.FontFamily=FontFamily;
        win.MinWidth=Math.Min(710,win.Width);
        win.MinHeight=Math.Min(480,win.Height);
        var accent=(Brush)FindResource("Accent");
        var muted=(Brush)FindResource("Muted");
        var line=(Brush)FindResource("Line");
        var panel=(Brush)FindResource("Panel");
        Button Command(string text,Action click,bool primary=false)
        {
            var b=new Button{Content=text,Margin=new Thickness(2),Padding=new Thickness(10,6,10,6),
                Style=(Style)FindResource(primary?(object)"PrimaryButton":typeof(Button))};
            b.Click+=(_,_)=>click();
            return b;
        }
        TextBlock Label(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,Foreground=muted,Margin=new Thickness(2,5,2,5)};
        ListBox List(string title)
        {
            var box=new ListBox{Foreground=Brushes.White,Background=panel,BorderBrush=line,BorderThickness=new Thickness(1),Padding=new Thickness(3)};
            System.Windows.Automation.AutomationProperties.SetName(box,title);
            ScrollViewer.SetHorizontalScrollBarVisibility(box,ScrollBarVisibility.Disabled);
            box.Resources[SystemColors.HighlightBrushKey]=new SolidColorBrush(Color.FromRgb(50,86,84));
            box.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=new SolidColorBrush(Color.FromRgb(47,70,73));
            box.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=Brushes.White;
            var style=new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(6,7,4,7)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
            box.ItemContainerStyle=style;
            return box;
        }
        var heading=new DockPanel{Margin=new Thickness(0,0,0,10)};
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var search=PromptBox(30);
        search.MaxHeight=36;search.AcceptsReturn=false;search.TextWrapping=TextWrapping.NoWrap;
        var counter=Label("");
        DockPanel.SetDock(counter,Dock.Right);heading.Children.Add(counter);
        heading.Children.Add(Label("搜索标题、分类、正文   "));
        heading.Children.Add(search);
        var footer=new WrapPanel{Margin=new Thickness(0,10,0,0),HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var groups=List("提示词分类");groups.Width=146;groups.ItemsSource=names;
        root.Children.Add(groups);
        var items=List("提示词条目");items.Width=Math.Min(310,win.Width*.31);items.Margin=new Thickness(9,0,9,0);
        root.Children.Add(items);
        var detail=new DockPanel();
        root.Children.Add(detail);
        var title=Label("");title.FontSize=16;title.FontWeight=FontWeights.SemiBold;title.Foreground=accent;
        var meta=Label("");var tip=Label("可直接编辑正文。组合多条时，先点「加入组合」，最后统一写入。不会自动生图。");
        var preview=PromptBox(80);preview.MaxHeight=double.PositiveInfinity;
        var mix=PromptBox(64);mix.MaxHeight=122;
        var top=new StackPanel();
        top.Children.Add(title);top.Children.Add(meta);
        var logo=RunnerIcon();
        bool hasPhoto=original!=null && selectedDocument!=null;
        var visual=new Image{Height=Math.Clamp(win.Height*.25,96,222),Stretch=Stretch.Uniform};
        var caption=Label("");
        visual.Cursor=Cursors.Hand;
        visual.ToolTip="点击放大 · 按住查看原片";
        visual.MouseLeftButtonUp+=(_,_)=>{
            if(visual.Source is not {} result || !hasPhoto)return;
            var rootLarge=new DockPanel{Margin=new Thickness(10)};
            var large=SceneDialog("预览 · 按住看原片，松开看效果",1060,900,rootLarge);
            large.Owner=win;
            var view=new Image{Source=result,Stretch=Stretch.Uniform};
            rootLarge.Children.Add(view);
            view.MouseLeftButtonDown+=(_,_)=>{view.CaptureMouse();view.Source=monitorOriginal??original;};
            view.MouseLeftButtonUp+=(_,_)=>{view.ReleaseMouseCapture();view.Source=result;};
            large.ShowDialog();
        };
        var holder=new Border{Background=Brushes.Black,Child=visual};
        var groupPanel=new StackPanel();
        groupPanel.Children.Add(holder);groupPanel.Children.Add(caption);
        if(hasPhoto)top.Children.Add(groupPanel);
        CancellationTokenSource? trial=null;
        var trialButton=new Button{Content="整图试生成 · 768 长边",Margin=new Thickness(2,3,2,6)};
        if(hasPhoto)top.Children.Add(trialButton);
        void ResetTrial(){
            trial?.Cancel();trial=null;
            trialButton.Content="整图试生成 · 768 长边";
        }
        win.Closed+=(_,_)=>ResetTrial();
        void ClearTrial(){
            ResetTrial();visual.Source=null;holder.Visibility=caption.Visibility=Visibility.Collapsed;
        }
        ClearTrial();
        DockPanel.SetDock(top,Dock.Top);detail.Children.Add(top);
        if(win.Height<720){visual.Height=118;tip.Visibility=Visibility.Collapsed;}
        var bottom=new StackPanel();
        DockPanel.SetDock(bottom,Dock.Bottom);detail.Children.Add(bottom);
        detail.Children.Add(preview);
        var actions=new WrapPanel();
        bottom.Children.Add(actions);bottom.Children.Add(tip);
        var mixLabel=Label("已组合 · 有内容时优先使用下方文字");
        bottom.Children.Add(mixLabel);bottom.Children.Add(mix);
        string Result()=>mix.Text.Trim().Length>0?mix.Text.Trim():preview.Text.Trim();
        bool append=false;
        void Use(bool add){if(Result().Length==0)return;append=add;win.DialogResult=true;}
        var replace=Command("替换本轮描述",()=>Use(false),true);
        var extra=Command("追加到末尾",()=>Use(true));
        var cancel=Command("取消",()=>win.DialogResult=false);cancel.IsCancel=true;
        footer.Children.Add(cancel);footer.Children.Add(extra);footer.Children.Add(replace);
        var favorites=PromptShelf.Read(true);
        var history=preferences.RememberPrompts?PromptShelf.Read(false):[];
        var rows=Array.Empty<PromptEntry>();
        string Group()=>groups.SelectedItem as string??all;
        string Flat(string s)=>s.ReplaceLineEndings(" ").Trim();
        PromptEntry Stored(string value)=>catalog.FirstOrDefault(e=>e.Content==value)??new(Flat(value)[..Math.Min(Flat(value).Length,30)],"个人描述",value);
        void Refresh()
        {
            var source=Group() switch{
                stars=>favorites.Select(Stored),recent=>history.Select(Stored),all=>catalog.AsEnumerable(),
                runner=>external.AsEnumerable(),var g=>external.Where(e=>PromptGroup(e)==g).Concat(builtIn.Where(e=>e.Category==g))};
            string[] words=search.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            rows=source.OrderByDescending(e=>external.Contains(e)).Where(e=>words.All(q=>($"{e.Title} {e.Category} {e.Content} {(external.Contains(e)?runner:"")}").Contains(q,StringComparison.OrdinalIgnoreCase))).ToArray();
            counter.Text=$"  {rows.Length} 条";
            items.ItemsSource=rows.Select(e=>{
                var row=new StackPanel{Orientation=Orientation.Horizontal};
                var wordsPanel=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                row.Children.Add(wordsPanel);
                if(external.Contains(e)){
                    wordsPanel.Children.Add(OriginTag(logo));
                }
                wordsPanel.Children.Add(new TextBlock{Text=e.Title,TextWrapping=TextWrapping.Wrap,MaxWidth=242,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=e.Title,VerticalAlignment=VerticalAlignment.Center});
                return row;
            }).ToArray();
            items.SelectedIndex=rows.Length==0?-1:0;
            if(rows.Length>0)items.ScrollIntoView(items.SelectedItem);
            else{
                title.Text="暂无匹配";preview.Clear();ClearTrial();
                meta.Text=Group()==recent && !preferences.RememberPrompts?"最近使用记录已关闭。":"试试其他关键词或分类。也可直接在下方输入。";
            }
        }
        var favorite=Command("收藏正文",()=>{
            string value=preview.Text.Trim();
            if(value.Length==0)return;
            bool remove=favorites.Contains(value);
            try{
                PromptShelf.Change(value,true,remove);
                favorites=PromptShelf.Read(true);
                tip.Text=remove?"已从收藏移除。":"已加入本机收藏。";
                if(Group()==stars)Refresh();
            }catch(Exception ex){tip.Text="收藏未保存。"+ex.Message;}
        });
        void Update()
        {
            favorite.Content=favorites.Contains(preview.Text.Trim())?"取消收藏":"收藏正文";
            favorite.IsEnabled=preview.Text.Trim().Length>0;
            replace.IsEnabled=extra.IsEnabled=Result().Length>0;
            mixLabel.Text=mix.Text.Trim().Length==0?"组合区 · 留空时写入上方正文":$"将写入下方组合 · {mix.Text.Trim().Length} 字";
        }
        actions.Children.Add(favorite);
        actions.Children.Add(Command("加入组合",()=>{
            string s=preview.Text.Trim();if(s.Length==0)return;
            mix.AppendText((mix.Text.Trim().Length==0?"":Environment.NewLine)+s);mix.ScrollToEnd();
        }));
        actions.Children.Add(Command("清空组合",()=>mix.Clear()));
        trialButton.Click+=async (_,_)=>{
            if(trial!=null){ClearTrial();caption.Text="已取消";return;}
            if(string.IsNullOrWhiteSpace(Result()))return;
            using var job=trial=new CancellationTokenSource();
            trialButton.Content="取消试生成";
            holder.Visibility=Visibility.Collapsed;caption.Visibility=Visibility.Visible;caption.Text="正在准备整图试生成…";
            try{
                var result=await TryPrompt(Result(),job.Token,new Progress<string>(s=>{if(trial==job)caption.Text=s;}));
                if(trial==job){visual.Source=result;holder.Visibility=Visibility.Visible;caption.Text="本机 AI 整图试生成 · 不写入图层，正式生成可能不同";}
            }catch(OperationCanceledException){}
            catch(Exception ex){if(trial==job)caption.Text=ex.Message;}
            finally{if(trial==job)ResetTrial();}
        };
        preview.TextChanged+=(_,_)=>{Update();ClearTrial();};
        mix.TextChanged+=(_,_)=>{Update();ClearTrial();};
        items.SelectionChanged+=(_,_)=>{
            if((uint)items.SelectedIndex>=rows.Length)return;
            var e=rows[items.SelectedIndex];title.Text=e.Title;
            meta.Text=(e.Category??"未分类")+(external.Contains(e)?"  ·  像素起子 © 2026 XIAOTsune · GPL-3.0-only":"");
            preview.Text=e.Content;preview.ScrollToHome();ClearTrial();
        };
        groups.SelectionChanged+=(_,_)=>Refresh();
        search.TextChanged+=(_,_)=>Refresh();
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}};
        groups.SelectedItem=all;
        Update();
        win.Loaded+=(_,_)=>search.Focus();
        if(win.ShowDialog()==true)
        {
            target.Select(append?target.Text.Length:0,append?0:target.Text.Length);
            target.SelectedText=(append && target.Text.Length>0?Environment.NewLine:"")+Result();
            target.CaretIndex=target.Text.Length;target.Focus();target.ScrollToEnd();
        }
        return Task.CompletedTask;
    }
}
