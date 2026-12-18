using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private SpaceSettings[]? fxOthers;
    private MaskEdit[]? fxMask;
    private bool fxHidden,fxSync;
    private int fxSlot,fxVariant;
    private ComboBox fxRows=null!,fxBranch=null!;
    private Button fxEye=null!,fxPaint=null!;
    private static string[] Branches(SpaceEffect mode)=>mode switch{
        SpaceEffect.Heat=>["热浪折射","同心冲击波","螺旋热涡"],
        SpaceEffect.Airflow=>["连续波纹","蛇形风道","对冲脉冲"],
        SpaceEffect.Slash=>["银白单刃","平行双刃","破空弧刃"],
        SpaceEffect.Snow=>["六瓣晶雪","柔焦雪粒","六角冰片"],
        SpaceEffect.Maple=>["七裂红枫","宽叶三裂","透光叶脉"],
        SpaceEffect.Sakura=>["飘落单瓣","五瓣盛放","双瓣飘落"],
        SpaceEffect.Ginkgo=>["扇形单叶","对生双扇","镂空金脉"],
        SpaceEffect.Bamboo=>["单叶","弯枝三叶","交叠叶束"],
        SpaceEffect.Rain=>["直落细雨","断续雨珠","弧线雨帘"],
        SpaceEffect.Firefly=>["柔光萤火","双翼萤虫","流光轨迹"],
        SpaceEffect.Ember=>["飞溅火星","分叉火舌","余烬长尾"],
        SpaceEffect.Twinkle=>["十字闪烁","八角星芒","星核光环"],
        SpaceEffect.Foil=>["方片金箔","三角折光","碎金簇"],
        SpaceEffect.Bokeh=>["圆形散景","六角光斑","心形光斑"],
        SpaceEffect.Butterfly=>["圆翅蓝蝶","凤尾长翅","斑纹透翼"],
        SpaceEffect.Bubble=>["虹彩单泡","大小双泡","星光泡环"],
        SpaceEffect.Meteor=>["流星雨","双轨流星","弯尾彗雨"],
        SpaceEffect.Diamond=>["菱形单晶","切面六晶","碎钻簇"],
        SpaceEffect.Feather=>["白羽","弯曲绒羽","双翎交叉"],
        SpaceEffect.Heart=>["实心光斑","空心轮廓","大小双心"],
        SpaceEffect.Dandelion=>["单粒绒伞","圆球种穗","双伞飘絮"],
        SpaceEffect.Crescent=>["月牙","满月环晕","星月相伴"],
        SpaceEffect.Prism=>["三角棱镜","双向三棱","放射棱光"],
        SpaceEffect.Rose=>["飘落花瓣","螺旋玫瑰","复瓣花冠"],
        SpaceEffect.Lotus=>["八瓣莲花","并蒂莲","双层莲座"],
        SpaceEffect.Music=>["单音符","连音符","五线谱"],
        SpaceEffect.Confetti=>["彩纸方片","燕尾纸旗","纸屑簇"],
        SpaceEffect.Rune=>["六芒法阵","刻度罗盘","三角结界"],
        SpaceEffect.Ice=>["冰锥","六角冰枝","冰棱簇"],
        SpaceEffect.Ring=>["柔光单环","同心双环","断续光圈"],
        SpaceEffect.Galaxy=>["双臂星系","多臂旋涡","星盘轨道"],
        SpaceEffect.CrossSpark=>["六芒星","放射十二芒","空心星核"],
        SpaceEffect.Lantern=>["天灯","长穗宫灯","双灯串"],
        SpaceEffect.StarDust=>["星尘光点","碎星小簇","星尘拖尾"],
        SpaceEffect.Aurora=>["波形极光","双层光幕","垂落光帘"],
        SpaceEffect.Flare=>["横向耀斑","十字光刺","镜片鬼影"],
        SpaceEffect.Halo=>["双层彩环","衍射多环","半弧光晕"],
        SpaceEffect.Beam=>["扇形光柱","平行光束","分叉追光"],
        SpaceEffect.Comet=>["彗星单尾","双尾彗星","弯尾彗星"],
        SpaceEffect.Sparkle=>["菱形星芒","八角星芒","星芒双环"],
        SpaceEffect.Orb=>["夜光球","极光圆环","轨道光核"],
        SpaceEffect.Sleet=>["斜落冰雨","珠链冰雨","双线冰针"],
        SpaceEffect.Hail=>["圆形冰雹","结晶冰粒","碎雹飞散"],
        SpaceEffect.Drizzle=>["雾雨点线","雨丝三连","风吹雾带"],
        SpaceEffect.Cloud=>["薄雾","团状积云","丝状长云"],
        SpaceEffect.Grass=>["草籽","抽穗","芒草丛"],
        SpaceEffect.Pine=>["双松针","扇形松针","松枝"],
        SpaceEffect.Clover=>["四叶草","三叶草","镂空四叶"],
        SpaceEffect.Daisy=>["放射雏菊","圆瓣小菊","双层雏菊"],
        SpaceEffect.Peach=>["五瓣桃花","花苞","重瓣桃花"],
        SpaceEffect.Willow=>["弯柳叶","细柳枝","飘柳双叶"],
        SpaceEffect.Dew=>["露珠","水滴尖珠","水珠簇"],
        SpaceEffect.Sunflower=>["向日葵","宽瓣葵花","重瓣葵花"],
        SpaceEffect.Dragonfly=>["平展蜻蜓","斜翅蜻蜓","网纹双翼"],
        SpaceEffect.Moth=>["飞蛾","燕尾蛾","眼纹蛾"],
        SpaceEffect.Fairy=>["精灵翼","细长羽翼","透光蝶翼"],
        SpaceEffect.Hex=>["六边护盾","蜂巢网格","刻度盾环"],
        SpaceEffect.Lightning=>["单束电弧","分叉闪电","双束电流"],
        SpaceEffect.Portal=>["波动时空门","旋转星门","断裂光门"],
        SpaceEffect.Crystal=>["水晶柱","切面晶石","晶簇"],
        SpaceEffect.Orbit=>["椭圆星轨","交叠双轨","环绕行星"],
        SpaceEffect.Sigil=>["菱形符文","三角符印","放射符文"],
        SpaceEffect.Crown=>["王冠","三尖宝冠","镂空皇冠"],
        SpaceEffect.Balloon=>["单气球","心形气球","气球束"],
        SpaceEffect.Streamer=>["卷带","螺旋彩带","交叉双带"],
        SpaceEffect.Firework=>["直线烟花","双层礼花","垂柳烟花"],
        SpaceEffect.Pentagram=>["五角星","空心星框","星中星"],
        _=>["标准","分支二","分支三"]
    };
    private void AddFxLayers(Panel space){
        fxRows=Choice(space,"特效图层 · 后一层叠在上方",["1 关闭"]);
        var tools=new UniformGrid{Columns=3};
        space.Children.Add(tools);
        tools.Children.Add(ActionButton("＋ 叠加",()=>ChooseFx(true)));
        tools.Children.Add(ActionButton("复制本层",()=>ModifyFx("copy")));
        tools.Children.Add(ActionButton("删除本层",()=>ModifyFx("delete")));
        tools.Children.Add(ActionButton("上移",()=>ModifyFx("up")));
        tools.Children.Add(ActionButton("下移",()=>ModifyFx("down")));
        tools.Children.Add(fxEye=ActionButton("隐藏",()=>ModifyFx("eye")));
        space.Children.Add(fxPaint=ActionButton("本层蒙版…",PaintFx));
        fxBranch=Choice(space,"效果分支",Branches(SpaceEffect.None));
        fxRows.SelectionChanged+=async (_,_)=>{
            if(fxSync||settingPreset||fxRows.SelectedIndex<0||fxRows.SelectedIndex==fxSlot)return;
            await UseFx(ReadSpace().Layers(),fxRows.SelectedIndex);
        };
        fxBranch.SelectionChanged+=async (_,_)=>{
            if(fxSync||settingPreset||fxBranch.SelectedIndex<0)return;
            fxVariant=fxBranch.SelectedIndex;RefreshFxNames();await PostChanged();
        };
    }
    private void RefreshFxNames(){
        if(fxSync || spaceMode==null || !postSliders.ContainsKey("particlePattern"))return;
        fxSync=true;
        try{
            var rows=ReadSpace().Layers();
            fxRows.ItemsSource=rows.Select((s,i)=>$"{i+1}  {(s.Hidden?"隐藏 · ":"")}{spaceMode.Items[Math.Clamp((int)s.Mode,0,spaceMode.Items.Count-1)]}  {(s.LocalMask?.Length>0?"◩":"")}").ToArray();
            fxRows.SelectedIndex=Math.Clamp(fxSlot,0,rows.Count-1);
            var activeMode=(SpaceEffect)spaceMode.SelectedIndex;
            fxBranch.ItemsSource=MaterialBranches(activeMode,fxScene.Material);
            photoLabel.Text=PhotoMotif.Caption(activeMode,fxScene.Material,fxVariant);
            fxBranch.SelectedIndex=Math.Clamp(fxVariant,0,2);
            fxPaint.Content=fxMask?.Length>0?"编辑本层蒙版 · 已设置":"本层蒙版 · 画笔保护…";
            fxEye.Content=fxHidden?"显示":"隐藏";
        }finally{fxSync=false;}
    }
    private Task UseFx(List<SpaceSettings> rows,int slot)=>ShowPreset(GetSettings() with {Space=SpaceSettings.Pack(rows,slot)});
    private Task ModifyFx(string op){
        var rows=ReadSpace().Layers();
        int i=fxSlot;
        if(op=="delete")rows.RemoveAt(i);
        else if(op=="eye")rows[i]=rows[i] with {Hidden=!rows[i].Hidden};
        else if(op=="copy"){rows.Insert(i+1,rows[i]);i++;}
        else{
            int j=Math.Clamp(i+(op=="up"?1:-1),0,rows.Count-1);
            if(j==i)return Task.CompletedTask;
            (rows[i],rows[j])=(rows[j],rows[i]);i=j;
        }
        return UseFx(rows,i);
    }

    private Task PaintFx(){
        if(original==null || selectedDocument==null)return Task.CompletedTask;
        var edits=fxMask?.ToList()??new List<MaskEdit>();
        var root=new DockPanel{Margin=new Thickness(12)};
        var win=SceneDialog("本层蒙版 · 绿色区域不显示本层特效",1140,840,root);
        var tools=new WrapPanel();DockPanel.SetDock(tools,Dock.Top);root.Children.Add(tools);
        var erase=new CheckBox{Content="擦除保护",Margin=new Thickness(6),VerticalAlignment=VerticalAlignment.Center};
        tools.Children.Add(erase);
        var size=new Slider{Minimum=.4,Maximum=38,Value=8,Width=130,VerticalAlignment=VerticalAlignment.Center,ToolTip="画笔直径"};
        tools.Children.Add(new TextBlock{Text="大小",VerticalAlignment=VerticalAlignment.Center});tools.Children.Add(size);
        var hardness=new Slider{Minimum=0,Maximum=1,Value=.6,Width=105,VerticalAlignment=VerticalAlignment.Center};
        tools.Children.Add(new TextBlock{Text="硬度",VerticalAlignment=VerticalAlignment.Center});tools.Children.Add(hardness);
        var s=BuildDraft(preview,1100);
        int w=s.Width,h=s.Height;
        var stage=new Grid{Width=w,Height=h,Background=Brushes.Black,ClipToBounds=true};
        root.Children.Add(new Viewbox{Child=stage,Stretch=Stretch.Uniform});
        stage.Children.Add(new Image{Source=DisplayOriginal(s.Pixels,w,h,selectedDocument.WorkingSpace)});
        var overlay=new Image();stage.Children.Add(overlay);
        var map=new WriteableBitmap(w,h,96,96,PixelFormats.Bgra32,null);overlay.Source=map;
        void Refresh(){
            var mask=MaskRaster.Render(new(edits.ToArray(),false),w,h);
            var colors=new byte[w*h*4];
            if(mask!=null)for(int i=0;i<mask.Length;i++){colors[4*i+1]=230;colors[4*i+2]=40;colors[4*i+3]=(byte)(mask[i]*.6);}
            map.WritePixels(new Int32Rect(0,0,w,h),colors,w*4,0);
        }
        Refresh();
        void Tool(string name,Action a){var b=new Button{Content=name,Margin=new Thickness(4)};b.Click+=(_,_)=>a();tools.Children.Add(b);}
        Tool("撤销",()=>{if(edits.Count>0)edits.RemoveAt(edits.Count-1);Refresh();});
        Tool("反选",()=>{edits.Add(new(MaskChange.Invert));Refresh();});
        Tool("清空",()=>{edits.Clear();Refresh();});
        Tool("应用本层",()=>win.DialogResult=true);
        Tool("取消",()=>win.DialogResult=false);
        var line=new System.Windows.Shapes.Polyline{StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Opacity=.65,IsHitTestVisible=false};
        stage.Children.Add(line);
        stage.MouseLeftButtonDown+=(_,e)=>{
            line.Stroke=erase.IsChecked==true?Brushes.IndianRed:Brushes.SpringGreen;
            line.StrokeThickness=size.Value*Math.Min(w,h)/100;
            line.Points.Clear();line.Points.Add(e.GetPosition(stage));stage.CaptureMouse();
        };
        stage.MouseMove+=(_,e)=>{if(stage.IsMouseCaptured)line.Points.Add(e.GetPosition(stage));};
        stage.MouseLeftButtonUp+=(_,e)=>{
            if(!stage.IsMouseCaptured)return;
            line.Points.Add(e.GetPosition(stage));stage.ReleaseMouseCapture();
            var points=line.Points.Select(p=>new MaskPoint(Math.Clamp(p.X/w,0,1),Math.Clamp(p.Y/h,0,1))).ToArray();
            edits.Add(new(MaskChange.Stroke,new(new(size.Value,hardness.Value,1,erase.IsChecked==true),points)));
            line.Points.Clear();Refresh();
        };
        if(win.ShowDialog()!=true)return Task.CompletedTask;
        var rows=ReadSpace().Layers();
        rows[fxSlot]=rows[fxSlot] with {LocalMask=edits.Count>0?edits.ToArray():null};
        return UseFx(rows,fxSlot);
    }
}
