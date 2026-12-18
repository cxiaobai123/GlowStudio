using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private static BitmapImage? RunnerIcon()
    {
        try{
            var icon=new BitmapImage();
            icon.BeginInit();icon.CacheOption=BitmapCacheOption.OnLoad;icon.DecodePixelWidth=40;
            icon.UriSource=new Uri(Path.Combine(PresetLibrary.Home,"PixelRunner","pixelrunner-icon.png"));
            icon.EndInit();icon.Freeze();return icon;
        }catch{return null;}
    }
    private Task ShowSpaceGallery()=>ChooseFx(false);
    private async Task ChooseFx(bool append,bool focusSearch=false)
    {
        if(selectedDocument is not {} doc || original==null || Selected is not {} item)return;
        var root=new DockPanel{Margin=new Thickness(16)};
        var win=SceneDialog("挑选特效   /   当前照片试放",1220,890,root);
        win.MinWidth=Math.Min(820,win.Width);win.MinHeight=Math.Min(540,win.Height);
        var settings=GetSettings();
        var hand=item.GetProtectionMask();
        var region=item.Regions;
        var input=original;
        var sets=CosStacks();
        FxSet? combo=null;
        var sample=BuildDraft(preview,1050);
        var small=BuildDraft(preview,360);
        var search=PromptBox(30);search.Width=190;search.AcceptsReturn=false;search.MaxHeight=34;
        var bar=new WrapPanel{Margin=new Thickness(0,0,0,10)};
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        bar.Children.Add(search);search.ToolTip="搜索特效或分支名称";
        var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var focusRow=new DockPanel{Margin=new Thickness(4,8,4,0)};
        DockPanel.SetDock(focusRow,Dock.Bottom);
        root.Children.Add(focusRow);
        var focus=new GlideSlider{Minimum=0,Maximum=100,Value=settings.Mix.FxFocus??50,
            DefaultValue=50,TickFrequency=1,IsSnapToTickEnabled=true,SmallChange=1,LargeChange=10,
            ToolTip="全组粒子一起调。0% 关闭离焦，双击圆点还原 50%。取消不改变照片。"};
        System.Windows.Automation.AutomationProperties.SetName(focus,"整组虚化");
        var focusLabel=new TextBlock{Width=125,VerticalAlignment=VerticalAlignment.Center};
        focusRow.Children.Add(focusLabel);
        foreach(var (text,level) in new[]{("清晰",0),("原设定",50),("柔焦",100)}){
            var b=new Button{Content=text,Padding=new Thickness(9,3,9,3),Margin=new Thickness(0,0,5,0)};
            b.Click+=(_,_)=>focus.Value=level;
            focusRow.Children.Add(b);
        }
        focusRow.Children.Add(focus);
        var list=new ListBox{Width=196,Background=(Brush)FindResource("Panel"),Foreground=Brushes.White,BorderThickness=new Thickness(0),Margin=new Thickness(0,0,12,0)};
        list.Resources[SystemColors.HighlightBrushKey]=new SolidColorBrush(Color.FromRgb(70,67,122));
        list.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=new SolidColorBrush(Color.FromRgb(56,54,88));
        list.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=Brushes.White;
        DockPanel.SetDock(list,Dock.Left);root.Children.Add(list);
        var strip=new System.Windows.Controls.Primitives.UniformGrid{Columns=3,Height=Math.Clamp(win.Height*.27,134,222)};
        DockPanel.SetDock(strip,Dock.Bottom);root.Children.Add(strip);
        var info=new TextBlock{Margin=new Thickness(4,7,4,7),TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(info,Dock.Bottom);root.Children.Add(info);
        var view=new Image{Stretch=Stretch.Uniform};
        root.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(16,17,19)),Child=view});
        var protect=new CheckBox{Content="避开人物（全部）",IsChecked=!append && settings.Space.Scene.HidePeople,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8),
            ToolTip="默认不强制避开人物，只柔和突出中心人物；勾选后本层避开所有识别人物。"};
        footer.Children.Add(protect);
        var add=new CheckBox{Content="叠加到新层",IsChecked=append,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,12,0)};
        var strength=new GlideSlider{Minimum=1,Maximum=100,Value=72,DefaultValue=72,IsSnapToTickEnabled=true,TickFrequency=1,Width=146,VerticalAlignment=VerticalAlignment.Center};
        var label=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Width=94};
        var accept=new Button{Style=(Style)FindResource("PrimaryButton"),IsEnabled=false,MinWidth=110};
        var back=new Button{Content="取消",IsCancel=true,Margin=new Thickness(6,0,6,0)};
        footer.Children.Add(label);footer.Children.Add(strength);footer.Children.Add(add);footer.Children.Add(back);footer.Children.Add(accept);
        int mode=0,branch=0;
        string category="全部";
        SpaceSettings? picked=null;
        CancellationTokenSource? rendering=null;
        var images=new Image[3];
        SectionMix GalleryMix()=>settings.Mix with {
            FxFocus=focus.Value==50?null:(int)focus.Value,
            Space=SectionMix.Level(settings.Mix.Space)==0?null:settings.Mix.Space
        };
        SpaceSettings Spec(int v)=>new((SpaceEffect)mode,Math.Round(strength.Value)/100,.32,0,.4,.64,.5,.5,null,46,135,1,v);
        SpaceSettings Stack(int? previewBranch=null){
            var rows=settings.Space.Layers();
            bool safe=protect.IsChecked==true;
            if(combo!=null){
                if(add.IsChecked!=true)rows.Clear();
                else rows.RemoveAll(l=>l.Mode==SpaceEffect.None);
                foreach(var layer in combo.Stack.Layers())
                    rows.Add(layer with {Amount=Math.Min(1,layer.Amount*strength.Value/72),
                        Scene=layer.Scene with {Protect=safe}});
                return SpaceSettings.Pack(rows,rows.Count-1);
            }
            var old=rows[settings.Space.Slot];var spec=Spec(previewBranch??branch) with {Scene=new FxScene(2,60,0,safe,Random:true,Occlusion:ParticleOcclusion.Midground)};
            if(add.IsChecked==true && old.Mode!=SpaceEffect.None){rows.Add(spec);return SpaceSettings.Pack(rows,rows.Count-1);}
            rows[settings.Space.Slot]=spec with {LocalMask=old.LocalMask,Path=old.Path,X=old.X,Y=old.Y,
                Scene=old.Mode==SpaceEffect.None?spec.Scene:old.Scene with {Material=null,Protect=safe,Exclude=safe?default:old.Scene.Exclude,Occlusion=EffectiveOcclusion(old.Scene)}};
            return SpaceSettings.Pack(rows,settings.Space.Slot);
        }
        async void Render(){
            rendering?.Cancel();accept.IsEnabled=false;
            if(mode==0){focusRow.Visibility=Visibility.Collapsed;return;}
            using var job=rendering=new CancellationTokenSource();
            var token=job.Token;
            var candidate=Stack();
            var current=settings with {Space=candidate,Mix=GalleryMix()};
            focusLabel.Text=$"整组虚化   {focus.Value:0}%";
            focusRow.Visibility=candidate.Layers().Any(l=>l.Mode>=SpaceEffect.Snow)?Visibility.Visible:Visibility.Collapsed;
            var branches=combo==null?Enumerable.Range(0,3).Select(i=>Stack(i)).ToArray():Array.Empty<SpaceSettings>();
            label.Text=$"强度  {strength.Value:0}%";
            accept.Content=add.IsChecked==true?"确认叠加":combo!=null?"替换全部特效":"替换本层";
            for(int i=0;i<strip.Children.Count;i++)((Button)strip.Children[i]).BorderBrush=(Brush)FindResource(i==branch?"Accent":"Line");
            info.Text="正在试放…";
            try{
                await Task.Delay(95,token);
                if(PartParser.Available && (candidate.NeedsPeople || settings.StudioActive) && region?.Parsed!=true){
                    info.Text="本机识别人物中…";
                    var parsed=await ParseFx(input).WaitAsync(token);
                    token.ThrowIfCancellationRequested();
                    region=FxScene.Merge(region,parsed);
                }
                var image=await Task.Run(()=>{
                    var mask=MaskRaster.Render(hand,sample.Width,sample.Height,cancellationToken:token);
                    var pixels=PhotoEffects.Render(sample.Pixels,sample.Width,sample.Height,current,mask,hand?.BlocksEmission==true,token,regions:region,space:doc.WorkingSpace);
                    return DisplayOriginal(pixels,sample.Width,sample.Height,doc.WorkingSpace);
                },token);
                if(token.IsCancellationRequested)return;
                view.Source=image;accept.IsEnabled=true;
                info.Text=(combo!=null?combo.Name+"   ·   "+string.Join(" + ",combo.Stack.Layers().Select(l=>spaceMode.Items[(int)l.Mode].ToString()!.Split('·').Last().Trim())):
                    spaceMode.Items[mode]+"   /   "+MaterialBranches((SpaceEffect)mode,null)[branch]+"   ·   "+PhotoMotif.Caption((SpaceEffect)mode,null,branch))+
                    (candidate.NeedsPeople && region?.People==0?" · 未分出独立人物，请检查遮挡":"")+(SectionMix.Level(settings.Mix.Space)==0?"   ·   应用时恢复特效强度至 100%":"");
                if(branches.Length==0)return;
                await Task.Delay(75,token);
                var selectedBranch=branch;
                for(int v=0;v<branches.Length;v++){
                    if(v==selectedBranch){images[v].Source=image;continue;}
                    var variant=current with {Space=branches[v]};
                    var thumb=await Task.Run(()=>{
                        var coverage=MaskRaster.Render(hand,small.Width,small.Height,cancellationToken:token);
                        var pix=PhotoEffects.Render(small.Pixels,small.Width,small.Height,variant,coverage,
                            hand?.BlocksEmission==true,token,regions:region,space:doc.WorkingSpace);
                        return DisplayOriginal(pix,small.Width,small.Height,doc.WorkingSpace);
                    },token);
                    if(token.IsCancellationRequested)return;
                    images[v].Source=thumb;
                }
            }catch(OperationCanceledException){}catch(Exception ex){if(!token.IsCancellationRequested)info.Text=ex.Message;}
            finally{if(rendering==job)rendering=null;}
        }
        void Cards(){
            strip.Children.Clear();view.Source=null;
            if(mode==0){Render();info.Text="暂无匹配，试试其他分类或关键词。";return;}
            strip.Visibility=combo==null?Visibility.Visible:Visibility.Collapsed;
            if(combo!=null){Render();return;}
            for(int v=0;v<3;v++){
                int index=v;
                var content=new DockPanel();
                var caption=new TextBlock{Text=MaterialBranches((SpaceEffect)mode,null)[v],HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(3)};
                DockPanel.SetDock(caption,Dock.Bottom);content.Children.Add(caption);
                images[v]=new Image{Stretch=Stretch.Uniform,Height=strip.Height-52,Width=Math.Max(120,(win.Width-340)/3)};
                content.Children.Add(images[v]);
                var btn=new Button{Content=content,BorderThickness=new Thickness(2),Margin=new Thickness(3),Padding=new Thickness(4),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
                btn.Click+=(_,_)=>{branch=index;Render();};
                strip.Children.Add(btn);
            }
            Render();
        }
        void Filter(){
            int last=mode;
            list.Items.Clear();
            if(category=="Cos 组合"){
                for(int n=0;n<sets.Length;n++)if(sets[n].Name.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))
                {
                    var entry=sets[n];
                    var row=new DockPanel{Width=168};
                    var apply=new Button{Content="套用",Padding=new Thickness(5,3,5,3),ToolTip="按下方强度与人物保护设置直接应用，勾选叠加可保留原特效"};
                    DockPanel.SetDock(apply,Dock.Right);row.Children.Add(apply);
                    row.Children.Add(new TextBlock{Text=entry.Name,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap});
                    apply.Click+=(_,_)=>{
                        combo=entry;
                        picked=Stack();
                        win.DialogResult=true;
                    };
                    list.Items.Add(new ListBoxItem{Content=row,Tag=-1-n,Padding=new Thickness(4,6,4,6)});
                }
            }else foreach(int i in Enumerable.Range(1,spaceMode.Items.Count-1)){
                string name=spaceMode.Items[i].ToString()!;
                if(category!="全部" && (i<=3?"扭曲":name.Split(' ')[0])!=category)continue;
                if(!(name+PhotoMotif.Caption((SpaceEffect)i,null,0)+string.Join("",MaterialBranches((SpaceEffect)i,null))).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))continue;
                list.Items.Add(new ListBoxItem{Content=name,Tag=i,Padding=new Thickness(9,8,5,8)});
            }
            list.SelectedItem=list.Items.Cast<ListBoxItem>().FirstOrDefault(x=>(int)x.Tag==last)??list.Items.Cast<ListBoxItem>().FirstOrDefault();
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            else{mode=0;Cards();}
        }
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedItem is not ListBoxItem row)return;
            mode=(int)row.Tag;
            combo=mode<0?sets[-mode-1]:null;
            branch=mode==(int)settings.Space.Mode?settings.Space.Variant:0;
            Cards();
        };
        foreach(var name in new[]{"Cos 组合","全部","自然","光效","幻想","庆典","扭曲"}){
            var b=new Button{Content=name,Margin=new Thickness(3,0,3,0)};
            b.Click+=(_,_)=>{category=name;foreach(var other in bar.Children.OfType<Button>())other.Foreground=other==b?(Brush)FindResource("Accent"):Brushes.White;Filter();};
            bar.Children.Add(b);
        }
        focus.ValueChanged+=(_,_)=>Render();
        win.PreviewKeyDown+=(_,e)=>{
            if(e.Key==System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control){
                e.Handled=true;search.Focus();search.SelectAll();
            }
        };
        protect.Click+=(_,_)=>Render();
        accept.Click+=(_,_)=>{picked=Stack();win.DialogResult=true;};
        search.TextChanged+=(_,_)=>Filter();strength.ValueChanged+=(_,_)=>Render();add.Click+=(_,_)=>Render();
        win.Closed+=(_,_)=>{rendering?.Cancel();};
        win.Loaded+=(_,_)=>{mode=settings.Space.Mode==SpaceEffect.None?4:(int)settings.Space.Mode;Filter();if(focusSearch)search.Focus();};
        if(win.ShowDialog()==true && picked is {} choice && item==Selected){
            if((choice.NeedsPeople || settings.StudioActive) && region?.Parsed==true && item.Regions?.Parsed!=true){
                item.Regions=region;
                if(item.LocalPerson==0)item.LocalPerson=region.CentralPerson();
                UpdateRegionControls(item);
            }
            await ShowPreset(settings with {Space=choice,Mix=GalleryMix()});
        }
    }

    private async Task<BitmapSource> TryPrompt(string text,CancellationToken token,IProgress<string> progress)
    {
        var item=Selected!;
        var doc=selectedDocument!;
        var state=SceneState.Capture(item);
        var form=state.Form;
        var draft=new SceneDraft();
        form.Apply(draft);
        draft.Mode=5;draft.Prompt=text;
        if(draft.Engine==1)throw new InvalidOperationException("整图试生成请先选千问或 FLUX。");
        if(Guided(draft) && draft.Reference==null)throw new InvalidOperationException("请先加载图 2 或关闭参考图。");
        var prompt=SceneDescription(draft);
        var input=await Task.Run(()=>{
            var s=doc.MakePreview(768,true);
            var pixels=form.FromOriginal?s.Pixels:PhotoEffects.PrepareBase(s.Pixels,s.Width,s.Height,state.Region,doc.WorkingSpace,
                MaskRaster.Render(state.Hand,s.Width,s.Height,cancellationToken:token),token);
            return (data:doc.WorkingSpace.ForAi(pixels,s.Width,s.Height,token),s.Width,s.Height);
        },token);
        var mask=new byte[input.Width*input.Height];
        Array.Fill(mask,(byte)255);
        var results=await SceneWorker.Generate(input.data,mask,input.Width,input.Height,5,prompt,1,1,token,true,768,progress,
            seed:form.Seed??42,guide:Guided(draft)?form.Reference:null,flux:draft.Engine==2,exact:true,
            steps:draft.Engine==2?preferences.FluxSteps:preferences.QwenSteps,second:Guided(draft)?form.Second:null);
        return DisplayOriginal(results[0].Pixels,input.Width,input.Height,results[0].Space);
    }
}
