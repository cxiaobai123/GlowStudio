using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private Window SceneDialog(string title,double w,double h,Panel panel)
    {
        var screen=SystemParameters.WorkArea;
        return new Window {Owner=this,Title=title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(w,screen.Width*.93),Height=Math.Min(h,screen.Height*.92),
            Background=Background,Foreground=Foreground,Content=panel};
    }

    private Button DesignPanel()=>ActionButton("场照大合成 · 编排场景与光线…",()=>{
        if(EditingScene is not {} d)return Task.CompletedTask;
        var root=new DockPanel{Margin=new Thickness(18)};
        var win=SceneDialog("场照大合成  /  本轮设计",780,760,root);
        var bar=new WrapPanel();
        DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        var body=new StackPanel();
        root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Note(string s)=>body.Children.Add(new TextBlock{Text=s,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,10,2,6)});
        Note("选择处理范围。整图允许 AI 统一改变人物和环境，锁定主角会把原人物贴回。");
        var mode=Choice(body,"本轮范围",["整张图统一处理","保留主角 · 重构背景","局部高清重绘"]);
        mode.SelectedIndex=d.Mode switch{7=>1,2=>2,_=>0};
        var idea=Choice(body,"场景建议",["自行描述","保留展馆 · 清理干扰","夜景霓虹 · 雨后街道","舞台追光 · 薄雾","古风庭院 · 逆光","棚拍 · 简洁背景"]);
        TextBox Field(string title,string value=""){
            Note(title);
            var box=PromptBox(68);box.Text=value;body.Children.Add(box);return box;
        }
        var baseText=Field("已有描述 · 可直接改写",d.Prompt);
        var setting=Field("空间与透视 · 场馆结构、地平线、背景距离");
        var light=Field("光线 · 方向、色温、轮廓光、落地阴影");
        var detail=Field("材质与氛围 · 假发、服饰、景深、颗粒");
        var keep=Field("需要保留的细节","保持角色身份、五官、姿势和服装设计，保留发丝与皮肤质感。");
        string[] places=["","移除路人和摄影器材，沿用场馆编号、墙线与地砖透视。","雨后城市街道，远处霓虹虚化，路面反射符合原机位。","保留舞台纵深，少量薄雾集中在人物后方。","木质廊柱与庭院错落，保持原视角和人物比例。","简洁无缝背景，地面保留自然接触阴影。"];
        string[] lights=["","保留原有灯位、色温、地面反射和主角投影。","冷青色环境光，侧后方暖色灯牌，肤色自然。","沿用面部主光，后方窄束追光，发丝高光不过曝。","暖色逆光穿过树叶，阴影柔和，服装暗部保留层次。","柔和侧光，细微轮廓光，保持衣料明暗细节。"];
        idea.SelectionChanged+=(_,_)=>{if(idea.SelectedIndex is >0 and var i){setting.Text=places[i];light.Text=lights[i];}};
        Note("上述要求会写入本轮描述。需要严格保留场馆时请使用精准清场。可回到合成页添加参考图和调整精度。");
        bar.Children.Add(ActionButton("写入本轮 · 暂不生成",()=>{win.DialogResult=true;return Task.CompletedTask;}));
        bar.Children.Add(ActionButton("取消",()=>{win.DialogResult=false;return Task.CompletedTask;}));
        if(win.ShowDialog()==true && EditingScene==d){
            scenePrompt.Text=string.Join("\n",new[]{baseText,setting,light,detail,keep}.Select(b=>b.Text.Trim()).Where(t=>t.Length>0).Distinct());
            sceneMode.SelectedIndex=mode.SelectedIndex switch{1=>7,2=>2,_=>5};
        }
        return Task.CompletedTask;
    });

    private async Task<SceneLayer?> ReviewAiLayer(BatchItem item,RegionMask region,SceneLayer layer,TiffDocument doc,CancellationToken token)
    {
        var hand=item.GetProtectionMask();
        var space=doc.WorkingSpace;
        var views=await Task.Run(()=>{
            var sample=doc.MakePreview(1600);
            int w=sample.Width,h=sample.Height;
            var locked=MaskRaster.Render(hand,w,h,cancellationToken:token);
            var basis=PhotoEffects.PrepareBase(sample.Pixels,w,h,region,space,locked,token);
            var images=new List<BitmapSource>{DisplayOriginal(basis,w,h,space)};
            var differences=new List<BitmapSource>();
            for(int i=0;i<layer.Choices.Length;i++){
                token.ThrowIfCancellationRequested();
                var pixels=PhotoEffects.Compose(basis,w,h,region with {Layers=[layer with {Choice=i}]},space,locked,token);
                images.Add(DisplayOriginal(pixels,w,h,space));
                var rgb=new byte[w*h*3];
                for(int p=0;p<rgb.Length;p++) rgb[p]=(byte)Math.Min(255,Math.Abs(pixels[p]-basis[p])/32);
                var diff=BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,rgb,w*3);
                diff.Freeze();differences.Add(diff);
            }
            return (images,differences);
        },token);
        token.ThrowIfCancellationRequested();
        if(Selected!=item || item.Regions!=region)return null;
        var root=new DockPanel{Margin=new Thickness(12)};
        var win=SceneDialog("本轮合成对照  /  "+layer.Label,1250,900,root);
        var bar=new WrapPanel();
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var bottom=new WrapPanel();
        DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var photo=new Image{Stretch=Stretch.Uniform,Source=views.images[1]};
        root.Children.Add(new Border{Background=Brushes.Black,Child=photo,Margin=new Thickness(0,8,0,8)});
        int index=0;
        SceneLayer? accepted=null;
        void Add(Panel row,string title,Action click){
            var b=new Button{Content=title,Margin=new Thickness(3),Padding=new Thickness(12,6,12,6)};
            b.Click+=(_,_)=>click(); row.Children.Add(b);
        }
        void Show(int n){index=n;photo.Source=views.images[n+1];win.Title=$"候选 {n+1}  /  {layer.Label}";}
        Add(bar,"本轮之前",()=>{photo.Source=views.images[0];win.Title=$"本轮之前 · 待采用候选 {index+1}";});
        for(int i=0;i<layer.Choices.Length;i++){int n=i;Add(bar,$"候选 {n+1}",()=>Show(n));}
        Add(bar,"变化图 · 黑色未变或极小",()=>{photo.Source=views.differences[index];win.Title=$"变化图 · 候选 {index+1}";});
        bar.Children.Add(new TextBlock{Text="  合成预览 · 不含后期调节",VerticalAlignment=VerticalAlignment.Center});
        void Accept(bool visible){accepted=layer with {Choice=index,Visible=visible};win.DialogResult=true;}
        Add(bottom,"采用当前候选",()=>Accept(true));
        Add(bottom,"保留为隐藏图层",()=>Accept(false));
        Add(bottom,receiving?"稍后再看":"放弃本次生成",()=>win.DialogResult=false);
        photo.MouseLeftButtonDown+=(_,_)=>{photo.CaptureMouse();photo.Source=views.images[0];};
        photo.MouseLeftButtonUp+=(_,_)=>{photo.ReleaseMouseCapture();Show(index);};
        photo.ToolTip="按住查看本轮之前，松开查看当前候选";
        Show(0);
        win.ShowDialog();
        token.ThrowIfCancellationRequested();
        return accepted;
    }
}
