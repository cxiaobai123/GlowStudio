using System.Windows;
using System.Windows.Controls;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private Panel sceneActions=null!;
    private static bool Guided(SceneDraft d) => d.Engine!=1 && d.Mode is 5 or 7 && d.UseGuide;

    private static string InputName(RegionMask region,SceneDraft d)
    {
        if(d.Mode==0) return "文字造景";
        if(d.Mode is 1 or 3) return "参考图 "+d.FileName;
        if(d.Mode==6) return "原片与局部修复";
        if(d.FromOriginal) return "原始照片";
        int n=region.Layers.Count(l=>l.Visible && l.Amount>0);
        if(n==0 && region.Repairs.Length==0) return "原始照片";
        return "当前合成"+(n>0?$" · {n} 个可见图层":"")+(region.Repairs.Length>0?" · 含局部清场":"");
    }

    private string SceneDescription(SceneDraft d)
    {
        bool zh=preferences.PromptLanguage==1 || preferences.PromptLanguage==0 && d.Engine==0, guide=Guided(d);
        string preset=d.Mode is 4 or 5 or 6 ? "" : ScenePrompts[d.Preset];
        string description=d.Prompt.Trim();
        if(description.Length==0 && !guide && d.Mode is 4 or 6)
            description=zh ? DefaultCleanup :
                "same photograph, preserve the central foreground subject, hall architecture, wall signs, perspective, floor and light, remove bystanders and photography equipment";
        if(d.Mode==2 && description=="" && preset=="")
            description=zh ? "只修复选区内的纹理和材质细节，保持颜色与原有明暗关系。" :
                "restore fine details, realistic material, same appearance and pose";
        if(d.Mode is 5 or 7 && description=="" && preset=="" && guide)
            description=zh?"依据分工编辑原照片。":"Apply the assigned references to image 1.";
        var request=string.Join(", ",new[]{preset,description}.Where(s=>s.Length>0));
        if(d.Mode==6) return request;
        if(guide) request+="\n"+ReferenceInstructions(d,zh);
        if(!zh)
        {
            string style="real location photography, cinematic natural lighting, detailed textures, realistic scale, ";
            if(d.Mode is 0 or 1 or 3) style+="unoccupied environment, open space in the center for a subject, eye level view, ";
            if(d.Mode==7) style+="edit the existing background, keep the foreground subject and framing intact, no bystanders or lighting stands, ";
            if(d.Engine==2 && d.Mode==2) style="Edit only the selected part, preserve the person, pose, surroundings and lighting. ";
            if(d.Mode==5)style="Edit the entire photograph coherently. Match key light, reflected color, contact shadows and depth of field. Unless explicitly requested, keep identity, natural skin, hair strands, pose and costume construction. ";
            return style+request;
        }
        string rule=d.Mode switch
        {
            0=>"生成真实摄影空景，中央预留人物站位，画面没有人、文字或摄影器材。",
            1=>"根据参考图重绘无人背景，保持透视和光照方向，中央预留人物站位。",
            2=>"仅按要求修饰指定部位，保持人物身份、姿势、构图及其余区域不变。",
            3=>"自然延伸中心画面，替换边缘镜像，按原透视延续结构、纹理与光线。",
            7=>"基于图 1 继续修图，只改指定的背景。保持前景主角的面容、假发丝、服装、道具、姿势、比例和构图。地面透视、脚底接触阴影、景深和主光方向应与人物一致。不要重新加入路人、灯架、柔光箱、水印或多余文字。",
            _=>"根据下面的要求直接编辑这张原始照片。未提及的部分保持原样，保持取景和视角。"
        };
        if(d.Mode==5) rule+="统一全图光源方向、环境反光、接触阴影和景深。除非明确要求改变，否则保留身份、五官、服装结构及假发发丝，肤色自然。";
        return rule+"输出不透明的真实照片。\n"+request;
    }

    private void UpdateRound()
    {
        if(Selected is not { Regions:{ } r } item) return;
        var d=item.CompositeDraft;
        continueRepair.Visibility=r.Repairs.Length>0 && d.Mode!=7 && !r.Layers.Any(l=>l.Visible && l.Amount>0)
            ? Visibility.Visible:Visibility.Collapsed;
        bool editable=d.Mode is 2 or 4 or 5 or 7;
        bool hasInput=r.Layers.Any(l=>l.Visible && l.Amount>0) || r.Repairs.Length>0;
        roundFields.Visibility=editable ? Visibility.Visible:Visibility.Collapsed;
        originalInput.Visibility=hasInput?Visibility.Visible:Visibility.Collapsed;
        inputSummary.Text="本轮底图   "+InputName(r,d)+(Guided(d)?" + 参考图":"");
        if(d.Restored!=null) inputSummary.Text+=" · 沿用历史生成参数";
        inputSummary.ToolTip="包含可见图层、选中的候选和局部清场。辉光、色彩、人像等调节保留在合成上方，不会重复送给 AI。";
        string prompt=SceneDescription(d);
        if(promptSummary.Text!=prompt) promptSummary.Text=prompt;
        if(compositeJob==null) sceneRun.Content=d.Mode switch
        {
            4=>"核对主角 · 可用画笔补选",5=>d.Rewriting>0?$"重做第 {d.Rewriting} 轮 · 保留旧版":
                hasInput && !d.FromOriginal?"本地 · 用当前画面生成下一轮":"本地 · 生成整图",
            6=>d.Restored?.Freehand==true?"查看手绘红区 · 继续重绘":"扫描路人和灯架 · 查看红区",7=>"生成下一轮 · 锁定主角",
            2=>"高清重绘选区 · "+PartName(item.CurrentPart), _=>"生成并预览"
        };
    }

    private void ShowRecipe(SceneLayer layer)
    {
        var plate=layer.Choices[layer.Choice];
        string size=$"{plate.Width} × {plate.Height}";
        roundSummary.Text=$"{(layer.Visible?"":"已隐藏 · ")}{size}   "+
            (plate.BaseChoice<0 ? $"候选 {layer.Choice+1}" : $"来自候选 {plate.BaseChoice+1} · {plate.VersionName}");
        continueRound.IsEnabled=Selected?.Regions?.Layers.Any(l=>l.Visible && l.Amount>0)==true;
        reusePrompt.IsEnabled=layer.Recipe!=null;
        reusePrompt.Content=layer.RoundId>0 && layer.RoundId!=Selected?.CompositeDraft.CurrentTurn
            ? $"改第 {layer.RoundId} 轮描述":"改这轮提示词";
        lastRound.Visibility=layer.Recipe!=null?Visibility.Visible:Visibility.Collapsed;
        if(layer.Recipe is not { } recipe) return;
        int seed=recipe.Seed+(plate.BaseChoice<0 ? layer.Choice:plate.BaseChoice);
        string parameters=recipe.Engine!=1?$"{SizeLabels[recipe.Resolution]} · ":"";
        if(recipe.Engine==2 && recipe.Cfg>0) parameters+=$"引导 {recipe.Cfg:0.0} · ";
        if(layer.Crop is {} box) parameters+=$"局部 {box.W} × {box.H} · ";
        recipeSummary.Text=(IsRunnerText(recipe.Request)?"【像素起子】 ":"")+$"{recipe.Input}"+(recipe.GuideName.Length>0?$" + {recipe.GuideName}":"")+
            $"\n{Engines[recipe.Engine]} · {parameters}{recipe.Steps} 步 · 种子 {seed}\n{recipe.Prompt}";
        recipeSummary.ScrollToHome();
    }

    private Task ContinueScene()
    {
        if(EditingScene is not { } d || Selected?.Regions is not { } r) return Task.CompletedTask;
        var lastBackground=r.Layers.LastOrDefault(l=>l.Background && l.Visible && l.Amount>0);
        int owner=lastBackground?.Target.Owner ?? d.Subject;
        d.Subject=owner>=0 && owner<=r.People ? owner:r.CentralPerson();
        d.Mode=5;
        d.Preset=0;
        d.FromOriginal=d.UseGuide=false;
        d.FixedSeed=null;
        d.Restored=null;
        d.Prompt="";
        LoadRound(d);
        sceneHint.Text="已接上当前画面。直接写下一步要求。需要锁定主角时选「改背景」。";
        return Task.CompletedTask;
    }

    private Task ReuseRecipe()
    {
        if(EditingScene is not { } d || ActiveLayer is not { Recipe:{ } recipe } layer) return Task.CompletedTask;
        var plate=layer.Choices[layer.Choice];
        d.Restored=recipe;
        d.Mode=recipe.Mode;
        if(layer.Background) d.Subject=layer.Target.Owner;
        d.Engine=recipe.Engine;
        d.Resolution=recipe.Resolution;
        d.Fast=recipe.Engine==0 && recipe.Steps==14;
        d.FixedSeed=Math.Min(int.MaxValue-5,recipe.Seed+(plate.BaseChoice<0 ? layer.Choice:plate.BaseChoice));
        d.FromOriginal=recipe.FromOriginal;
        d.UseGuide=recipe.GuideName.Length>0;
        d.Preset=recipe.Preset;
        d.Variation=recipe.Variation;
        d.Prompt=recipe.Request;
        LoadRound(d);
        sceneHint.Text=d.UseGuide && recipe.GuideName!=d.FileName ?
            $"请重新选参考图 {recipe.GuideName}。参数已恢复，底图按当前选择。":
            "已沿用描述、种子和生成参数。请确认本轮底图与蒙版，旧图层不会被替换。";
        return Task.CompletedTask;
    }

    private void LoadRound(SceneDraft d)
    {
        d.Results=false;
        if(Selected is { } current) SyncFlow(current);
        syncingScene=true;
        try
        {
            sceneMode.SelectedIndex=d.Mode;
            sceneHero.SelectedIndex=d.Mode==5?sceneHero.Items.Count-1:d.Subject;
            sceneEngine.SelectedIndex=d.Engine;
            sceneResolution.SelectedIndex=SizeRow(d.Resolution);
            sceneType.SelectedIndex=d.Preset;
            sceneCount.SelectedIndex=d.Count-1;
            ShowReference(d);
            originalInput.IsChecked=d.FromOriginal;
            useGuide.IsChecked=d.UseGuide;
            seedBox.Text=d.FixedSeed?.ToString()??"";
            quickVenue.IsChecked=d.Fast;
            scenePrompt.Text=d.Prompt;
            Put("sceneVariation",d.Variation*100);
        }
        finally {syncingScene=false;}
        SceneModeChanged();
        HighlightHero();
        CompareEffect.IsChecked=true;
        ToolScroll.ScrollToTop();
        scenePrompt.Focus();
        scenePrompt.CaretIndex=scenePrompt.Text.Length;
        scenePrompt.BringIntoView();
    }
}
