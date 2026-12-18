using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private static readonly string[] Services=["OpenAI","Google Gemini","阿里云百炼 · 千问","自定义 · OpenAI 图片编辑协议"];
    private static readonly string[] DefaultModels=["gpt-image-1.5","gemini-2.5-flash-image","qwen-image-2.0-pro",""];
    private static readonly string[] DefaultUrls=["https://api.openai.com/v1/images/edits",
        "https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent",
        "https://{工作空间ID}.cn-beijing.maas.aliyuncs.com/api/v1/services/aigc/multimodal-generation/generation",""];
    private sealed record ApiProfile(string Url,string Model,string Key);
    private static string ServicePath=>Path.Combine(PresetLibrary.Home,"api-choice.txt");
    private static int LastService()
    {
        try{if(int.TryParse(File.ReadAllText(ServicePath),out int index)&&index>=0&&index<Services.Length)return index;}
        catch(IOException){} catch(UnauthorizedAccessException){}
        return 0;
    }
    private int lastService=LastService();
    private CloudEdit? ApiDialog(Window owner,bool send)
    {
        var win=new Window{Title=send?"API 整图编辑":"管理 AI 接口",Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=556,Height=Math.Min(620,SystemParameters.WorkArea.Height-30),Background=(Brush)FindResource("Panel"),Foreground=Brushes.White};
        win.Resources.MergedDictionaries.Add(Resources);var pane=new StackPanel{Margin=new Thickness(23,16,23,18)};
        win.Content=new ScrollViewer{Content=pane,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        TextBlock Help(string text){
            var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,9,0,6),Foreground=Brushes.Gainsboro};
            pane.Children.Add(t);return t;
        }
        Help("选择服务");
        var pick=new ComboBox{ItemsSource=Services,MinHeight=32};pane.Children.Add(pick);
        Help("模型名称");
        var model=new TextBox{MinHeight=32};pane.Children.Add(model);
        var address=Help("接口完整地址");
        var url=new TextBox{TextWrapping=TextWrapping.Wrap,MinHeight=45};pane.Children.Add(url);
        Help("API Key · 仅发给上面的服务");
        var key=new PasswordBox{MinHeight=32,Padding=new Thickness(5),Background=Brushes.White,Foreground=Brushes.Black};pane.Children.Add(key);
        var remember=new CheckBox{Content="用当前 Windows 账户加密保存此配置",Margin=new Thickness(0,12,0,0)};
        pane.Children.Add(remember);
        Help(send?"每次生成 1 张。发送所选底图、启用的参考图和提示词。返回尺寸由服务商决定。比例略有差异时会居中裁切。本地种子、队列和自动超分不参与。":"这里仅管理 API。日常修图和本地生成保持原样。不同服务分别保存，修改地址需重填密钥。");
        var note=Help("");note.Foreground=Brushes.Orange;
        var actions=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
        pane.Children.Add(actions);
        string FileFor(int i)=>Path.Combine(PresetLibrary.Home,$"api-{i}.bin");
        void LoadSlot(){
            int i=pick.SelectedIndex;
            url.IsReadOnly=i<2;
            address.Text=i==2?"接口完整地址 · 替换工作空间 ID，按需更改地域":i==3?"完整编辑地址 · HTTPS 或本机 HTTP":"官方接口";
            url.Text=DefaultUrls[i];model.Text=DefaultModels[i];key.Clear();remember.IsChecked=!send;note.Text="";
            try{
                if(!File.Exists(FileFor(i)))return;
                var data=ProtectedData.Unprotect(File.ReadAllBytes(FileFor(i)),BitConverter.GetBytes(i),DataProtectionScope.CurrentUser);
                var p=JsonSerializer.Deserialize<ApiProfile>(data)!;
                if(i>=2)url.Text=p.Url;
                model.Text=p.Model;key.Password=p.Key;remember.IsChecked=true;
            }catch{note.Text="旧配置无法解密，请重新填写。";}
        }
        url.TextChanged+=(_,_)=>key.Clear();
        pick.SelectionChanged+=(_,_)=>LoadSlot();
        pick.SelectedIndex=lastService;
        CloudEdit? answer=null;
        void Add(string label,Action click){
            var b=new Button{Content=label,Margin=new Thickness(2),MinHeight=35};
            b.Click+=(_,_)=>click();actions.Children.Add(b);
        }
        Add("清除配置",()=>{
            try{File.Delete(FileFor(pick.SelectedIndex));LoadSlot();note.Text="已清除此服务的本机配置。";}
            catch{note.Text="无法清除，请检查目录权限。";}
        });
        Add("取消",()=>win.DialogResult=false);
        Add(send?"下一步 · 确认":"保存",()=>{
            int i=pick.SelectedIndex;
            string m=model.Text.Trim(),k=key.Password.Trim(),u=url.Text.Trim();
            if(m.Length==0||m.Length>128||!Regex.IsMatch(m,@"^[a-zA-Z0-9._:/-]+$")||i==1&&m.Contains('/'))
            {note.Text="请输入有效的模型名称。";return;}
            string endpoint=u.Replace("{model}",Uri.EscapeDataString(m));
            if(endpoint.Contains('{')||!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||
                !(uri.Scheme=="https"||i==3&&uri.IsLoopback&&uri.Scheme=="http")||
                uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||
                i==2&&!(uri.Host.EndsWith(".aliyuncs.com",StringComparison.OrdinalIgnoreCase)))
            {note.Text="请填写有效地址，不能包含密钥、查询参数或占位符。";return;}
            if((k.Length==0&&!(i==3&&uri.IsLoopback))||k.Any(char.IsWhiteSpace)){note.Text="请填写有效密钥。";return;}
            try{
                var f=FileFor(i);
                if(remember.IsChecked==true){
                    Directory.CreateDirectory(PresetLibrary.Home);
                    var bytes=JsonSerializer.SerializeToUtf8Bytes(new ApiProfile(u,m,k));
                    File.WriteAllBytes(f,ProtectedData.Protect(bytes,BitConverter.GetBytes(i),DataProtectionScope.CurrentUser));
                    File.WriteAllText(ServicePath,i.ToString());
                }else if(!send){note.Text="保存配置需勾选加密保存。也可以在合成页单次使用。";return;}
            }catch{note.Text="无法加密保存，请检查账户权限。";return;}
            lastService=i;
            answer=new(i,uri,m,k);win.DialogResult=true;
        });
        win.ShowDialog();return answer;
    }

    private async Task EditViaApi()
    {
        if(compositeJob!=null||EditingScene is not {} d||Selected is not {} item||!sceneInputs.IsEnabled)return;
        if(d.Mode!=5){MessageBox.Show(this,"请切换到整图编辑，或通过「自由涂选」使用 API 局部重绘。");return;}
        if(string.IsNullOrWhiteSpace(d.Prompt)&&!Guided(d)){scenePrompt.Focus();sceneHint.Text="先写下要修改的内容。";return;}
        var api=ApiDialog(this,true);
        if(api==null||item!=Selected||d.Mode!=5||!sceneInputs.IsEnabled)return;
        int n=1+(Guided(d)&&d.Reference!=null?1:0)+(Guided(d)&&d.Second!=null?1:0);
        if(MessageBox.Show(this,$"将向 {api.Endpoint.GetLeftPart(UriPartial.Authority)} 发送 {n} 张图片副本和提示词。\n模型  {api.Model}\n生成 1 张，可能收费。取消后服务商可能继续处理。确认发送？",
            "确认本次 API 编辑",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
            await GenerateScene(false,cloud:api);
    }
}
