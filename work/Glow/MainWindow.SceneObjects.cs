using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private Task PickObjects()
    {
        if(Selected?.Regions is not {} r || original==null || !cleaning || freePainting) return Task.CompletedTask;
        var fix=r.Fix(RegionMask.CleanupKey);
        if(fix.Scene is not {} map)return Task.CompletedTask;
        var photo=monitorOriginal??original;
        var root=new DockPanel{Margin=new Thickness(16)};
        var win=SceneDialog("精准清场  /  勾选需要移除的区域",760,670,root);
        var footer=new WrapPanel();
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var note=new TextBlock{Text="只列出当前勾选类别中相连的区域。相连物体可能合并，仍可用画笔修正。近处人物在主面板单独选择。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,0,5,12)};
        DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
        var tiles=new WrapPanel();
        root.Children.Add(new ScrollViewer{Content=tiles,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        int w=r.Width,h=r.Height;
        var visited=new bool[map.Length];
        var objects=new List<(int[] group,Int32Rect bounds,int flags)>();
        for(int p=0;p<map.Length;p++){
            if(visited[p] || (map[p]&fix.Categories)==0 || (map[p]&16)!=0)continue;
            var group=new List<int>{p};visited[p]=true;
            int left=w,right=0,top=h,bottom=0,flags=0;
            for(int j=0;j<group.Count;j++){
                int id=group[j],x=id%w,y=id/w;
                left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
                flags|=map[id]&fix.Categories;
                for(int yy=Math.Max(0,y-1);yy<=Math.Min(y+1,h-1);yy++)
                for(int xx=Math.Max(0,x-1);xx<=Math.Min(x+1,w-1);xx++){
                    int k=yy*w+xx;
                    if(visited[k] || (map[k]&16)!=0 || (map[k]&map[id]&fix.Categories)==0)continue;
                    visited[k]=true;group.Add(k);
                }
            }
            if(group.Count>=10)objects.Add((group.ToArray(),new(left,top,right-left+1,bottom-top+1),flags));
        }
        var rows=new List<(CheckBox toggle,int[] ids)>();
        foreach(var (group,b,flags) in objects.OrderByDescending(o=>o.group.Length).Take(100)){
            int x=Math.Max(0,(b.X-8)*photo.PixelWidth/w),y=Math.Max(0,(b.Y-8)*photo.PixelHeight/h);
            int end=Math.Min(photo.PixelWidth,(b.X+b.Width+8)*photo.PixelWidth/w);
            int bottom=Math.Min(photo.PixelHeight,(b.Y+b.Height+8)*photo.PixelHeight/h);
            var crop=new CroppedBitmap(photo,new(x,y,Math.Max(1,end-x),Math.Max(1,bottom-y)));
            var panel=new StackPanel();
            panel.Children.Add(new Image{Source=crop,Width=110,Height=96,Stretch=Stretch.Uniform});
            string label=(flags&2)!=0?"摄影器材":(flags&1)!=0?"远处路人":(flags&4)!=0?"杂物":"阴影";
            panel.Children.Add(new TextBlock{Text=$"{label} · {rows.Count+1}"});
            var check=new CheckBox{Content=panel,IsChecked=group.Any(i=>(map[i]&32)==0),Margin=new Thickness(6)};
            rows.Add((check,group));tiles.Children.Add(check);
        }
        if(rows.Count==0)note.Text="当前类别没有可分离的区域，请勾选其他类别或手涂。";
        else note.Text+=$"  已列出 {rows.Count} / {objects.Count} 处。";
        var only=new CheckBox{Content="仅处理这里勾选的区域",Margin=new Thickness(6),ToolTip="这次忽略近处人物和手绘笔迹，原选区可撤销恢复。"};
        footer.Children.Add(only);
        foreach(bool on in new[]{true,false})footer.Children.Add(ActionButton(on?"全选":"全不选",()=>{
            foreach(var row in rows)row.toggle.IsChecked=on;
            return Task.CompletedTask;
        }));
        footer.Children.Add(ActionButton("更新红区",()=>{win.DialogResult=true;return Task.CompletedTask;}));
        if(win.ShowDialog()==true && Selected?.Regions==r){
            var updated=(byte[])map.Clone();
            if(only.IsChecked==true)for(int i=0;i<updated.Length;i++)updated[i]|=32;
            foreach(var (box,ids) in rows)foreach(int i in ids)
                updated[i]=(byte)(box.IsChecked==true?map[i]&223:map[i]|32);
            showFix.IsChecked=true;
            SaveFix(only.IsChecked==true ? fix with {Scene=updated,Targets=[],Strokes=[]} : fix with {Scene=updated});
        }
        return Task.CompletedTask;
    }

    private void MarkContext(byte[] colors,byte[] mask,int w,int h)
    {
        int l=w,t=h,r=0,b=0;
        for(int i=0;i<mask.Length;i++){
            if(mask[i]==0 || displayedProtection?[i]==255)continue;
            int x=i%w,y=i/w;
            l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);
        }
        if(l>=r || t>=b)return;
        int pad=Math.Max((int)Math.Round(48d*w/Math.Max(1,selectedDocument?.Width??w)),Math.Max(r-l,b-t)*preferences.Context/100);
        l=Math.Max(0,l-pad);t=Math.Max(0,t-pad);r=Math.Min(w-1,r+pad);b=Math.Min(h-1,b+pad);
        void Gold(int x,int y){
            int i=4*(y*w+x);colors[i]=46;colors[i+1]=207;colors[i+2]=255;colors[i+3]=224;
        }
        for(int y=t;y<=b;y++){Gold(l,y);Gold(r,y);}
        for(int x=l;x<=r;x++){Gold(x,t);Gold(x,b);}
    }
}
