using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly Expander superPanel=new(){Header="AI 超分 · 增强当前候选",Margin=new Thickness(1,6,1,6)};
    private readonly TextBlock superInfo=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,5,2,4),FontSize=11};
    private readonly CheckBox superLock=new(){Content="保留原色 · 只增强明暗纹理",Margin=new Thickness(2,5,0,5)};
    private ComboBox superModel=null!,superFactor=null!;
    private GlideSlider superStrength=null!;
    private Button superApi=null!,superRun=null!,superCompare=null!,superSave=null!;
    private readonly TextBlock superHint=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,5,2,2),FontSize=11};

    private static readonly string[] SuperTargets=["2× · 日常","4× · 精细","2K · 2560 长边","4K · 3840 长边","匹配原片","自定义 · 使用设置中的长边"];
    private readonly CheckBox superFace=new(){Content="保护已识别的面部",Margin=new Thickness(2,4,0,4)};
    private GlideSlider superSharp=null!;
    private (int Width,int Height) SuperSize(ScenePlate source)
    {
        int edge=Math.Max(source.Width,source.Height);
        int target=superFactor.SelectedIndex switch {
            1=>edge*4,2=>2560,3=>3840,4 when selectedDocument is { } doc=>Math.Max(doc.Width,doc.Height),
            5=>preferences.CustomEdge,_=>edge*2 };
        return (Math.Max(1,(int)Math.Round(source.Width*(double)target/edge)),Math.Max(1,(int)Math.Round(source.Height*(double)target/edge)));
    }
    private async Task SuperTo4K()
    {
        if(EditingScene==null || ActiveLayer==null)return;
        superPanel.IsExpanded=true;
        superFactor.SelectedIndex=3;
        UpdateSuperPanel();
        if(superRun.IsEnabled) await RunSuper();
        else {sceneHint.Text=superHint.Text;superPanel.BringIntoView();}
    }
    private void AddSuperPanel(Panel parent)
    {
        var body=new StackPanel();
        superPanel.Content=body;
        parent.Children.Add(superPanel);
        superInfo.Foreground=(Brush)FindResource("Muted");
        superHint.Foreground=(Brush)FindResource("Accent");
        body.Children.Add(superInfo);
        superModel=Choice(body,"本地超分模型",SuperLabels);
        superFactor=Choice(body,"目标尺寸",SuperTargets);
        superStrength=SliderRow(body,"upscaleAmount","纹理增强",0,100,65,unit:"%",recordSettings:false);
        superStrength.GestureStarted-=SettingGesture_Started;
        superStrength.GestureCompleted-=SettingGesture_Completed;
        superSharp=SliderRow(body,"upSharp","细节锐化",0,100,10,unit:"%",recordSettings:false);
        superSharp.GestureStarted-=SettingGesture_Started;
        superSharp.GestureCompleted-=SettingGesture_Completed;
        body.Children.Add(superLock);
        body.Children.Add(superFace);

        body.Children.Add(superRun=ActionButton("超分当前候选",()=>RunSuper()));
        body.Children.Add(superApi=ActionButton("API 超分 · Real-ESRGAN",()=>RunSuper(true)));
        var actions=new UniformGrid{Columns=2};
        actions.Children.Add(superCompare=ActionButton("细节对照",CompareSuper));
        actions.Children.Add(superSave=ActionButton("另存合成 TIFF…",SaveSuper));
        body.Children.Add(actions);
        body.Children.Add(superHint);
        superModel.SelectionChanged+=(_,_)=>UpdateSuperPanel();
        superFactor.SelectionChanged+=(_,_)=>UpdateSuperPanel();
        superPanel.Expanded+=(_,_)=>UpdateSuperPanel();
    }

    private void SetSuperDefaults()
    {
        superModel.SelectedIndex=preferences.UpscaleModel;
        superFactor.SelectedIndex=preferences.UpscaleScale;
        superLock.IsChecked=preferences.LockColor;
        superFace.IsChecked=preferences.FaceSafe;superSharp.Value=preferences.Sharpen;
        UpdateSuperPanel();
    }

    private SuperConfig ReadSuperConfig()=>new(superModel.SelectedIndex,superFactor.SelectedIndex,
        superStrength.Value,superLock.IsChecked==true,superSharp.Value,superFace.IsChecked==true);

    private void ApplySuperConfig(SuperConfig config)
    {
        superModel.SelectedIndex=config.Model;
        superFactor.SelectedIndex=config.Factor;
        superStrength.Value=config.Detail;
        superLock.IsChecked=config.LockColor;
        superFace.IsChecked=config.Protect;superSharp.Value=config.Sharp;
        UpdateSuperPanel();
    }

    private static int BaseIndex(SceneLayer layer)
    {
        int basis=layer.Choices[layer.Choice].BaseChoice;
        return basis>=0?basis:layer.Choice;
    }

    private static int SuperCopyEdge(ScenePlate plate,TiffDocument doc)
    {
        int original=Math.Max(doc.Width,doc.Height);
        int edge=Math.Max(plate.Width,plate.Height);
        if(edge<=original || (double)doc.Width*doc.Height*edge*edge/original/original>48_000_000) return original;
        return edge;
    }

    private void UpdateSuperPanel()
    {
        if(ActiveLayer is not { } layer || selectedDocument is not { } doc) return;

        int index=BaseIndex(layer);
        var source=layer.Choices[index];
        var current=layer.Choices[layer.Choice];
        var (w,h)=SuperSize(source);
        bool larger=w>=source.Width && h>=source.Height && (w>source.Width || h>source.Height);
        bool ok=(long)w*h<=48_000_000 && Math.Max(w,h)<=10000;
        bool present=SceneWorker.HasUpscaler(superModel.SelectedIndex);
        superApi.IsEnabled=larger && ok && layer.Amount>0;
        superRun.IsEnabled=larger && ok && present && layer.Amount>0;
        superRun.Content=$"候选 {index+1} · {w} × {h} 超分";
        superCompare.IsEnabled=current.BaseChoice>=0;
        superSave.IsEnabled=(current.BaseChoice>=0 || Math.Max(current.Width,current.Height)>=3840) && layer.Visible && layer.Amount>0;
        superInfo.Text=$"候选 {index+1}   {source.Width} × {source.Height}  →  {w} × {h}\n每次从原候选增强，保留人物蒙版与原候选。";
        superHint.Text=!larger?"原候选已经达到该尺寸，请直接使用或选择更大目标。":!present?"本机无此模型，可直接点「API 超分」。":
            !ok?"超过 4800 万像素或长边 10000。请降低倍率或选更小的候选。":
            current.BaseChoice<0 && Math.Max(current.Width,current.Height)<3840?"只增强本层素材。完成后可切换候选、对照细节或另存整张合成。":
            !layer.Visible || layer.Amount<=0?"本层未显示。显示并提高本层强度后可另存。":
            $"另存整张合成 · 长边 {SuperCopyEdge(current,doc)} px，16 位 TIFF。常规回传保持原片尺寸。";
    }

    private async Task RunSuper(bool online=false)
    {
        if(compositeJob!=null || EditingScene is not { } d || Selected is not {Regions:{ } r} item ||
            ActiveLayer is not { } layer || !(online?superApi:superRun).IsEnabled || cleanupRequest!=null) return;
        int slot=d.Selected,index=BaseIndex(layer);
        var before=SceneState.Capture(item);
        var config=ReadSuperConfig();
        var source=layer.Choices[index];
        var (w,h)=SuperSize(source);
        int model=superModel.SelectedIndex;
        bool protect=superFace.IsChecked==true;
        double sharp=superSharp.Value/100;
        double strength=superStrength.Value/100;
        bool color=superLock.IsChecked==true;
        var plan=new QueuePlan(2,$"超分 · {w} × {h}",null,default,config,slot,index,w,h);
        var cloud=online?FalDialog(this,"API 超分 · Real-ESRGAN",$"发送当前图层的原候选副本，增强到 {w} × {h}。结果另存为候选。"):null;
        if(online&&(cloud==null||Selected!=item||item.Regions!=r))return;
        if(cloud==null && queueSwitch.IsChecked==true){
            try{EnqueueAi(item,plan.Label,before,plan);superHint.Text="已提交，完成后从顶部 AI 任务查看。";}
            catch(Exception ex){superHint.Text=ex.Message;}
            return;
        }
        string start=$"正在为候选 {index+1} 做 {w} × {h} 超分。按 Esc 可取消。";
        using var request=StartScene(start);
        superHint.Text=start;
        var progress=new Progress<string>(message=>{
            if(compositeJob==request) SceneProgressLabel.Text=superHint.Text=sceneHint.Text=message+"  ·  Esc 取消";
        });
        try
        {
            var receive=await RunPlan(item,selectedDocument!,before,plan,request.Token,progress,cloud);
            if(Selected!=item || item.Regions!=r || postTab!=6 || Busy || !item.CanInclude) return;
            FinishScene(request);
            await receive();
        }
        catch(Exception) when(request.IsCancellationRequested)
        {
            if(Selected==item && compositeJob==request) superHint.Text="已取消，候选未改变。";
        }
        catch(Exception ex)
        {
            GlowLog.Write("scene.upscale",error:ex);
            if(Selected==item && compositeJob==request) superHint.Text=sceneHint.Text="超分未完成。"+ex.Message;
        }
        finally {FinishScene(request);}
    }

    private Task CompareSuper()
    {
        if(EditingScene==null || ActiveLayer is not { } layer) return Task.CompletedTask;
        var after=layer.Choices[layer.Choice];
        if(after.BaseChoice<0) return Task.CompletedTask;
        var before=layer.Choices[after.BaseChoice];
        return ComparePlates(before,after,false);
    }

    private async void InspectOriginal_Click(object sender,RoutedEventArgs e)
    {
        if(!CanUseProject || selectedDocument is not { } doc || Selected is not { } item)
        {StatusLabel.Text="请在照片加载或处理完成后查看原寸。";return;}
        bool saved=item.State==BatchState.Completed;
        var settings=GetSettings();
        var hand=item.GetProtectionMask();
        var region=item.Regions;
        using var stop=new CancellationTokenSource();
        batchStop=stop;
        UpdateControls();
        StatusLabel.Text="正在计算原尺寸画面，可按停止取消…";
        try
        {
            var pair=await Task.Run(()=>{
                var raw=doc.MakePreview(Math.Max(doc.Width,doc.Height));
                var token=stop.Token;
                token.ThrowIfCancellationRequested();
                var space=doc.WorkingSpace;
                var source=new ScenePlate(raw.Pixels,raw.Width,raw.Height,space);
                var pixels=saved ? raw.Pixels : PhotoEffects.Render(raw.Pixels,raw.Width,raw.Height,settings,
                    MaskRaster.Render(hand,raw.Width,raw.Height,cancellationToken:token),hand?.BlocksEmission==true,
                    token,regions:region,space:space);
                return (source,effect:source with {Pixels=pixels});
            },stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if(Selected==item) await ComparePlates(pair.source,pair.effect,true,saved);
            StatusLabel.Text="已关闭原寸查看。";
        }
        catch(OperationCanceledException){StatusLabel.Text="已取消原寸查看。";}
        catch(Exception ex){StatusLabel.Text="原寸查看失败。"+ex.Message;}
        finally {batchStop=null;UpdateControls();}
    }

    private Task ComparePlates(ScenePlate before,ScenePlate after,bool native,bool saved=false)
    {
        double factor=(double)after.Width/before.Width;
        var window=new Window
        {
            Title=native?"原寸查看 · 100%":"超分细节对照", Owner=this, Background=Background, Foreground=Foreground,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, ShowInTaskbar=false,
            Width=Math.Min(930,SystemParameters.WorkArea.Width*.9), Height=Math.Min(680,SystemParameters.WorkArea.Height*.9),
            FontFamily=FontFamily, MinWidth=410,MinHeight=300
        };
        window.Resources.MergedDictionaries.Add(Resources);
        var layout=new DockPanel{Margin=new Thickness(16)};
        window.Content=layout;
        var header=new DockPanel{Margin=new Thickness(0,0,0,12)};
        var navigator=new Image{Source=SmallPlate(before),Stretch=Stretch.Uniform,
            Cursor=System.Windows.Input.Cursors.Cross,ToolTip="单击要看的细节，按住左键可以拖动取样。"};
        var thumb=navigator.Source;
        navigator.Width=thumb.Width;
        navigator.Height=thumb.Height;
        var overlay=new Canvas{Width=navigator.Width,Height=navigator.Height,IsHitTestVisible=false};
        var outline=new System.Windows.Shapes.Rectangle{Stroke=(Brush)FindResource("Accent"),StrokeThickness=1.5};
        overlay.Children.Add(outline);
        var nav=new Grid{Margin=new Thickness(0,0,16,0)};
        nav.Children.Add(navigator);nav.Children.Add(overlay);
        header.Children.Add(nav);
        var close=new Button{IsCancel=true,Content="关闭",VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
        var caption=new TextBlock{TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,
            Text=$"在左侧缩略图点选位置，或按住左键拖动。\n{after.VersionName}\n只对照本层素材，未叠加蒙版、辉光和调色。"};
        if(native) caption.Text=$"{before.Width} × {before.Height}   ·   每个照片像素对应一个屏幕像素。\n拖动左上缩略图，或拖动下方画面查看细节。";
        header.Children.Add(caption);
        DockPanel.SetDock(header,Dock.Top);layout.Children.Add(header);
        var images=new UniformGrid{Columns=2};
        layout.Children.Add(images);
        Image Panel(string title)
        {
            var panel=new DockPanel{Margin=new Thickness(4)};
            images.Children.Add(panel);
            var label=new TextBlock{Text=title,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,2,0,8)};
            DockPanel.SetDock(label,Dock.Top);
            panel.Children.Add(label);
            var image=new Image{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Stretch=Stretch.Fill};
            panel.Children.Add(new Border{Child=image,Background=Brushes.Black,ClipToBounds=true});
            return image;
        }
        var left=Panel(native?(saved?"成品 · 100%":"原片 · 100%"):$"原候选 · 同区域放大 {factor:0.##}×");
        var right=Panel(native?(saved?"成品 · 100%":"当前效果 · 100%"):"超分后 · 100%");
        if(saved){images.Children.RemoveAt(0);images.Columns=1;}
        RenderOptions.SetBitmapScalingMode(left,BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(right,BitmapScalingMode.NearestNeighbor);
        double u=.5,v=.5;
        void Draw()
        {
            if(!window.IsLoaded || images.ActualHeight<40 || images.ActualWidth<50) return;
            var dpi=VisualTreeHelper.GetDpi(window);
            int w=Math.Clamp((int)((images.ActualWidth/images.Columns-10)*dpi.DpiScaleX/factor),1,before.Width);
            int h=Math.Clamp((int)((images.ActualHeight-40)*dpi.DpiScaleY/factor),1,before.Height);
            int x=Math.Clamp((int)(u*before.Width)-w/2,0,before.Width-w);
            int y=Math.Clamp((int)(v*before.Height)-h/2,0,before.Height-h);
            Canvas.SetLeft(outline,x*navigator.Width/before.Width);
            Canvas.SetTop(outline,y*navigator.Height/before.Height);
            outline.Width=w*navigator.Width/before.Width;
            outline.Height=h*navigator.Height/before.Height;
            void Sample(Image view,ScenePlate plate,double multiple)
            {
                int pw=Math.Clamp((int)Math.Round(w*multiple),1,plate.Width),ph=Math.Clamp((int)Math.Round(h*multiple),1,plate.Height);
                int startX=Math.Clamp((int)Math.Round(x*multiple),0,plate.Width-pw);
                int startY=Math.Clamp((int)Math.Round(y*plate.Height/(double)before.Height),0,plate.Height-ph);
                var crop=new ushort[pw*ph*3];
                for(int row=0;row<ph;row++)
                    Array.Copy(plate.Pixels,3*((startY+row)*plate.Width+startX),crop,3*row*pw,3*pw);
                view.Source=DisplayOriginal(crop,pw,ph,plate.Space);
                view.Width=Math.Round(w*factor)/dpi.DpiScaleX;
                view.Height=Math.Round(h*factor)/dpi.DpiScaleY;
            }
            if(!saved) Sample(left,before,1);
            Sample(right,after,factor);
        }
        void Pick(Point p)
        {
            u=Math.Clamp(p.X/navigator.Width,0,1);
            v=Math.Clamp(p.Y/navigator.Height,0,1);
            Draw();
        }
        navigator.MouseLeftButtonDown+=(_,e)=>{navigator.CaptureMouse();Pick(e.GetPosition(navigator));};
        navigator.MouseMove+=(_,e)=>{if(navigator.IsMouseCaptured) Pick(e.GetPosition(navigator));};
        navigator.MouseLeftButtonUp+=(_,_)=>navigator.ReleaseMouseCapture();
        Point anchor=default;
        foreach(var image in new[]{left,right})
        {
            image.Cursor=System.Windows.Input.Cursors.Hand;
            image.SnapsToDevicePixels=true;
            image.MouseLeftButtonDown+=(_,e)=>{anchor=e.GetPosition(images);image.CaptureMouse();};
            image.MouseLeftButtonUp+=(_,_)=>image.ReleaseMouseCapture();
            image.MouseMove+=(_,e)=>{
                if(!image.IsMouseCaptured) return;
                var point=e.GetPosition(images);
                var dpi=VisualTreeHelper.GetDpi(window);
                double dx=outline.Width/(2*navigator.Width),dy=outline.Height/(2*navigator.Height);
                u=Math.Clamp(u,dx,1-dx);
                v=Math.Clamp(v,dy,1-dy);
                u=Math.Clamp(u+(anchor.X-point.X)*dpi.DpiScaleX/after.Width,dx,1-dx);
                v=Math.Clamp(v+(anchor.Y-point.Y)*dpi.DpiScaleY/after.Height,dy,1-dy);
                anchor=point;Draw();
            };
        }
        window.DpiChanged+=(_,_)=>Draw();
        window.Loaded+=(_,_)=>Draw();
        images.SizeChanged+=(_,_)=>Draw();
        window.ShowDialog();
        return Task.CompletedTask;
    }

    private async Task SaveSuper()
    {
        if(EditingScene==null || ActiveLayer is not { Visible:true,Amount:>0 } layer ||
            Selected is not { } item || selectedDocument is not { } doc) return;
        var plate=layer.Choices[layer.Choice];
        if(plate.BaseChoice<0 && Math.Max(plate.Width,plate.Height)<3840) return;
        int edge=SuperCopyEdge(plate,doc);
        var dialog=new SaveFileDialog
        {
            Title="另存当前可见合成 · 保留配置文件的 16 位 TIFF",Filter="16 位 TIFF|*.tif;*.tiff",DefaultExt=".tif",
            FileName=Path.GetFileNameWithoutExtension(item.FileName)+(plate.BaseChoice<0?"_4K合成.tif":"_超分合成.tif"),
            InitialDirectory=outputFolder??(item.IsTemporary?Environment.GetFolderPath(Environment.SpecialFolder.MyPictures):
                Path.GetDirectoryName(item.InputPath)),OverwritePrompt=false
        };
        if(dialog.ShowDialog(this)!=true || Selected!=item || Busy || loading) return;
        string path=dialog.FileName;
        if(File.Exists(path)){superHint.Text="该文件已存在，请另取一个文件名。";return;}
        var settings=GetSettings();
        var mask=item.GetProcessingMask();
        using var busy=new CancellationTokenSource();
        batchStop=busy;
        previewRequest?.Cancel();
        UpdateControls();
        StopButton.Visibility=Visibility.Collapsed;
        StatusLabel.Text="正在渲染超分合成副本…";
        try
        {
            await Task.Run(()=>doc.SaveSuperCopy(path,settings,mask,edge));
            outputFolder=Path.GetDirectoryName(path);
            superHint.Text=StatusLabel.Text="已另存合成副本  "+path;
        }
        catch(Exception ex)
        {
            GlowLog.Write("scene.export",error:ex);
            superHint.Text=StatusLabel.Text="无法另存超分合成。"+ex.Message;
        }
        finally {batchStop=null;UpdateControls();}
    }
}
