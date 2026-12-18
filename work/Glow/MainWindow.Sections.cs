using System.Windows;
using System.Windows.Controls;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly List<StackPanel> sectionPanels=[];
    private readonly List<GlideSlider> sectionSliders=[];

    private void InitializeSections()
    {
        void Add(string key,string name,string tip)
        {
            var panel=new StackPanel {Visibility=Visibility.Collapsed};
            SectionAmounts.Children.Add(panel);
            sectionPanels.Add(panel);
            sectionSliders.Add(SliderRow(panel,key,name,0,200,100,unit:"%",tip:tip));
        }
        Add("mixSpace","空间效果强度","只调整空间变形和光线效果，0% 保留路径和参数。");
        Add("mixLens","镜头效果强度","只调整镜头页的滤镜、颗粒、暗角和光晕。");
        Add("mixPortrait","人像精修强度","只调整磨皮、锐化、明暗和修饰，不改变选区。");
        Add("mixLocal","局部调节强度","只调整人物、背景与部位的局部调色和辉光。选区、保护笔迹和清场始终保留。");
        Add("mixColor","色彩调整强度","只调整色彩页的曝光和颜色，不改变 AI 图层、ICC 或显示设置。");
        ShowSection(0);
    }

    private void ShowSection(int tab)
    {
        MasterAmount.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
        SceneMix.Visibility=tab==6?Visibility.Visible:Visibility.Collapsed;
        for(int i=0;i<sectionPanels.Count;i++)
            sectionPanels[i].Visibility=tab==i+1?Visibility.Visible:Visibility.Collapsed;
        if(tab==6) SyncSceneGlow();
    }

    private SectionMix ReadSectionMix()
    {
        double? Read(int i)=>sectionSliders[i].Value==100?null:sectionSliders[i].Value/100;
        return new(Read(0),Read(1),Read(2),Read(3),Read(4),V("fxFocus")==50?null:(int)V("fxFocus"));
    }

    private void SetSectionMix(SectionMix value)
    {
        Put("fxFocus",value.FxFocus??50);
        double?[] amounts=[value.Space,value.Lens,value.Portrait,value.Local,value.Color];
        for(int i=0;i<amounts.Length;i++) sectionSliders[i].Value=SectionMix.Level(amounts[i])*100;
    }

    private void SyncSceneGlow()
    {
        bool enabled=PresetAmountSlider.Value>0 && StrengthSlider.Value>0;
        SceneGlow.IsChecked=enabled;
        SceneGlowReadout.Text=enabled?$"{PresetAmountSlider.Value:0}%":"关闭";
    }

    private async void SceneGlow_Click(object sender,RoutedEventArgs args)
    {
        if(Selected is not { } item || Busy || loading || compositeJob!=null) {SyncSceneGlow();return;}
        var current=GetSettings();
        item.CompositeDraft.Remember([],(current.Strength,current.PresetAmount));
        UpdateHistoryButtons();
        CompareEffect.IsChecked=true;
        if(SceneGlow.IsChecked!=true)
        {
            item.LastGlowAmount=current.PresetAmount??1;
            PresetAmountSlider.Value=0;
        }
        else
        {
            double amount=current.PresetAmount>0?current.PresetAmount.Value:item.LastGlowAmount;
            if(current.Strength>0) PresetAmountSlider.Value=amount*100;
            else await ShowPreset(current with {PresetAmount=amount,Strength=PresetLibrary.Default.Strength});
        }
    }
}
