using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly TextBlock photoLabel=new(){Foreground=Brushes.Turquoise,Margin=new Thickness(3,7,3,3),TextWrapping=TextWrapping.Wrap};
    private static string[] MaterialBranches(SpaceEffect mode,string? id){
        if(id=="sprite")return ["原版素材","原版素材 · 放大","原版素材 · 聚散"];
        if(PhotoMotif.Own(mode,id))return ["自定义 · 标准","自定义 · 放大","自定义 · 聚散"];
        if(id=="draw")return Branches(mode);
        return mode switch{
            SpaceEffect.Pine=>["松枝散落","松枝斜飞","松枝流线"],
            SpaceEffect.Grass=>["弯曲草叶","细长草叶","混合草叶"],
            SpaceEffect.Daisy=>["大朵白菊","小花散落","混合雏菊"],
            SpaceEffect.Sunflower=>["双色葵花","宽瓣葵花","混合葵花"],
            SpaceEffect.Rose=>["干玫瑰落瓣","螺旋玫瑰","复瓣花冠"],
            SpaceEffect.Maple=>["秋日红枫","舒展宽叶","逆光金枫"],
            SpaceEffect.Sakura=>["单瓣飘落","整朵盛放","含苞初绽"],
            SpaceEffect.Snow=>["枝状雪晶","混合雪粒","片状雪晶"],
            SpaceEffect.Ice=>["实拍雪晶","六角冰枝","冰棱簇"],
            SpaceEffect.Butterfly=>["展翅蓝蝶","侧飞蓝蝶","眼纹翅背"],
            SpaceEffect.Ginkgo=>["金秋落叶","青翠扇叶","金叶逆光"],
            _=>Branches(mode)
        };
    }
    private void AddPhotoTools(Panel parent){
        parent.Children.Add(photoLabel);
        var bar=new UniformGrid{Columns=2};
        parent.Children.Add(bar);
        bar.Children.Add(ActionButton("自动匹配",()=>ChangeScene(ReadFxScene() with {Material=null})));
        bar.Children.Add(ActionButton("原版素材",()=>ChangeScene(ReadFxScene() with {Material="sprite"})));
        bar.Children.Add(ActionButton("程序绘制",()=>ChangeScene(ReadFxScene() with {Material="draw"})));
        bar.Children.Add(ActionButton("导入 PNG…",ImportMotifs));
        photoLabel.ToolTip="支持多个透明 PNG 随机混合。单击「换一组分布」重新洗牌。个人素材保存在本机。";
    }
    private async Task ImportMotifs(){
        var item=Selected;
        var mode=(SpaceEffect)spaceMode.SelectedIndex;
        var current=ReadSpace();
        if(item==null||mode<SpaceEffect.Snow)return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="添加本层的透明素材，可多选 1–16 张",Multiselect=true,Filter="透明 PNG|*.png"};
        if(dialog.ShowDialog(this)!=true)return;
        var paths=dialog.FileNames;
        if(paths.Length>16){MessageBox.Show(this,"每组最多 16 张，请重新选择。");return;}
        try{
            string key=await Task.Run(()=>PhotoMotif.Import(mode,paths));
            if(item!=Selected || ReadSpace()!=current){
                MessageBox.Show(this,"当前照片或特效已切换，未替换正在编辑的图层。");return;
            }
            await ChangeScene(ReadFxScene() with {Material=key});
        }catch(Exception ex){MessageBox.Show(this,"素材未应用。"+ex.Message);}
    }
}
