using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;
public partial class MainWindow
{
    private static bool IsRunnerText(string? value)=>!string.IsNullOrWhiteSpace(value) &&
        PromptLibrary.Value.Any(e=>!string.IsNullOrWhiteSpace(e.Content) && value.Contains(e.Content.Trim(),StringComparison.Ordinal));
    private static StackPanel OriginTag(BitmapSource? logo)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        if(logo!=null)row.Children.Add(new Image{Source=logo,Width=19,Height=19,Margin=new Thickness(0,0,4,0)});
        row.Children.Add(new TextBlock{Text="像素起子  ",Foreground=Brushes.Turquoise,VerticalAlignment=VerticalAlignment.Center,FontSize=11});
        return row;
    }
    private static string PromptGroup(PromptEntry e)
    {
        string key=e.Title+" "+e.Category;
        foreach(var (group,patterns) in new (string,string)[]{
            ("漫展清场","清场|清除|穿帮|杂物|路人|灯架|去除|消除|清理"),("人像与妆容","人像|妆|脸|皮肤|五官|眼|唇|美颜|肤色|精修"),
            ("假发与服装","假发|头发|发丝|服装|衣|裙|布料"),("道具与材质","道具|质感|材质|金属|珠宝"),
            ("光影融合","溶图|融合|光影|光照|补光|轮廓光|阴影"),("舞台灯光","舞台|灯光"),
            ("城市夜景","夜|霓虹|街|城市"),("自然季节","雨|雪|自然|春|花|风景|水面"),
            ("古风幻想","古风|仙|幻想|武侠"),("创意特效","特效|魔法|粒子|辉光|火|发光"),
            ("摄影风格","电影|胶片|摄影|风格|调色|色调|镜头")})
            if(patterns.Split('|').Any(key.Contains))return group;
        return "整图通用";
    }
}
