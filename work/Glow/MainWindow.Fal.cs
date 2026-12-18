using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private CloudEdit? FalDialog(Window owner,string operation="",string upload="")
    {
        bool manage=operation.Length==0;
        var path=Path.Combine(PresetLibrary.Home,"fal-key.bin");
        var win=new Window{Owner=owner,Title=manage?"管理 fal.ai 密钥":operation,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=495,
            SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height*.9,
            Background=Background,Foreground=Foreground,FontFamily=FontFamily,ShowInTaskbar=false};
        win.Resources.MergedDictionaries.Add(Resources);
        var panel=new StackPanel{Margin=new Thickness(22)};
        win.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        TextBlock Text(string text){
            var block=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,10)};
            panel.Children.Add(block);return block;
        }
        Text(manage?"人物蒙版、局部重绘和超分共用一个 fal.ai 密钥。无需安装 ComfyUI。":upload+"\n接收方为 fal.run。会产生服务费用，取消等待可能仍会计费。");
        Text("fal.ai API Key   ·   fal.ai/dashboard/keys");
        var key=new PasswordBox{MinHeight=34,Foreground=Brushes.Black,Background=Brushes.White,Padding=new Thickness(6)};
        panel.Children.Add(key);
        var save=new CheckBox{Content="用当前 Windows 账户加密保存",IsChecked=manage,Margin=new Thickness(0,10,0,5)};
        panel.Children.Add(save);
        var status=Text("");status.Foreground=Brushes.Orange;
        try{
            if(File.Exists(path)){
                key.Password=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
                save.IsChecked=true;
            }
        }catch{status.Text="无法读取旧密钥，请重新填写。";}
        var actions=new UniformGrid{Columns=3};panel.Children.Add(actions);
        CloudEdit? answer=null;
        void Add(string label,Action run){
            var b=new Button{Content=label,MinHeight=35,Margin=new Thickness(2)};
            b.Click+=(_,_)=>run();actions.Children.Add(b);
        }
        Add("清除密钥",()=>{
            try{File.Delete(path);key.Clear();status.Text="已清除本机密钥。";}
            catch{status.Text="无法删除配置。";}
        });
        Add("取消",()=>win.DialogResult=false);
        Add(manage?"保存":"确认发送",()=>{
            string secret=key.Password.Trim();
            if(secret.Length==0||secret.Any(c=>c<33||c>126)){status.Text="请填写有效的 fal 密钥，不含 Key 前缀。";return;}
            if(save.IsChecked==true)try{
                Directory.CreateDirectory(PresetLibrary.Home);
                File.WriteAllBytes(path,ProtectedData.Protect(Encoding.UTF8.GetBytes(secret),null,DataProtectionScope.CurrentUser));
            }catch{status.Text="无法保存到本机。";return;}
            else if(manage){status.Text="请勾选保存，或在具体工具中单次填写。";return;}
            answer=new CloudEdit(4,new Uri(CloudEdit.FalHost),operation,secret);
            win.DialogResult=true;
        });
        win.ShowDialog();return answer;
    }
}
