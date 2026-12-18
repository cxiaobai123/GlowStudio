using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private Task PickReference()
    {
        var dialog=new OpenFileDialog {Title="选择背景参考图",Filter="图片|*.jpg;*.jpeg;*.png;*.tiff;*.tif;*.webp;*.bmp;*.psd;*.heic;*.avif"};
        return dialog.ShowDialog(this)==true ? ReadReference(dialog.FileName) : Task.CompletedTask;
    }

    private Task PickSecondGuide()
    {
        var pick=new OpenFileDialog{Title="选择第二张参考图 · 图 3",Filter="图片|*.jpg;*.jpeg;*.png;*.tiff;*.tif;*.webp;*.bmp;*.psd;*.heic;*.avif"};
        return pick.ShowDialog(this)==true?ReadReference(pick.FileName,true):Task.CompletedTask;
    }

    private void ShowReference(SceneDraft d)
    {
        roleA.SelectedIndex=d.GuideRoleA;
        roleB.SelectedIndex=d.GuideRoleB;
        roleB.Visibility=d.Second!=null && Guided(d)?Visibility.Visible:Visibility.Collapsed;
        secondGuide.Content=d.Second==null?"添加第二张参考图…":"图 3 · "+d.SecondName;
        clearGuide.Visibility=d.Second==null || d.Mode is not (5 or 7)?Visibility.Collapsed:Visibility.Visible;
        if(d.Reference==null) { referenceDrop.Content="拖入参考图或点击选择"; return; }
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        row.Children.Add(new Image {Source=SmallPlate(d.Reference),Height=65,Width=78,Stretch=Stretch.Uniform});
        row.Children.Add(new TextBlock {Text=d.FileName,TextTrimming=TextTrimming.CharacterEllipsis,
            MaxWidth=145,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6)});
        referenceDrop.Content=row;
    }

    private async Task ReadReference(string path,bool second=false)
    {
        if(EditingScene is not { } d || Selected is not { } item || !sceneInputs.IsEnabled) return;
        using var request=StartScene("正在读取背景并解析 ICC…");
        try
        {
            var plate=await Task.Run(()=>
            {
                var doc=TiffDocument.OpenCopy(path);
                var p=doc.MakePreview(4096);
                return new ScenePlate(p.Pixels,p.Width,p.Height,doc.WorkingSpace);
            });
            if(request.IsCancellationRequested || item!=Selected) return;
            if(second){d.Second=plate;d.SecondName=Path.GetFileName(path);}
            else {d.Reference=plate;d.FileName=Path.GetFileName(path);}
            ShowReference(d);
            sceneHint.Text=second?"图 3 已加载。可分别选择图 2、图 3 的用途。":Guided(d)?"参考图已就绪。它将作为图 2，按下方指定用途参考。":"已加载参考图。可以直接使用，或生成新版本。";
            UpdateRound();
        }
        catch(Exception ex){if(!request.IsCancellationRequested) sceneHint.Text=ex.Message;}
        finally {FinishScene(request);}
    }

    private CancellationTokenSource StartScene(string message)
    {
        compositeJob=new CancellationTokenSource();
        timeline.IsEnabled=advancedOptions.IsEnabled=false;
        SceneProgressLabel.Text=message;
        SceneProgress.Visibility=Visibility.Visible;
        SceneActivity.IsIndeterminate=true;
        SectionAmounts.Visibility=Visibility.Collapsed;
        sceneActions.IsEnabled=sceneOptions.IsEnabled=sceneInputs.IsEnabled=layerTools.IsEnabled=false;
        UpdateHistoryButtons();
        sceneHint.Text=message;
        sceneRun.Content="取消";
        UpdateControls();
        return compositeJob;
    }

    private void FinishScene(CancellationTokenSource request)
    {
        if(compositeJob!=request) return;
        compositeJob=null;
        timeline.IsEnabled=advancedOptions.IsEnabled=true;
        SceneActivity.IsIndeterminate=false;
        SceneProgress.Visibility=Visibility.Collapsed;
        SectionAmounts.Visibility=Visibility.Visible;
        sceneActions.IsEnabled=sceneOptions.IsEnabled=sceneInputs.IsEnabled=layerTools.IsEnabled=true;
        UpdateHistoryButtons();
        UpdateRound();
        if(request.IsCancellationRequested) sceneHint.Text="已取消，原有图层保留。";
        UpdateControls();
    }

    private void CancelComposite()
    {
        if(compositeJob is not { } job) return;
        job.Cancel();
        FinishScene(job);
    }

    private void CancelScene_Click(object sender,RoutedEventArgs e) => compositeJob?.Cancel();

    private async Task OpenVenueCleanup()
    {
        if (EditingScene is not { } draft || Selected is not { Regions:{ } region } item) return;
        if((draft.Engine==1 || draft.Resolution<3) && region.Layers.Any(l=>l.Visible && (l.Background || l.Target.Area==GlowArea.Whole)))
        {
            if(MessageBox.Show(this,"现有生成图层会挡住原场馆。隐藏换景和整图图层后继续清场？图层可随时重新显示。",
                "查看原场馆",MessageBoxButton.OKCancel)!=MessageBoxResult.OK) return;
            await SetLayers(region.Layers.Select(l=>l.Background || l.Target.Area==GlowArea.Whole ? l with {Visible=false} : l).ToArray());
            if(Selected!=item || postTab!=6) return;
        }
        if(draft.Subject>0 && region.Fix(RegionMask.CleanupKey) is {Active:true,Hero:>0} saved && saved.Hero!=draft.Subject)
        {
            if(MessageBox.Show(this,"红区草稿保护的是另一位主角。重新扫描并清空旧红区？","切换主角",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            item.Regions=region.SetFix(RegionMask.CleanupKey,PartFix.Empty);
            item.PartHistories.Remove(RegionMask.CleanupKey);
        }
        if (draft.Subject>0) item.LocalPerson=draft.Subject;
        else if (item.LocalPerson==0 && region.People>0) item.LocalPerson=region.CentralPerson();
        cleanPrompt.Text=string.IsNullOrWhiteSpace(draft.Prompt) ? DefaultCleanup : draft.Prompt;
        cleanEngine.SelectedIndex=draft.Engine;
        cleanSize.SelectedIndex=SizeRow(draft.Resolution);
        refineScene.IsChecked=draft.Engine!=1;
        rebuildScene.IsChecked=refineScene.IsChecked;
        ((RadioButton)ToolTabs.Children[4]).IsChecked=true;
        CompareEffect.IsChecked=true;
        if(!cleaning && Selected==item) await ToggleCleanup(true);
        if(cleaning && Selected==item && item.Regions is { } current && draft.Subject==0)
        {
            var fix=current.Fix(RegionMask.CleanupKey);
            SaveFix(fix with {Targets=[], Categories=fix.Categories & ~1});
        }
    }

    private static bool RequestsCleanup(string text)
    {
        string[] terms=["清场","去除路人","移除路人","去路人","清除路人","去杂","移除灯架","去除灯架","保留原场馆"];
        return terms.Any(term=>text.Contains(term)) || PromptLibrary.Value.Any(e=>
            (terms.Any(term=>e.Title.Contains(term)) || e.Title is "灯具与溢光清理" or "背景-场照去穿帮" or "背景-地面杂物清理")
            && text.Contains(e.Content));
    }

    private BatchItem? reviewingHero;
    private bool reviewOnly;
    private Button confirmHero=null!;
    private void ReviewVenue(BatchItem item,bool onlyMask)
    {
        if(item.Regions is not { } r) return;
        if(item.CompositeDraft.Subject>0) item.LocalPerson=item.CompositeDraft.Subject;
        ((RadioButton)ToolTabs.Children[4]).IsChecked=true;
        if(!CanEditProtection || Selected!=item || r.People==0) return;
        ChoosePart(GlowArea.Person);
        reviewingHero=item;
        reviewOnly=onlyMask;
        confirmHero.Content=onlyMask ? "完成 · 直接更新蒙版" : "确认保留绿色人物 · 开始清场";
        confirmHero.Visibility=Visibility.Visible;
        BeginFix(false);
        confirmHero.BringIntoView();
    }

    private async Task ConfirmHero()
    {
        if(Selected is not { } item || item!=reviewingHero || !fixing || activeBrush!=null) return;
        if(item.LocalArea!=GlowArea.Person || fixPreview==null || !fixPreview.Any(v=>v>127))
        {partHint.Text="请先选中要保护的人物。";return;}
        bool only=reviewOnly;
        if(!only) item.CompositeDraft.Subject=item.LocalPerson;
        else if(ActiveLayer is {Venue:true} layer && layer.Target.Owner>0 && layer.Target.Owner!=item.LocalPerson)
        {
            partHint.Text=$"本层保护的是人物 {layer.Target.Owner}。请切回此人修边，或退出后另选主角重新清场。";
            return;
        }
        EndFix();
        ((RadioButton)ToolTabs.Children[6]).IsChecked=true;
        if(!only && Selected==item) await GenerateScene(false,true);
    }

    private async Task GenerateScene(bool direct,bool confirmed=false,CloudEdit? cloud=null)
    {
        if(compositeJob is { } running) {running.Cancel();return;}
        if(EditingScene is not { } d || Selected is not { Regions:{ } region, CanInclude:true } item ||
            selectedDocument is not { } doc || cleanupRequest!=null) return;
        int mode=d.Mode;
        if(!direct && mode==6)
        {
            if(d.Restored?.Freehand==true) await OpenFreePaint();
            else await OpenVenueCleanup();
            return;
        }
        if(!direct && mode==0 && RequestsCleanup(d.Prompt)) sceneMode.SelectedIndex=mode=6;
        if(!direct && mode==6){await OpenVenueCleanup();return;}
        if(mode==5 && string.IsNullOrWhiteSpace(d.Prompt) && !Guided(d))
        {sceneHint.Text="先写想改什么，或点「填入清场描述」。";scenePrompt.Focus();return;}
        if(cloud==null && !direct && !string.IsNullOrWhiteSpace(seedBox.Text) && d.FixedSeed==null)
        {sceneHint.Text="种子请填 0 到 2147483642 的整数，也可以留空。";seedBox.Focus();return;}
        if(mode==7 && (region.People==0 || d.Subject<0))
        {sceneHint.Text="锁定主角需要人物选区。请先识别人物，或选择整图编辑。";return;}
        if(mode==7 && string.IsNullOrWhiteSpace(d.Prompt) && ScenePrompts[d.Preset]=="" && !Guided(d))
        {sceneHint.Text="请写下下一步想改什么，或选场景预设、加一张参考图。";scenePrompt.Focus();return;}
        if(mode==4 && !confirmed)
        {
            if(region.People==0){sceneHint.Text="没识别出主角。请选择局部清场手涂，或整图编辑。";return;}
            if(d.Subject>0){ ReviewVenue(item,false);return; }
            if(MessageBox.Show(this,"保留所有已识别的人物，包括可能的路人。继续吗？","确认人物",MessageBoxButton.OKCancel)!=MessageBoxResult.OK) return;
        }
        if(mode==0 && string.IsNullOrWhiteSpace(d.Prompt) && ScenePrompts[d.Preset]=="")
        {sceneHint.Text="请先选新场景或写清要换成什么背景。原场馆清场无需指定新背景。";return;}
        if((direct || mode is 1 or 3 || Guided(d)) && d.Reference==null){sceneHint.Text="请先拖入背景参考图。";return;}
        var target=mode==5 ? new PartKey(0,GlowArea.Whole) : mode==2 ? item.CurrentPart : new PartKey(d.Subject,GlowArea.Background);
        int count=direct || cloud!=null?1:d.Count;
        string label=mode==5 ? "整图编辑" : mode==2 ? "重绘 · "+PartName(target) : (direct?"参考背景":mode==3?"扩展背景":"生成背景")+" · "+PersonName(target.Owner);
        if(mode==4) label="原场馆清场 · "+PersonName(target.Owner);
        if(mode==7) label="继续合成 · "+PersonName(target.Owner);
        bool flux=d.Engine==2,qwen=d.Engine!=1;
        var restored=d.Restored is {} old && old.Engine==d.Engine && old.Resolution==d.Resolution?old:null;
        int resolution=restored is {Edge:>=512 and <=4096}?restored.Edge:SceneEdge(d.Resolution);
        int context=restored is {Context:>=5 and <=80}?restored.Context:preferences.Context;
        double cfg=restored is {Cfg:>=1 and <=8}?restored.Cfg:preferences.FluxCfg/10d;
        bool exact=qwen && !direct && d.Resolution>=3;
        string model=cloud!=null?"API · "+cloud.Model:flux?"FLUX.2 Klein 4B Base":qwen?"Qwen-Image 2.1":"RealVisXL";
        if(!direct) label+=" · "+model;
        if(!direct && cloud==null && mode==5 && !File.Exists(Path.Combine(SceneWorker.Home,".venv","Scripts","python.exe")))
        {
            if(MessageBox.Show(this,"尚未配置本地 ComfyUI。可以在设置 → AI 模型中选择安装目录。现在打开 API 整图编辑？打开后会先询问，不会直接上传。",
                "选择生成方式",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                await EditViaApi();
            return;
        }
        var hand=item.GetProtectionMask();
        var before=SceneState.Capture(item);
        string input=InputName(region,d);
        bool guided=Guided(d), edit=mode is 4 or 5 or 7;
        bool first=qwen && mode is 4 or 5 && !region.Layers.Any(l=>l.Visible && (l.Venue || l.Target.Area==GlowArea.Whole));
        int seed=d.FixedSeed??(first?42:Random.Shared.Next(1,int.MaxValue-5));
        var recipe=direct ? null : new SceneRecipe(mode,d.Engine,d.Resolution,restored is {Steps:>=1 and <=80}?restored.Steps:flux?preferences.FluxSteps:!qwen?24:edit && d.Fast?14:preferences.QwenSteps,seed,
            input,d.Prompt,SceneDescription(d),guided || mode is 1 or 3 ? d.FileName:"",d.Preset,d.Variation,d.FromOriginal,resolution,cfg,context);
        bool texture=preferences.ProtectTexture,background=cloud==null && !direct && queueSwitch.IsChecked==true;
        _=SaveRecovery([item]);
        var plan=new QueuePlan(0,label,recipe,target,Texture:texture);
        if(background){
            try{EnqueueAi(item,label+" · "+resolution+" · "+count+" 张"+(recipe?.Request is {Length:>0} title?"\n"+title.ReplaceLineEndings(" ")[..Math.Min(36,title.ReplaceLineEndings(" ").Length)]:""),before,plan);}
            catch(Exception ex){sceneHint.Text=ex.Message;}
            return;
        }
        using var request=StartScene(direct?"正在合成参考图…":$"{model} · {input} · 生成 {count} 张。切图或切工具会取消。");
        var progress=new Progress<string>(message=>{if(compositeJob==request) SceneProgressLabel.Text=sceneHint.Text=message;});
        var token=request.Token;
        try{
            var receive=await RunPlan(item,doc,before,plan,token,progress,cloud);
            token.ThrowIfCancellationRequested();
            FinishScene(request);
            if(Selected==item && item.Regions==region) await receive();
        }
        catch(Exception) when(token.IsCancellationRequested) { }
        catch(Exception ex)
        {
            GlowLog.Write("scene.generate",error:ex);
            if(item==Selected) sceneHint.Text="合成未完成。"+ex.Message;
        }
        finally {FinishScene(request);}
    }

    private const string DefaultCleanup="清除背景路人、摄影灯架、柔光箱和线缆，保留前景主角的面容、假发、衣服、鞋子、道具及脚下投影。按原图补齐原场馆墙面和地砖，固定灯具、展馆编号、透视、构图、曝光和色调保持原样。";

    private static ushort[] ReferenceFrame(ScenePlate source,int w,int h,bool extend,byte[] mask,CancellationToken token)
    {
        int sw=source.Width,sh=source.Height;
        var display=source.Space.ForAi(source.Pixels,sw,sh,token);
        var result=new ushort[checked(w*h*3)];
        float scale=extend?Math.Max(sw/(float)w,sh/(float)h):Math.Min(sw/(float)w,sh/(float)h);
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int sx=(int)Math.Floor((x+.5-w*.5)*scale+sw*.5),sy=(int)Math.Floor((y+.5-h*.5)*scale+sh*.5);
            int p=y*w+x;
            mask[p]=(byte)(sx<0 || sx>=sw || sy<0 || sy>=sh ? 255:0);
            int from=(Mirror(sy,sh)*sw+Mirror(sx,sw))*3;
            for(int c=0;c<3;c++) result[3*p+c]=display[from+c];
        }
        return result;
        static int Mirror(int v,int length)
        {
            v=(v%(2*length)+2*length)%(2*length);
            return v<length?v:2*length-v-1;
        }
    }
}
