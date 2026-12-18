using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private static readonly string[] Commands=["全选待处理","取消全部勾选","反选待处理","撤销","重做","打开照片","保存工程","工程另存为","打开工程","挑选特效","上一张","下一张",
        "导出副本","适应窗口","原寸对照","放大","缩小","分屏对比","原图 / 效果","重做（备用）","审片助手","AI 任务","个人风格",
        "快修","AI 合成","辉光","特效","人像","蒙版","色彩","镜头","整组清晰 / 恢复","切换到下一工具","切换到上一工具",
        "首张照片","末张照片","预览 1:1","批量调节菜单","打开结果目录","保存当前风格","搜索特效","放置柔光","特效随机重排","取消勾选（备用）"];
    private static readonly string[] Defaults=["Ctrl+A","Ctrl+Shift+D","Ctrl+Shift+I","Ctrl+Z","Ctrl+Y","Ctrl+O","Ctrl+S","Ctrl+Shift+S","Ctrl+Shift+O","Ctrl+Shift+F","Ctrl+Left","Ctrl+Right",
        "Ctrl+E","Ctrl+0","Ctrl+1","Ctrl++","Ctrl+-","Ctrl+\\","Ctrl+R","Ctrl+Shift+Z","Ctrl+Shift+R","Ctrl+J","Ctrl+L",
        "Alt+1","Alt+2","Alt+3","Alt+4","Alt+5","Alt+6","Alt+7","Alt+8","Ctrl+Shift+K","Ctrl+Tab","Ctrl+Shift+Tab",
        "Ctrl+Home","Ctrl+End","Ctrl+2","Ctrl+B","Ctrl+Shift+E","Ctrl+Shift+L","Ctrl+F","Ctrl+Shift+G","Ctrl+Shift+H","Ctrl+D"];
    private static readonly string[] Chords=new[]{"未绑定"}.Concat(new[]{"Ctrl+","Ctrl+Shift+"}.SelectMany(prefix=>
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".Select(c=>prefix+c)
            .Concat(new[]{prefix+"Left",prefix+"Right",prefix+"Home",prefix+"End",prefix+"+",prefix+"-",prefix+"\\",prefix+"Tab"})))
        .Concat(Enumerable.Range(1,8).Select(i=>"Alt+"+i)).ToArray();
    private static string[] KeyMap(StudioSettings settings){
        if(settings.Shortcuts is not { } saved)return Defaults;
        if(saved.Length==Defaults.Length)return saved;
        var result=Defaults.ToArray();
        for(int i=0;i<result.Length;i++)
            result[i]=i<saved.Length && Chords.Contains(saved[i])?saved[i]:
                saved.Contains(Defaults[i])?"未绑定":Defaults[i];
        return result;
    }
    private static string ShortcutKey(Key key)=>key switch{
        >=Key.D0 and <=Key.D9=>((int)key-(int)Key.D0).ToString(),
        >=Key.NumPad0 and <=Key.NumPad9=>((int)key-(int)Key.NumPad0).ToString(),
        Key.Add or Key.OemPlus=>"+", Key.Subtract or Key.OemMinus=>"-",
        Key.OemPipe=>"\\", _=>key.ToString()
    };
    private void KeyGuide(){
        var root=new Grid();
        var win=SceneDialog("光效工作台 · 快捷键速查",520,730,root);
        var list=new StackPanel{Margin=new Thickness(20)};
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition());
        var search=PromptBox(32);
        search.AcceptsReturn=false;
        search.Margin=new Thickness(20,16,20,0);
        search.ToolTip="搜索操作名称或按键";
        var top=new StackPanel();
        top.Children.Add(new TextBlock{Text="查找操作或按键 · 在设置中可修改",Margin=new Thickness(20,14,20,0)});
        top.Children.Add(search);root.Children.Add(top);
        var scroll=new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Grid.SetRow(scroll,1);
        root.Children.Add(scroll);
        search.TextChanged+=(_,_)=>{
            foreach(var line in list.Children.OfType<DockPanel>())
                line.Visibility=((string)line.Tag).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)?Visibility.Visible:Visibility.Collapsed;
            scroll.ScrollToTop();
        };
        win.Loaded+=(_,_)=>search.Focus();
        var map=KeyMap(preferences);
        for(int i=0;i<Commands.Length;i++){
            var line=new DockPanel{Margin=new Thickness(4),Tag=Commands[i]+" "+map[i]};
            var key=new TextBlock{Text=map[i],Width=155,Foreground=(System.Windows.Media.Brush)FindResource("Accent")};
            line.Children.Add(key);line.Children.Add(new TextBlock{Text=Commands[i]});list.Children.Add(line);
        }
        list.Children.Add(new TextBlock{Text="空格  按住看原图    Ctrl+,  设置    Ctrl+Enter  生成\nCtrl 单击切换勾选，Shift 连选，Ctrl+Shift 追加。",Margin=new Thickness(4,12,4,45),TextWrapping=TextWrapping.Wrap});
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)win.Close();};
        win.ShowDialog();
    }
    private void SelectQueue(int action,int start=0,int end=int.MaxValue){
        updatingQueueSelection=true;
        try{
            for(int i=start;i<queue.Count && i<=end;i++)if(NeedsProcessing(queue[i]))
                queue[i].IsIncluded=action==0 || action==2&&!queue[i].IsIncluded;
        }finally{updatingQueueSelection=false;UpdateControls();}
    }
    private void RangeClick(object sender,MouseButtonEventArgs e){
        if(Busy||loading||e.ChangedButton!=MouseButton.Left||e.OriginalSource is not DependencyObject hit||
           ItemsControl.ContainerFromElement(QueueList,hit) is not ListBoxItem row)return;
        int index=QueueList.ItemContainerGenerator.IndexFromContainer(row);
        if(index<0)return;
        var mod=Keyboard.Modifiers;
        if(mod==ModifierKeys.Control){SelectQueue(2,index,index);e.Handled=true;}
        else if(mod==(ModifierKeys.Control|ModifierKeys.Shift)||mod==ModifierKeys.Shift){
            int anchor=Math.Max(0,QueueList.SelectedIndex);
            if(mod==ModifierKeys.Shift)SelectQueue(1);
            SelectQueue(0,Math.Min(anchor,index),Math.Max(anchor,index));e.Handled=true;
        }
    }
    private async Task DispatchShortcut(int index,KeyEventArgs e){
        if(draggingSetting || activeBrush!=null)return;
        if(index==19)index=4;
        if(index==43)index=1;
        if(index is 6 or 7){await SaveProject(index==7);return;}
        if(index==8){await OpenProject();return;}
        if(Busy||loading)return;
        if(index<=2)SelectQueue(index);
        else if(index is 3 or 4){
            if(!HandleMaskKey(index==3?Key.Z:Key.Y,ModifierKeys.Control)&&Adjustments.IsEnabled)
                await StepHistory(index==3?-1:1);
        }
        else if(index==5)Open_Click(this,e);
        else if(index==9 && Selected?.CanInclude==true)await ShowSpaceGallery();
        else if(index is 10 or 11)MoveQueueSelection(index==10?-1:1);
        else if(index==21 && JobsButton.IsEnabled)ShowJobs(this,e);
        else if(index==34 || index==35)MoveQueueSelection(index==34?-queue.Count:queue.Count);
        else if(index==37 && SeriesButton.IsVisible && SeriesButton.IsEnabled)Series_Click(SeriesButton,e);
        else if(index==38 && RevealButton.IsVisible && RevealButton.IsEnabled)Reveal_Click(RevealButton,e);
        else if(index==40 && Adjustments.IsEnabled)await ChooseFx(false,true);
        else if(index==12){
            if(ExportButton.IsVisible && ExportButton.IsEnabled)Export_Click(this,e);
            else StatusLabel.Text="当前模式无法导出副本。";
        }
        else if(original!=null && !draggingSetting && activeBrush==null){
            switch(index){
                case 36:if(PixelButton.IsEnabled)OneToOne_Click(this,e);break;
                case 39:if(Adjustments.IsEnabled)await OpenStyleLibrary(true);break;
                case 41:
                    if(!ToolTabs.IsEnabled || compositeJob!=null || fixing)return;
                    ((RadioButton)ToolTabs.Children[2]).IsChecked=true;
                    studioDrawer.IsExpanded=true;
                    lampPick.IsChecked=true;
                    lampPick.BringIntoView();
                    StatusLabel.Text="在照片上单击或拖动柔光，Esc 取消。";
                    break;
                case 42:if(Adjustments.IsEnabled)await ShuffleQuickFx();break;
                case 13:SetZoom(1);break;
                case 14:InspectOriginal_Click(this,e);break;
                case 15:SetZoom(zoom*1.25);break;
                case 16:SetZoom(zoom/1.25);break;
                case 17:if(CompareSplit.IsChecked==true)CompareEffect.IsChecked=true;else CompareSplit.IsChecked=true;break;
                case 18:if(CompareOriginal.IsChecked==true)CompareEffect.IsChecked=true;else CompareOriginal.IsChecked=true;break;
                case 20:Review_Click(this,e);break;
                case 22:if(Adjustments.IsEnabled)await OpenStyleLibrary(false);break;
                case 31:
                    if(Adjustments.IsEnabled && Selected is {} selected){
                        int focus=(int)V("fxFocus");
                        if(focus>0)selected.LastFxFocus=focus;
                        Put("fxFocus",focus==0?selected.LastFxFocus:0);
                    }
                    break;
                case >=23 and <=30:case 32:case 33:
                    if(!ToolTabs.IsEnabled || compositeJob!=null || fixing)return;
                    int pos=index<=30?index-23:(Array.IndexOf(ToolOrder,postTab)+(index==32?1:7))%8;
                    ((RadioButton)ToolTabs.Children[ToolOrder[pos]]).IsChecked=true;
                    break;
            }
        }
    }
}
