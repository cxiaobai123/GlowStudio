using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly Expander studioDrawer=new(){Header="虚拟影棚 · 光影联动",Margin=new Thickness(0,5,0,8)};
    private readonly CheckBox sculptLight=new(){Content="立体受光 · 人物与特效联动",IsChecked=true,
        ToolTip="根据本地人物识别和深度估算调整面部、假发、服装与粒子光影。关闭后使用普通柔光。",Margin=new Thickness(3,2,3,4)};
    private bool movingLamp;
    private LensSettings lampBefore;
    private MaskPoint? lampPosition;
    private Point LampCenter(){
        var at=lampPosition??new MaskPoint(.5,.35);
        return new(at.X*PreviewCanvas.ActualWidth,at.Y*PreviewCanvas.ActualHeight);
    }
    private bool HitLamp(Point pt)=>LampGuide.IsVisible && (pt-LampCenter()).Length<=19;
    private void RefreshLampGuide(){
        if(LampGuide==null)return;
        bool show=original!=null && postTab==2 && studioDrawer.IsExpanded && !holdingOriginal &&
            CompareEffect.IsChecked==true && postSliders.TryGetValue("lampFill",out var fill) && fill.Value>0;
        LampGuide.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(!show)return;
        var center=LampCenter();
        Canvas.SetLeft(LampHandle,center.X-12);
        Canvas.SetTop(LampHandle,center.Y-12);
        LampHandle.Opacity=movingLamp?.4:.85;
    }
    private void MoveLamp(Point point)
    {
        if(!movingLamp || !IsOnPhoto(point))return;
        lampPosition=ToMaskPoint(point);
        RefreshLampGuide();
        draftPending=true;
    }
    private void FinishLamp(bool cancel=false)
    {
        if(!movingLamp)return;
        movingLamp=false;
        lampPick.IsChecked=false;
        if(cancel){
            lampPosition=lampBefore.LightAt;
            Put("lampFill",lampBefore.Fill);
        }
        RefreshLampGuide();
        if(ImageViewport.IsMouseCaptured)ImageViewport.ReleaseMouseCapture();
        SettingGesture_Completed(this,EventArgs.Empty);
    }
    private readonly CheckBox lampPick=new(){Content="点击放灯 · 拖圆环移灯 · Esc 取消",Margin=new Thickness(3,8,3,4)};

    private async void Review_Click(object sender,RoutedEventArgs e)
    {
        var item=Selected;
        if(loading || Busy || item==null || original==null || inputPlot is not {} before)return;
        if(previewRequest!=null || holdingOriginal || CompareOriginal.IsChecked==true || CompareSources.IsChecked==true || CompareGlow.IsChecked==true ||
           ShowRegionMask || draggingSetting || (effectPlot is {Label:"快速"})){
            StatusLabel.Text="请切到效果视图，等预览完成后再审片。";
            return;
        }
        var after=effectPlot??before;
        if(before.Width!=after.Width || before.Height!=after.Height)return;
        var display=monitor;
        var rgb=selectedDocument?.WorkingSpace??RgbSpace.Srgb;
        var root=new DockPanel{Margin=new Thickness(16)};
        var win=SceneDialog("光效工作台 · 审片助手   /   预览采样",1080,810,root);
        var head=new StackPanel();
        DockPanel.SetDock(head,Dock.Top);
        root.Children.Add(head);
        var caption=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,4,2,10)};
        head.Children.Add(caption);
        var tools=new WrapPanel();
        head.Children.Add(tools);
        var photo=new Image{Stretch=Stretch.Uniform};
        var viewport=new Grid{ClipToBounds=true,Margin=new Thickness(0,10,0,0)};
        viewport.Children.Add(photo);
        root.Children.Add(viewport);
        var zoomView=new ScaleTransform(1,1);
        photo.RenderTransform=zoomView;
        viewport.MouseWheel+=(_,args)=>{
            var point=args.GetPosition(photo);
            double next=Math.Clamp(zoomView.ScaleX*(args.Delta>0?1.3:1/1.3),1,8);
            if(next>1){
                var pointer=args.GetPosition(viewport);
                zoomView.CenterX=(point.X*next-pointer.X)/(next-1);
                zoomView.CenterY=(point.Y*next-pointer.Y)/(next-1);
            }
            zoomView.ScaleX=zoomView.ScaleY=next;
            args.Handled=true;
        };
        try{
            var result=await Task.Run(()=>{
                var normal=rgb.ForMonitor(after.Pixels,after.Width,after.Height,display).ToArray();
                var mark=normal.ToArray();
                int high=0,low=0;
                for(int i=0;i<mark.Length;i+=3){
                    static bool High(ushort[] p,int i)=>p[i]==65535 || p[i+1]==65535 || p[i+2]==65535;
                    static bool Low(ushort[] p,int i)=>(p[i]|p[i+1]|p[i+2])==0;
                    if(High(after.Pixels,i)&&!High(before.Pixels,i)){
                        high++;mark[i]=65535;mark[i+1]=4000;mark[i+2]=9000;
                    }else if(Low(after.Pixels,i)&&!Low(before.Pixels,i)){
                        low++;mark[i]=0;mark[i+1]=46000;mark[i+2]=65535;
                    }
                }
                BitmapSource ImageOf(ushort[] p)=>MakeBitmap(p,after.Width,after.Height,false);
                return (marked:ImageOf(mark),normal:ImageOf(normal),high,low);
            });
            if(item!=Selected || after!=(effectPlot??inputPlot) || !IsLoaded)return;
            string End(int i)=>$"{(double)before.Clipping[i]/before.Count:P2} → {(double)after.Clipping[i]/after.Count:P2}";
            caption.Text=$"原图 → 效果　任一通道到顶 {End(4)}　全黑 {End(0)}\n红色标出新增高光触顶 {result.high:N0} 像素，蓝色标出新增全黑 {result.low:N0} 像素。\n预览 {after.Width} × {after.Height}，请关注脸、假发和衣服。舞台灯和背景可能有意保留纯色，标记不会导出。";
            var sourceImage=monitorOriginal??original;
            ImageSource? chosen=result.marked;
            void Add(string label,ImageSource? source){
                var b=new Button{Content=label,Margin=new Thickness(2)};
                b.Click+=(_,_)=>photo.Source=chosen=source;tools.Children.Add(b);
            }
            Add("新增风险",result.marked);Add("效果",result.normal);Add("原图",sourceImage);
            var fit=new Button{Content="适屏",Margin=new Thickness(2)};
            fit.Click+=(_,_)=>zoomView.ScaleX=zoomView.ScaleY=1;
            tools.Children.Add(fit);
            tools.Children.Add(new TextBlock{Text="滚轮放大 · 按住空格看原图 · Esc 关闭",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)});
            win.PreviewKeyDown+=(_,args)=>{
                if(args.Key==System.Windows.Input.Key.Space){photo.Source=sourceImage;args.Handled=true;}
                if(args.Key==System.Windows.Input.Key.Escape){args.Handled=true;win.Close();}
            };
            win.PreviewKeyUp+=(_,args)=>{
                if(args.Key==System.Windows.Input.Key.Space){photo.Source=chosen;args.Handled=true;}
            };
            win.Deactivated+=(_,_)=>photo.Source=chosen;
            photo.Source=chosen;
            win.ShowDialog();
        }catch(Exception ex){StatusLabel.Text="审片暂不可用 · "+ex.Message;}
    }
}
