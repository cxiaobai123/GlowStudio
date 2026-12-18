using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private async Task PickDepthFocus(){
        if(Selected is not {} item || selectedDocument is not {} doc || original==null)return;
        var s=preview;
        var region=item.Regions;
        var hand=item.GetProtectionMask();
        var root=new DockPanel{Margin=new Thickness(14)};
        var win=SceneDialog("AI 深度图   /   当前特效层",1040,840,root);
        var text=new TextBlock{Text="正在本机估算整张照片的远近…",Margin=new Thickness(4,2,4,10),TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(text,Dock.Top);root.Children.Add(text);
        var bar=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        var toggle=new CheckBox{Content="对照照片",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9)};
        var auto=new Button{Content="自动对焦",Margin=new Thickness(4)};
        var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(4)};
        var apply=new Button{Content="应用焦点",IsEnabled=false,Margin=new Thickness(4),Style=(Style)FindResource("PrimaryButton")};
        bar.Children.Add(toggle);bar.Children.Add(auto);bar.Children.Add(cancel);bar.Children.Add(apply);
        var stage=new Canvas{Width=s.Width,Height=s.Height,Background=Brushes.Black,ClipToBounds=true};
        var image=new Image{Width=s.Width,Height=s.Height,Stretch=Stretch.Fill};
        stage.Children.Add(image);
        root.Children.Add(new Viewbox{Child=stage,Stretch=Stretch.Uniform});
        double size=Math.Max(s.Width,s.Height)*.04;
        var marker=new System.Windows.Shapes.Ellipse{Width=size,Height=size,Stroke=Brushes.Turquoise,StrokeThickness=size*.09,IsHitTestVisible=false};
        stage.Children.Add(marker);
        MaskPoint? point=ReadFxScene().Focus;
        void Mark(){
            marker.Visibility=point==null?Visibility.Hidden:Visibility.Visible;
            if(point is {} p){Canvas.SetLeft(marker,p.X*s.Width-size*.5);Canvas.SetTop(marker,p.Y*s.Height-size*.5);}
            text.Text="亮处近，暗处远。点选希望特效聚焦的位置。只改变本层特效，不改变照片本身。   "+(point==null?"自动对焦":"手动对焦");
        }
        using var job=new CancellationTokenSource();
        var token=job.Token;
        win.Closed+=(_,_)=>job.Cancel();
        auto.IsEnabled=false;
        win.Loaded+=async (_,_)=>{
            try{
                var pair=await Task.Run(()=>{
                    var mask=MaskRaster.Render(hand,s.Width,s.Height,cancellationToken:token);
                    var basis=PhotoEffects.PrepareBase(s.Pixels,s.Width,s.Height,region,doc.WorkingSpace,mask,token);
                    var map=PhotoDepth.Get(basis,s.Width,s.Height,doc.WorkingSpace,token);
                    var small=BuildDraft((basis,s.Width,s.Height),1300);
                    int w=small.Width,h=small.Height;
                    var gray=new byte[w*h];
                    for(int y=0;y<h;y++)for(int x=0;x<w;x++)gray[y*w+x]=(byte)(map.At((x+.5f)/w,(y+.5f)/h)*255);
                    var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,gray,w);bitmap.Freeze();
                    return (bitmap,photo:DisplayOriginal(small.Pixels,w,h,doc.WorkingSpace));
                },token);
                if(token.IsCancellationRequested)return;
                void Show()=>image.Source=toggle.IsChecked==true?pair.photo:pair.bitmap;
                toggle.Click+=(_,_)=>Show();Show();Mark();
                stage.MouseLeftButtonDown+=(_,e)=>{var p=e.GetPosition(stage);point=new(p.X/s.Width,p.Y/s.Height);Mark();};
                auto.IsEnabled=apply.IsEnabled=true;
            }catch(OperationCanceledException){}
            catch(Exception ex){text.Text=ex.Message;}
        };
        auto.Click+=(_,_)=>{point=null;Mark();};
        apply.Click+=(_,_)=>win.DialogResult=true;
        if(win.ShowDialog()==true && Selected==item){
            var current=ReadFxScene();
            await ChangeScene(current with {Focus=point,Depth=current.Depth==0?null:current.Depth});
        }
    }
}
