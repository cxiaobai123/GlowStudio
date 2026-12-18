using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly Expander lightingPanel=new(){Header="人物与环境 · 光影统一",Margin=new Thickness(1,5,1,4)};
    private readonly StackPanel lightingFields=new();
    private Button lightApply=null!,lightReset=null!;

    private void AddSceneLighting(Panel panel)
    {
        var content=new StackPanel();
        lightingPanel.Content=content;
        panel.Children.Add(lightingPanel);
        var actions=new UniformGrid{Columns=2};
        actions.Children.Add(lightApply=ActionButton("自动统一",AnalyzeLighting));
        actions.Children.Add(lightReset=ActionButton("移除本轮光影",()=>{
            if(ActiveLayer is {} l) ChangeLayer(l with {Relights=l.Relights?.Where(v=>v.Index!=l.LightIndex).ToArray()});
            return Task.CompletedTask;
        }));
        content.Children.Add(actions);
        content.Children.Add(new TextBlock{Text="按人物周围的明暗与色温补光。整图按候选重新识别人像，换景沿用主角蒙版。只调整本层，超分版本共享。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,4,2,4)});
        content.Children.Add(lightingFields);
        void Dial(string key,string label,int initial,Func<SceneLighting,float,SceneLighting> apply,int min=0)
        {
            var slider=SliderRow(lightingFields,"lightScene"+key,label,min,100,initial,unit:"%",recordSettings:false);
            slider.GestureStarted+=(_,_)=>layerGesture=false;
            slider.GestureCompleted+=(_,_)=>layerGesture=false;
            slider.ValueChanged+=(_,_)=>{
                if(EditingScene!=null && ActiveLayer is {} l && l.LightForChoice() is {} light)
                    ApplyLighting(l,apply(light,(float)slider.Value/100),false);
            };
        }
        Dial("mix","统一强度",65,(v,k)=>v with {Strength=k});
        Dial("lift","人物亮度",0,(v,k)=>v with {Lift=k},-100);
        Dial("warm","人物冷暖",0,(v,k)=>v with {Warmth=k},-100);
        Dial("spill","环境染色与轮廓补光",50,(v,k)=>v with {Spill=k});
        Dial("skin","肤色与面部保护",85,(v,k)=>v with {Skin=k});
    }

    private void SyncSceneLighting(SceneLayer layer)
    {
        bool can=layer.Crop==null && (layer.Background || layer.Target.Area==GlowArea.Whole);
        lightingPanel.Visibility=can?Visibility.Visible:Visibility.Collapsed;
        if(!can)return;
        var light=layer.LightForChoice();
        lightApply.Content=light==null?"自动统一光影":"恢复自动值";
        lightApply.IsEnabled=layer.Visible && layer.Amount>0;
        lightReset.IsEnabled=light!=null;
        lightingFields.Visibility=light==null?Visibility.Collapsed:Visibility.Visible;
        if(light==null)return;
        Put("lightScenemix",Math.Round(light.Strength*100));
        Put("lightScenelift",Math.Round(light.Lift*100));
        Put("lightScenewarm",Math.Round(light.Warmth*100));
        Put("lightScenespill",Math.Round(light.Spill*100));
        Put("lightSceneskin",Math.Round(light.Skin*100));
    }

    private void ApplyLighting(SceneLayer layer,SceneLighting light,bool sync)
    {
        var keep=(layer.Relights??[]).Where(v=>v.Index!=light.Index);
        ChangeLayer(layer with {Relights=[..keep,light]},sync);
    }

    private async Task AnalyzeLighting()
    {
        if(EditingScene==null || Selected is not {} item || ActiveLayer is not {} layer)return;
        int id=layer.LightIndex;
        if(layer.Background || layer.LightForChoice()!=null){
            var existing=layer.LightForChoice();
            ApplyLighting(layer,new(id,existing?.Width??0,existing?.Height??0,existing?.Person,existing?.Face),true);
            return;
        }
        var cloud=PartParser.Available?null:FalDialog(this,"API 人物蒙版 · 补光","发送当前候选的预览副本，分离人物与环境。");
        if(!PartParser.Available&&(cloud==null||Selected!=item||ActiveLayer!=layer))return;
        using var request=StartScene("正在分析当前候选的人物与环境光…");
        try
        {
            var token=request.Token;
            var plate=layer.Choices[id];
            var image=await Task.Run(()=>{
                var s=BuildDraft((plate.Pixels,plate.Width,plate.Height),1200);
                return MakeBitmap(plate.Space.ForAi(s.Pixels,s.Width,s.Height,token),s.Width,s.Height);
            },token);
            var parsed=cloud==null?await PartParser.Parse(image,token):await Task.Run(()=>cloud.Portrait(image,image.PixelWidth,image.PixelHeight,token),token);
            token.ThrowIfCancellationRequested();
            if(Selected!=item || ActiveLayer!=layer || postTab!=6)return;
            if(!parsed.Coverage.Any(v=>v>=128)){
                sceneHint.Text="当前候选没有识别出人物，原画面已保留。";
                return;
            }
            FinishScene(request);
            ApplyLighting(layer,new(id,parsed.Width,parsed.Height,parsed.Coverage,parsed.Face?.Coverage),true);
            sceneHint.Text="已按当前候选的人像补光。可微调明暗与染色，或移除本轮光影。";
        }
        catch(OperationCanceledException) when(request.IsCancellationRequested){}
        catch(Exception ex){GlowLog.Write("scene.light",error:ex);sceneHint.Text="人物分析未完成，保留当前候选。";}
        finally{FinishScene(request);}
    }
}
