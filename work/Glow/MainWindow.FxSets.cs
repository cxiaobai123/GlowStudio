using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private sealed record FxSet(string Name,SpaceSettings Stack,bool Spatial,int? Focus=null)
    {
        public override string ToString()=>Name+"   ·   "+Stack.Layers().Count+" 层"+(Spatial?"   ◩":"");
    }
    private static string FxFolder=>Path.Combine(PresetLibrary.Home,"EffectSets");
    private static string FxFile(string name)=>Path.Combine(FxFolder,Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name.ToUpperInvariant())))+".json");
    private void AddFxSets(Panel host)
    {
        var select=Choice(host,"组合预设   ·   ◩ 含定位和蒙版",[]);
        var buttons=new UniformGrid{Columns=4};
        host.Children.Add(buttons);
        var status=new TextBlock{Foreground=Brushes.LightGray,TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(3)};
        host.Children.Add(status);
        void Reload(string? name){
            try{
                Directory.CreateDirectory(FxFolder);
                int skipped=0;
                var sets=new List<FxSet>();
                foreach(string file in Directory.GetFiles(FxFolder,"*.json").OrderByDescending(File.GetLastWriteTimeUtc)){
                    try{
                        var s=JsonSerializer.Deserialize<FxSet>(File.ReadAllText(file))!;
                        var layers=s.Stack.Layers();
                        if(string.IsNullOrWhiteSpace(s.Name)||s.Stack.Slot<0||s.Stack.Slot>=layers.Count ||
                            layers.Any(l=>!Enum.IsDefined(l.Mode)||l.Variant is <0 or >2))throw new InvalidDataException();
                        sets.Add(s);
                    }catch{skipped++;}
                }
                select.ItemsSource=sets;
                select.SelectedItem=sets.FirstOrDefault(s=>s.Name==name)??sets.FirstOrDefault();
                status.Text=skipped>0?$"跳过 {skipped} 个不可读预设":sets.Count==0?"叠好特效后点「保存」即可复用。":"套用替换特效组，追加保留原有图层。";
            }catch(Exception ex){status.Text=ex.Message;}
        }
        async Task Apply(bool add){
            if(select.SelectedItem is not FxSet preset)return;
            var stack=preset.Stack;
            if(add){
                var current=ReadSpace().Layers().Where(l=>l.Mode!=SpaceEffect.None).ToList();
                int index=current.Count+stack.Slot;
                current.AddRange(stack.Layers());
                stack=SpaceSettings.Pack(current,index);
            }
            var settings=GetSettings();
            // Appending layers keeps the existing group's focus.
            var mix=add || preset.Focus==null?settings.Mix:settings.Mix with {FxFocus=preset.Focus==50?null:Math.Clamp(preset.Focus.Value,0,100)};
            await ShowPreset(settings with {Space=stack,Mix=mix});
            status.Text="已"+(add?"追加":"套用")+" · "+preset.Name+"   可撤销";
        }
        void Save(){
            var stack=ReadSpace();
            if(!stack.Active){status.Text="请先开启至少一层特效。";return;}
            var root=new StackPanel{Margin=new Thickness(18)};
            var win=SceneDialog("保存特效组合",460,260,root);
            win.ResizeMode=ResizeMode.NoResize;
            root.Children.Add(new TextBlock{Text="组合名称   ·   同名保存时会询问是否覆盖"});
            var title=PromptBox(32);title.AcceptsReturn=false;title.MaxLength=64;
            root.Children.Add(title);
            var spatial=new CheckBox{Content="包含每层的位置、路径和手绘蒙版",Margin=new Thickness(0,12,0,8)};
            root.Children.Add(spatial);
            root.Children.Add(new TextBlock{Text="套用时恢复整组虚化，追加时沿用当前虚化。未勾选位置时居中套用。",TextWrapping=TextWrapping.Wrap});
            var ok=new Button{Content="保存组合",IsDefault=true,IsEnabled=false,Margin=new Thickness(0,12,0,0)};
            title.TextChanged+=(_,_)=>ok.IsEnabled=title.Text.Trim().Length>0;
            ok.Click+=(_,_)=>win.DialogResult=true;
            root.Children.Add(ok);
            win.Loaded+=(_,_)=>title.Focus();
            if(win.ShowDialog()!=true)return;
            string name=title.Text.Trim(),file=FxFile(name);
            if(File.Exists(file)&&MessageBox.Show(this,"覆盖已有组合「"+name+"」？","保存组合",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            bool include=spatial.IsChecked==true;
            var data=new FxSet(name,include?stack:stack.Neutral(),include,(int)V("fxFocus"));
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(FxFolder);
                File.WriteAllText(temp,JsonSerializer.Serialize(data));
                File.Move(temp,file,true);Reload(name);status.Text="已保存 · "+name;
            }catch(Exception ex){status.Text=ex.Message;}
            finally{FileSafety.DeleteTemporary(temp);}
        }
        buttons.Children.Add(ActionButton("套用",()=>Apply(false)));
        buttons.Children.Add(ActionButton("追加",()=>Apply(true)));
        buttons.Children.Add(ActionButton("保存",()=>{Save();return Task.CompletedTask;}));
        buttons.Children.Add(ActionButton("删除",()=>{
            if(select.SelectedItem is FxSet item && MessageBox.Show(this,"删除组合「"+item.Name+"」？当前画面保留。","删除预设",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes){
                try{File.Delete(FxFile(item.Name));Reload(null);}catch(Exception ex){status.Text=ex.Message;}
            }
            return Task.CompletedTask;
        }));
        Reload(null);
    }
}
