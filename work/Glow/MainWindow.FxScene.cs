using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private ComboBox fxPlane=null!;
    private ComboBox fxOcclusion=null!;
    private CheckBox fxProtect=null!;
    private bool fxControlsSyncing;
    private TextBlock fxHint=null!;
    private Button fxAi=null!,fxZone=null!;
    private FxScene fxScene;
    private BitmapSource? fxInput;
    private Task<RegionMask>? fxParsing;
    private Task<RegionMask> ParseFx(BitmapSource input){
        if(fxInput!=input || fxParsing==null || fxParsing.IsFaulted || fxParsing.IsCanceled){
            fxInput=input;
            fxParsing=PartParser.Parse(input,default);
        }
        return fxParsing;
    }
    private async Task<bool> EnsureFxPeople(BatchItem item){
        if(item.Regions?.Parsed==true)return true;
        if(!PartParser.Available){fxHint.Text="请在蒙版页点「API 人物蒙版」，完成后回到这里。";return false;}
        if(original is not {} input)return false;
        try{
            fxHint.Text="正在本机识别人物…";
            var parsed=await ParseFx(input);
            if(Selected!=item || original!=input)return false;
            if(item.Regions?.Parsed!=true){
                item.Regions=FxScene.Merge(item.Regions,parsed);
                if(item.LocalPerson==0)item.LocalPerson=parsed.CentralPerson();
                UpdateRegionControls(item);
            }
            fxHint.Text=parsed.People>0?$"已识别 {parsed.People} 人":"未分出独立人物，请检查遮挡或用本层画笔。";
            return true;
        }catch(Exception ex){
            if(Selected==item)fxHint.Text="识别失败，未更新预览。"+ex.Message;
            return false;
        }
    }
    internal static int OcclusionIndex(ParticleOcclusion level)=>level switch {ParticleOcclusion.Foreground=>0,ParticleOcclusion.Background=>2,_=>1};
    internal static ParticleOcclusion OcclusionFromIndex(int index)=>index switch {0=>ParticleOcclusion.Foreground,2=>ParticleOcclusion.Background,_=>ParticleOcclusion.Midground};
    internal static ParticleOcclusion EffectiveOcclusion(FxScene scene)=>scene.Occlusion!=ParticleOcclusion.Legacy?scene.Occlusion:
        scene.Plane==1?ParticleOcclusion.Background:scene.Plane==3?ParticleOcclusion.Foreground:ParticleOcclusion.Midground;
    private FxScene ReadFxScene()=>fxScene with {Plane=Math.Max(0,fxPlane.SelectedIndex),
        Depth=V("fxDepth")==80?null:(int)V("fxDepth"),Ambient=(int)V("fxAmbient"),Blur=(int)V("fxBlur"),
        Protect=fxProtect.IsChecked==true,
        Occlusion=fxScene.Occlusion==ParticleOcclusion.Legacy?ParticleOcclusion.Legacy:OcclusionFromIndex(fxOcclusion.SelectedIndex)};
    private void SetFxScene(FxScene scene){
        fxScene=scene;fxControlsSyncing=true;
        try{
        fxPlane.SelectedIndex=scene.Plane;
        fxOcclusion.SelectedIndex=OcclusionIndex(EffectiveOcclusion(scene));
        Put("fxDepth",scene.Depth??80);Put("fxAmbient",scene.Ambient);Put("fxBlur",scene.Blur);
        fxProtect.IsChecked=scene.Occlusion==ParticleOcclusion.Legacy?scene.HidePeople:scene.Protect;
        fxProtect.IsEnabled=true;
        }finally{fxControlsSyncing=false;}
        fxAi.Content=scene.Exclude.Area==GlowArea.Whole?"AI 悬停保护…":"已保护 · "+PartName(scene.Exclude);
        fxZone.Content=scene.Zone==null?"圈选范围…":"重画范围…";
        fxHint.Text=scene.Zone!=null?"已圈选 · 仅圈内显示":scene.Random?"全图随机 · 点换一组分布可重排":"按位置和路径分布";
    }
    private void AddSceneTools(Panel space,Panel particles,Panel advanced){
        fxOcclusion=Choice(space,"遮挡层次",["前景 · 可落在人物前面","中景 · 与人物自然穿插","背景 · 位于中心人物之后"]);
        fxOcclusion.ToolTip="只影响粒子与人物/主体的前后关系；原来的本层景深四档仍然保留。";
        fxPlane=Choice(advanced,"本层景深",["标准","远景 · 轻度虚化","焦内 · 清晰","前景 · 大片虚化"]);
        fxPlane.ToolTip="景深/焦点/虚化；人物遮挡以‘遮挡层次’和‘避开人物’为准。";
        fxProtect=new CheckBox{Content="避开人物（全部人物）",Margin=new Thickness(3,6,3,3),ToolTip="打开后当前层避开所有识别人物；关闭时只柔和突出中心人物，允许少量粒子落在人物前面。"};
        space.Children.Add(fxProtect);
        fxProtect.Click+=async (_,_)=>{
            if(fxControlsSyncing)return;
            var scene=ReadFxScene();
            await ChangeScene(scene with {Occlusion=EffectiveOcclusion(scene)});
        };
        fxOcclusion.SelectionChanged+=async (_,_)=>{
            if(fxControlsSyncing||settingPreset||loading||fxOcclusion.SelectedIndex<0)return;
            var level=OcclusionFromIndex(fxOcclusion.SelectedIndex);
            await ChangeScene(ReadFxScene() with {Occlusion=level});
        };
        var ai=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        ai.Children.Add(fxAi=ActionButton("AI 悬停保护…",()=>FxSelection(true)));
        ai.Children.Add(ActionButton("清除点选保护",()=>ChangeScene(ReadFxScene() with {Exclude=default})));
        space.Children.Add(ai);
        var bar=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        bar.Children.Add(ActionButton("全图随机",()=>ChangeScene(ReadFxScene() with {Zone=null,Random=true})));
        bar.Children.Add(fxZone=ActionButton("圈选范围…",()=>FxSelection(false)));
        AddPhotoTools(particles);
        particles.Children.Add(bar);
        fxHint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(4),FontSize=11};
        space.Children.Add(fxHint);
        SliderRow(advanced,"fxDepth","AI 空间感",0,100,80,tip:"根据全图相对深度控制透视、虚化和遮挡。0 关闭深度估算。",unit:"%");
        advanced.Children.Add(ActionButton("查看深度图 · 点选本层焦点…",PickDepthFocus));
        SliderRow(advanced,"fxAmbient","环境光融合",0,100,0,unit:"%");
        SliderRow(advanced,"fxBlur","本层虚化基准",0,100,0,unit:"%");
        fxPlane.SelectionChanged+=async (_,_)=>{
            if(fxControlsSyncing||settingPreset||loading||fxPlane.SelectedIndex<0)return;
            int plane=fxPlane.SelectedIndex;
            var next=ReadFxScene() with {Plane=plane,Blur=plane switch{1=>28,3=>69,_=>0},Ambient=plane==0?0:65};

            await ChangeScene(next);
        };
    }
    private Task ChangeScene(FxScene scene){
        var rows=ReadSpace().Layers();
        rows[fxSlot]=rows[fxSlot] with {Scene=scene};
        return UseFx(rows,fxSlot);
    }

    private async Task FxSelection(bool ai){
        if(Selected is not {} item || original==null || selectedDocument==null)return;
        if(ai && !await EnsureFxPeople(item))return;
        var region=item.Regions;
        var root=new DockPanel{Margin=new Thickness(12)};
        var win=SceneDialog(ai?"AI 保护 · 仅当前特效层":"圈选特效分布",1100,840,root);
        var hint=new TextBlock{Text=ai?"移到脸、头发、衣服或背景上，单击保护。按住 Ctrl 可选整个人。":"按住鼠标画一圈，松开自动闭合。重画可替换。",Margin=new Thickness(5)};
        DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(4)};
        var ok=new Button{Content="应用圈选",IsEnabled=false,Visibility=ai?Visibility.Collapsed:Visibility.Visible,Margin=new Thickness(4)};
        buttons.Children.Add(cancel);buttons.Children.Add(ok);
        ok.Click+=(_,_)=>win.DialogResult=true;
        var s=BuildDraft(preview,1200);
        int w=s.Width,h=s.Height;
        var stage=new Grid{Width=w,Height=h,ClipToBounds=true,Background=Brushes.Black};
        root.Children.Add(new Viewbox{Child=stage,Stretch=Stretch.Uniform});
        stage.Children.Add(new Image{Source=DisplayOriginal(s.Pixels,w,h,selectedDocument.WorkingSpace)});
        var overlay=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false};stage.Children.Add(overlay);
        var polygon=new System.Windows.Shapes.Polygon{Stroke=Brushes.Turquoise,StrokeThickness=2,
            Fill=new SolidColorBrush(Color.FromArgb(75,45,211,180)),IsHitTestVisible=false};
        stage.Children.Add(polygon);
        PartKey picked=default;
        var palette=new BitmapPalette(Enumerable.Range(0,256).Select(i=>Color.FromArgb((byte)(i*.52),50,233,190)).ToList());
        void Hover(Point p){
            if(region==null)return;
            int x=Math.Clamp((int)(p.X*region.Width/w),0,region.Width-1);
            int y=Math.Clamp((int)(p.Y*region.Height/h),0,region.Height-1);
            var area=HitRegion(region,x,y,out int owner);
            if(area==GlowArea.Whole && region.People==0 && region.Coverage[y*region.Width+x]>=128)area=GlowArea.Person;
            var key=new PartKey(owner,area);
            if(key==picked)return;
            picked=key;
            if(area==GlowArea.Whole){overlay.Source=null;hint.Text="归属不清，请移到区域内部。";return;}
            var alpha=region.SampleArea(area,w,h,default,owner)!;
            overlay.Source=BitmapSource.Create(w,h,96,96,PixelFormats.Indexed8,palette,alpha,w);
            hint.Text="点击只保护 "+PartName(key)+"    ·    Ctrl 选整个人    ·    Esc 取消";
        }
        stage.MouseLeftButtonDown+=(_,e)=>{
            var p=e.GetPosition(stage);
            if(ai){Hover(p);if(picked.Area!=GlowArea.Whole)win.DialogResult=true;return;}
            ok.IsEnabled=false;polygon.Points.Clear();polygon.Points.Add(p);stage.CaptureMouse();
        };
        stage.MouseMove+=(_,e)=>{
            var p=e.GetPosition(stage);
            if(ai){Hover(p);return;}
            if(stage.IsMouseCaptured && (p-polygon.Points[^1]).Length>2)
                polygon.Points.Add(new Point(Math.Clamp(p.X,0,w),Math.Clamp(p.Y,0,h)));
        };
        stage.MouseLeftButtonUp+=(_,_)=>{
            if(!stage.IsMouseCaptured)return;
            stage.ReleaseMouseCapture();
            double area=0;
            var a=polygon.Points[^1];
            foreach(var b in polygon.Points){area+=a.X*b.Y-a.Y*b.X;a=b;}
            ok.IsEnabled=polygon.Points.Count>=3 && Math.Abs(area)>50;
            hint.Text=ok.IsEnabled?"绿色区域会出现本层特效，圈外不显示。":"请再画一个大一点的圈。";
        };
        if(win.ShowDialog()!=true || item!=Selected)return;
        var current=ReadFxScene();
        await ChangeScene(ai?current with {Exclude=picked,Protect=false,Plane=current.Plane==1?2:current.Plane}:current with {Random=false,Zone=polygon.Points.Select(p=>new MaskPoint(p.X/w,p.Y/h)).ToArray()});
    }
}
