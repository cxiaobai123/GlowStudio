using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private CancellationTokenSource? compositeJob;
    private bool syncingScene, layerGesture;
    private readonly StackPanel sceneInputs = new(), layerTools = new(), backgroundTools = new(), refFields = new();
    private readonly UniformGrid sceneGallery = new() { Columns=4 };
    private readonly TextBlock sceneHint = new() { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(2,7,2,7) };
    private readonly TextBox scenePrompt = PromptBox(48);
    private Button maskLink=null!;
    private Button referenceDrop=null!, sceneRun=null!, sceneEye=null!, sceneRemove=null!;
    private readonly CheckBox moveBackground = new() { Content="在画布上拖动背景 · 自动留出移动空间",Margin=new Thickness(2,7,0,3) };
    private (Point Origin, SceneLayer Layer)? backdropDrag;
    private ComboBox sceneMode=null!, sceneType=null!, sceneHero=null!, sceneCount=null!, sceneLayers=null!, lightMode=null!;
    private ComboBox sceneEngine=null!, sceneResolution=null!;
    private readonly StackPanel sceneOptions=new();
    private readonly StackPanel heroFields=new(), presetFields=new(), roundFields=new();
    private readonly CheckBox useGuide=new(){Content="参考图分工 · 最多两张", Margin=new Thickness(2,5,0,4)};
    private readonly CheckBox originalInput=new(){Content="从原始照片重新开始", Margin=new Thickness(2,3,0,2)};
    private readonly TextBlock inputSummary=new(){TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(2,3,2,3)};
    private readonly TextBox seedBox=PromptBox(26);
    private Button secondGuide=null!,clearGuide=null!;
    private Button directReference=null!, reusePrompt=null!, continueRound=null!;
    private Button continueRepair=null!;
    private readonly TextBlock roundSummary=new(){TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(2,5,2,3)};
    private readonly TextBox promptSummary=PromptBox(50);
    private readonly TextBox recipeSummary=PromptBox(50);
    private readonly StackPanel lastRound=new();
    private readonly WrapPanel heroPhotos=new();
    private readonly CheckBox quickVenue=new(){Content="快速预览 · 14 步（精修默认 25 步）",Margin=new Thickness(2,6,0,4)};
    private readonly TextBlock engineHint = new() {TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(2,4,2,4)};
    private static readonly string[] Engines = ["Qwen-Image 2.1 · 标准版", "RealVisXL · 旧版","FLUX.2 Klein 4B Base"];
    private static readonly int[] SceneSizes = [1024,1280,768,4096,1280,1920,2560,3840,0];
    private int SceneEdge(int index)=>index==8?preferences.CustomEdge:SceneSizes[index];
    private readonly StackPanel creativeStrength = new();
    private static readonly string[] SceneNames = ["无预设 · 按描述生成","樱花庭院","雨夜霓虹","古堡长廊","海边落日","林间晨雾","保留氛围 · 自定义"];
    private static readonly string[] ScenePrompts = ["","Japanese garden, cherry blossoms, stone path, soft spring sunlight",
        "rainy downtown street at night, blue and pink neon reflections, wet pavement",
        "gothic castle cloister, arched windows, shafts of light, stone floor",
        "ocean sunset, wet beach, amber rim light","misty forest clearing, sunbeams, atmospheric depth",""];
    private SceneDraft? EditingScene => !syncingScene && postTab==6 && !loading && !Busy && compositeJob==null
        ? Selected?.CompositeDraft : null;
    private SceneLayer? ActiveLayer => Selected is { Regions: { } r } item &&
        (uint)item.CompositeDraft.Selected < r.Layers.Length ? r.Layers[item.CompositeDraft.Selected] : null;

    private StackPanel CreateComposite()
    {
        var panel=new StackPanel();
        sceneHint.Foreground=(Brush)FindResource("Accent");
        AddTimeline(panel);
        panel.Children.Add(sceneHint);
        panel.Children.Add(editFlow);
        var main=panel;
        panel=editFlow;
        panel.Children.Add(sceneInputs);
        sceneInputs.Children.Add(continueRepair=ActionButton("从局部清场结果继续合成 →",ContinueScene));
        continueRepair.Visibility=Visibility.Collapsed;
        var kinds=new UniformGrid{Columns=2,Margin=new Thickness(0,2,0,5)};
        sceneInputs.Children.Add(kinds);
        foreach(var (title,mode) in new[]{("整图编辑",5),("精准清场",6),("改背景",7),("局部高清重绘",2)})
        {
            var b=ActionButton(title,()=>{sceneMode.SelectedIndex=mode;return Task.CompletedTask;});
            taskButtons.Add(mode,b);
            kinds.Children.Add(b);
        }
        sceneInputs.Children.Add(freePaint=ActionButton("自由涂选 · 画哪里改哪里",OpenFreePaint));
        var modeBody=new StackPanel();
        sceneInputs.Children.Add(new Expander{Header="更多任务 · 参考图、局部、换景",Content=modeBody});
        sceneMode=Choice(modeBody,"处理方式",["自动造景 · 更换整个背景","参考图重绘","局部高清重绘 · 沿用蒙版","扩展参考图至原片比例","全背景重绘 · 保留主角","整图编辑 · 不锁人物","精准清场 · 只改红区","继续合成 · 锁定主角"]);
        sceneInputs.Children.Add(roundFields);
        inputSummary.Foreground=(Brush)FindResource("Muted");
        roundFields.Children.Add(inputSummary);
        roundFields.Children.Add(originalInput);
        originalInput.Click+=(_,_)=>{
            if(EditingScene is not { } d) return;
            d.FromOriginal=originalInput.IsChecked==true;
            UpdateRound();
        };
        sceneInputs.Children.Add(heroFields);
        sceneHero=Choice(heroFields,"保留人物",["自动推荐主角"]);
        heroFields.Children.Add(heroPhotos);
        sceneRun=ActionButton("生成并预览",()=>GenerateScene(false));
        sceneRun.Style=(Style)FindResource("PrimaryButton");
        sceneRun.ToolTip="Ctrl + Enter 开始本轮，Esc 取消。";
        sceneRun.Margin=new Thickness(1,8,1,6);
        panel.Children.Add(sceneOptions);
        var settings=new StackPanel();
        var modelDrawer=new Expander{Header="模型与精度",IsExpanded=true,Content=settings,Margin=new Thickness(1,4,1,4)};
        settings.Children.Add(quickVenue);
        quickVenue.Click+=(_,_)=>{if(EditingScene is { } d){d.Fast=quickVenue.IsChecked==true;d.Restored=null;UpdateRound();}};
        sceneEngine=Choice(settings,"本地生成模型",Engines);
        settings.Children.Add(engineHint);
        sceneResolution=Choice(settings,"生成尺寸 · 保持原图比例",OrderedSizes);
        sceneCount=Choice(settings,"候选数量",["1 张","2 张","3 张","4 张"]);
        settings.Children.Add(new TextBlock {Text="固定种子 · 留空自动选择",Style=(Style)FindResource("ParameterLabel")});
        seedBox.AcceptsReturn=false;
        seedBox.MaxLength=10;
        seedBox.MaxHeight=32;
        seedBox.ToolTip="输入 0 到 2147483642。多张候选会逐张加一。";
        settings.Children.Add(seedBox);
        seedBox.TextChanged+=(_,_)=>{
            if(EditingScene is { } draft)
                draft.FixedSeed=int.TryParse(seedBox.Text.Trim(),out int n) && n is >=0 and <=int.MaxValue-5?n:null;
        };
        settings.Children.Add(creativeStrength);
        sceneEngine.SelectionChanged+=(_,_)=>{
            if(EditingScene is not { } draft || sceneEngine.SelectedIndex<0) return;
            if(draft.Restored?.Freehand!=true || draft.Mode!=6) draft.Restored=null;
            draft.Engine=sceneEngine.SelectedIndex;
            UpdateEngineHint();
            UpdateRound();
        };
        sceneResolution.SelectionChanged+=(_,_)=>{
            if(EditingScene is { } draft && sceneResolution.SelectedIndex>=0) {draft.Resolution=SelectedSize(sceneResolution);if(draft.Restored?.Freehand!=true || draft.Mode!=6) draft.Restored=null;UpdateRound();}
            if(!syncingScene) UpdateEngineHint();
        };
        sceneOptions.Children.Add(useGuide);
        useGuide.Click+=(_,_)=>{
            if(EditingScene is not { } d) return;
            d.UseGuide=useGuide.IsChecked==true;
            UpdateEngineHint();
            UpdateRound();
        };
        sceneOptions.Children.Add(refFields);
        referenceDrop=ActionButton("拖入参考图或点击选择", PickReference);
        referenceDrop.MinHeight=60;
        referenceDrop.AllowDrop=true;
        refFields.Children.Add(referenceDrop);
        refFields.Children.Add(roleA=GuideRole(false));
        refFields.Children.Add(directReference=ActionButton("直接使用参考图 · 不重绘",()=>GenerateScene(true)));
        secondGuide=ActionButton("添加第二张参考图…",PickSecondGuide);
        refFields.Children.Add(secondGuide);
        refFields.Children.Add(roleB=GuideRole(true));
        clearGuide=ActionButton("移除第二张参考图",()=>{
            if(EditingScene is {} d){d.Second=null;d.SecondName="";ShowReference(d);UpdateRound();}
            return Task.CompletedTask;
        });
        refFields.Children.Add(clearGuide);
        sceneOptions.Children.Add(presetFields);
        sceneType=Choice(presetFields,"场景预设",SceneNames);
        sceneOptions.Children.Add(new TextBlock {Text="这轮希望改什么",Style=(Style)FindResource("ParameterLabel"),
            Margin=new Thickness(0,6,0,3)});
        scenePrompt.MinHeight=82;
        sceneOptions.Children.Add(scenePrompt);
        sceneOptions.Children.Add(DesignPanel());
        var shortcuts=new UniformGrid{Columns=2};
        shortcuts.Children.Add(ActionButton("填入清场描述",()=>{
            if(scenePrompt.Text.Trim().Length==0) scenePrompt.Text=DefaultCleanup;
            else if(!scenePrompt.Text.Contains(DefaultCleanup)) scenePrompt.AppendText(Environment.NewLine+DefaultCleanup);
            return Task.CompletedTask;
        }));
        shortcuts.Children.Add(ActionButton("清空描述",()=>{scenePrompt.SelectAll();scenePrompt.SelectedText="";return Task.CompletedTask;}));
        sceneOptions.Children.Add(shortcuts);
        GenerateDock.Children.Add(ActionButton("API 整图编辑…",EditViaApi));
        GenerateDock.Children.Add(queueSwitch);
        GenerateDock.Children.Add(sceneRun);
        editFlow.IsVisibleChanged += (_, _) =>
            GenerateDock.Visibility = editFlow.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        var advanced=new StackPanel();
        panel.Children.Add(new Expander{Header="更多提示词与描述",Content=advanced});
        advancedOptions=advanced;
        AddSceneWritingTools(advanced);
        AddPromptPicker(advanced,scenePrompt);
        promptSummary.IsReadOnly=true;
        advanced.Children.Add(new Expander{Header="查看将要发送的描述",Content=promptSummary});
        sceneOptions.Children.Insert(0,modelDrawer);
        var variation=SliderRow(creativeStrength,"sceneVariation","重绘幅度 %",5,95,45,recordSettings:false);
        variation.GestureStarted-=SettingGesture_Started;
        variation.GestureCompleted-=SettingGesture_Completed;
        variation.ValueChanged+=(_,_)=>{ if(EditingScene is { } d) d.Variation=variation.Value/100; };
        sceneMode.SelectionChanged+=async (_,_)=>{
            if(EditingScene is not { } d || sceneMode.SelectedIndex<0) return;
            d.Restored=null;
            d.Mode=sceneMode.SelectedIndex;
            if(d.Mode!=5 && Selected?.Regions?.Parsed!=true) await OpenComposite();
            else SceneModeChanged();
        };
        sceneType.SelectionChanged+=(_,_)=>{ if(EditingScene is { } d && sceneType.SelectedIndex>=0){d.Preset=sceneType.SelectedIndex;UpdateRound();} };
        sceneHero.SelectionChanged+=(_,_)=>{
            if(EditingScene is not { } d || sceneHero.SelectedIndex<0) return;
            if(sceneHero.SelectedIndex==sceneHero.Items.Count-1) sceneMode.SelectedIndex=5;
            else {
                d.Subject=sceneHero.SelectedIndex;
                if(d.Mode==5) sceneMode.SelectedIndex=6;
            }
            HighlightHero();
        };
        scenePrompt.TextChanged+=(_,_)=>{ if(EditingScene is { } d){d.Prompt=scenePrompt.Text;UpdateRound();} };
        sceneCount.SelectionChanged+=(_,_)=>{ if(EditingScene is { } d) d.Count=sceneCount.SelectedIndex+1; };
        var actions=new UniformGrid {Columns=2};
        actions.Children.Add(ActionButton("原图 / 效果",()=>
        {
            (CompareOriginal.IsChecked==true?CompareEffect:CompareOriginal).IsChecked=true;
            return Task.CompletedTask;
        }));
        actions.Children.Add(ActionButton("编辑人物蒙版",()=>
        {
            if(ActiveLayer is {Venue:true} layer && Selected is { } current)
            {
                if(layer.Painted!=null && !layer.LinkMask)
                {
                    if(MessageBox.Show(this,"本层使用生成时的独立蒙版。改为联动人物蒙版并编辑？可在图层管理中切回。","编辑蒙版",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return Task.CompletedTask;
                    ChangeLayer(layer with {LinkMask=true});
                }
                current.CompositeDraft.Subject=layer.Target.Owner;
                ReviewVenue(current,true);
            }
            else
            {
                if (Selected is { } item && item.CompositeDraft.Subject>0) item.LocalPerson=item.CompositeDraft.Subject;
                ((RadioButton)ToolTabs.Children[4]).IsChecked=true;
            }
            return Task.CompletedTask;
        }));
        sceneActions=actions;
        main.Children.Add(actions);
        panel=main;
        panel.Children.Add(layerTools);
        sceneLayers=Choice(layerTools,"图层 · 后加入的显示在上方",[]);
        sceneLayers.SelectionChanged+=(_,_)=>{
            if(EditingScene is not { } d || sceneLayers.SelectedIndex<0) return;
            d.Selected=sceneLayers.SelectedIndex;
            SyncLayers();
        };
        layerTools.Children.Add(sceneGallery);
        layerTools.Children.Add(roundSummary);
        var next=new UniformGrid{Columns=2};
        next.Children.Add(continueRound=ActionButton("继续修下一轮",ContinueScene));
        continueRound.Style=(Style)FindResource("PrimaryButton");
        next.Children.Add(reusePrompt=ActionButton("改这轮提示词",RewriteLayer));
        next.Children.Add(ActionButton("超分至 4K",SuperTo4K));
        next.Children.Add(ActionButton("超分设置…",()=>{
            superPanel.IsExpanded=true;
            superPanel.BringIntoView();
            return Task.CompletedTask;
        }));
        next.Children.Add(ActionButton("原寸对照",()=>{InspectOriginal_Click(this,new RoutedEventArgs());return Task.CompletedTask;}));
        next.Children.Add(ActionButton("保存工程",()=>SaveProject(false)));
        layerTools.Children.Add(next);
        recipeSummary.IsReadOnly=true;
        lastRound.Children.Add(new Expander {Header="本轮描述与参数",Content=recipeSummary,Margin=new Thickness(1,4,1,3)});
        layerTools.Children.Add(lastRound);
        AddSceneLighting(layerTools);
        AddSuperPanel(layerTools);
        var buttons=new UniformGrid{Columns=2};
        buttons.Children.Add(sceneEye=ActionButton("隐藏图层",()=>{ if(ActiveLayer is { } l) ChangeLayer(l with {Visible=!l.Visible});return Task.CompletedTask;}));
        buttons.Children.Add(sceneRemove=ActionButton("删除图层",DeleteLayer));
        buttons.Children.Add(ActionButton("移到上一层",()=>MoveLayer(1)));
        buttons.Children.Add(ActionButton("移到下一层",()=>MoveLayer(-1)));
        var fine=new StackPanel();
        layerTools.Children.Add(new Expander{Header="图层管理与精细调整",Content=fine});
        fine.Children.Add(buttons);
        fine.Children.Add(maskLink=ActionButton("联动当前蒙版",()=>{
            if(ActiveLayer is {} current)ChangeLayer(current with {LinkMask=!current.LinkMask});
            return Task.CompletedTask;
        }));
        Knob(layerTools,"mix","本层强度",100);
        Knob(fine,"faceLock","面部保护",100);
        fine.Children.Add(backgroundTools);
        backgroundTools.Children.Add(moveBackground);
        lightMode=Choice(backgroundTools,"光影融合",["背景适应原人物","人物融入新环境"]);
        lightMode.SelectionChanged+=(_,_)=>{if(EditingScene!=null && ActiveLayer is { } l) ChangeLayer(l with {Relight=lightMode.SelectedIndex==1});};
        Knob(backgroundTools,"depth","背景虚化",60);
        Knob(backgroundTools,"rim","环境包光",65);
        Knob(backgroundTools,"ground","脚下投影",55);
        var extra=AddMoreOptions(fine);
        fine.Children.Add(ActionButton("只复制本层参数到当前画面",ReuseRecipe));
        Knob(extra,"balance","色调匹配",75);
        Knob(extra,"texture","颗粒",65);
        Knob(extra,"restore","局部重绘 · 原片细节",30);
        Knob(extra,"scale","背景缩放",100,100,250);
        Knob(extra,"offsetX","背景水平位置",0,-100);
        Knob(extra,"offsetY","背景垂直位置",0,-100);
        return panel;
    }

    private void Knob(Panel panel,string name,string label,int start,int min=0,int max=100)
    {
        string key="scene"+name;
        var knob=SliderRow(panel,key,label+" %",min,max,start,recordSettings:false);
        knob.GestureStarted+=(_,_)=>layerGesture=false;
        knob.GestureCompleted+=(_,_)=>layerGesture=false;
        knob.ValueChanged+=(_,_)=>{
            if(EditingScene==null || ActiveLayer is not { } l) return;
            float f=(float)knob.Value/100;
            ChangeLayer(name switch {
                "mix"=>l with {Amount=f}, "faceLock"=>l with {FaceLock=f}, "depth"=>l with {Blur=f},
                "rim"=>l with {Wrap=f}, "ground"=>l with {Shadow=f}, "balance"=>l with {Match=f},
                "texture"=>l with {Grain=f}, "restore"=>l with {Detail=f}, "scale"=>l with {Scale=f},
                "offsetX"=>l with {X=f}, _=>l with {Y=f}
            },false);
        };
    }

    private void UpdateEngineHint()
    {
        bool flux=sceneEngine.SelectedIndex==2;
        bool qwen=sceneEngine.SelectedIndex!=1;
        int mode=sceneMode.SelectedIndex;
        quickVenue.Visibility=!flux && qwen && mode is 4 or 5 or 7 ? Visibility.Visible : Visibility.Collapsed;
        creativeStrength.Visibility=mode is 0 or 6 || (qwen && mode is 4 or 5 or 7) ? Visibility.Collapsed : Visibility.Visible;
        useGuide.Visibility=qwen && mode is 5 or 7 ? Visibility.Visible : Visibility.Collapsed;
        refFields.Visibility=mode is 1 or 3 || (useGuide.Visibility==Visibility.Visible && useGuide.IsChecked==true)
            ? Visibility.Visible : Visibility.Collapsed;
        directReference.Visibility=mode is 1 or 3?Visibility.Visible:Visibility.Collapsed;
        roleA.Visibility=mode is 5 or 7 && qwen?Visibility.Visible:Visibility.Collapsed;
        roleB.Visibility=roleA.Visibility==Visibility.Visible && Selected?.CompositeDraft.Second!=null?Visibility.Visible:Visibility.Collapsed;
        secondGuide.Visibility=mode is 5 or 7 && qwen?Visibility.Visible:Visibility.Collapsed;
        clearGuide.Visibility=secondGuide.Visibility==Visibility.Visible && Selected?.CompositeDraft.Second!=null?Visibility.Visible:Visibility.Collapsed;
        sceneResolution.IsEnabled=qwen;
        freePaint.Visibility=mode is 2 or 5?Visibility.Visible:Visibility.Collapsed;
        engineHint.Text=flux?$"FLUX.2 Base · {preferences.FluxSteps} 步 · 引导 {preferences.FluxCfg/10d:0.0}，建议使用英文描述。" : qwen ? "本机运行 · 公开许可限研究和评估，商用需另行授权。" : "旧版生成流程 · 建议用英文描述。";
        if(qwen && SelectedSize(sceneResolution)>=3 && selectedDocument is { } doc)
        {
            var (w,h)=GenerationGrid.Size(doc.Width,doc.Height,SceneEdge(SelectedSize(sceneResolution)));
            engineHint.Text+=mode==2?"\n将围绕当前选区裁取高清局部，仅写入选区。":$"\n预计候选 {w} × {h} px";
        }
        if(qwen && SelectedSize(sceneResolution) is 3 or 7) engineHint.Text+="\n4K 从原片构建，建议一次一张。显存不足时不会自动降清晰度。";
    }

    private void SceneModeChanged()
    {
        int mode=sceneMode.SelectedIndex;
        foreach(var (key,b) in taskButtons) b.BorderBrush=key==mode?(Brush)FindResource("Accent"):Brushes.Transparent;
        sceneActions.Visibility=mode==5 ? Visibility.Collapsed:Visibility.Visible;
        heroFields.Visibility=mode is 2 or 5 ? Visibility.Collapsed : Visibility.Visible;
        sceneHero.IsEnabled=mode!=2;
        if(Selected is { } current && sceneHero.Items.Count>1)
            sceneHero.SelectedIndex=mode==5 ? sceneHero.Items.Count-1 : current.CompositeDraft.Subject;
        presetFields.Visibility=mode is 4 or 5 or 6 ? Visibility.Collapsed:Visibility.Visible;
        sceneCount.IsEnabled=mode!=6;
        UpdateEngineHint();
        UpdateRound();
        sceneHint.Text=mode switch {
            2=>"在蒙版页选择人物、脸、衣服或头发。高清档仅改选区，已画的保护区域优先保留。",
            3=>"保留参考图中间区域，生成两侧或上下的空白。原片画幅不变。",
            1=>"拖图到下方框内。直接使用保留参考图，重绘会改变场景内容。",
            4=>"绿色主角保留，整个背景允许重绘。只改杂物请选择精准清场。",
            6=>"红色是要删除的部分。可单独处理路人或摄影器材。",
            5=>"本地模型可同时改变人物与背景。想保留人物，请用「继续合成」。",
            7=>"写下这轮想改的地方。锁定主角，背景可继续修改，也可以加入参考图。",
            _=>"造景会更换背景。去路人和灯架请选择「精准清场」。"
        };
    }

    private void HighlightHero()
    {
        foreach(Button b in heroPhotos.Children)
            b.BorderBrush=(int)b.Tag==sceneHero.SelectedIndex ? (Brush)FindResource("Accent") : Brushes.Transparent;
    }

    private void ShowPeople(RegionMask r)
    {
        heroPhotos.Children.Clear();
        if((monitorOriginal??original) is not { } photo || r.Owners is not { } ids || r.People==0) return;
        var bounds=Enumerable.Repeat(Int32Rect.Empty,r.People+1).ToArray();
        for(int p=0;p<ids.Length;p++)
        {
            int id=ids[p];
            if(id==0 || id>r.People) continue;
            int x=p%r.Width,y=p/r.Width;
            var box=bounds[id];
            if(box.IsEmpty) bounds[id]=new(x,y,1,1);
            else {
                int l=Math.Min(x,box.X);
                bounds[id]=new(l,box.Y,Math.Max(box.X+box.Width,x+1)-l,y-box.Y+1);
            }
        }
        for(int i=1;i<=r.People;i++)
        {
            var b=bounds[i];
            if(b.IsEmpty) continue;
            int id=i, x=b.X*photo.PixelWidth/r.Width, y=b.Y*photo.PixelHeight/r.Height;
            var crop=new CroppedBitmap(photo,new(x,y,Math.Max(1,b.Width*photo.PixelWidth/r.Width),Math.Max(1,b.Height*photo.PixelHeight/r.Height)));
            var button=ActionButton("",()=>{sceneHero.SelectedIndex=id;return Task.CompletedTask;});
            button.Tag=id;
            button.Padding=new Thickness(2);
            button.Height=70;
            button.ToolTip=PersonName(id);
            var stack=new StackPanel();
            stack.Children.Add(new Image {Source=crop,Height=44,Width=44});
            stack.Children.Add(new TextBlock {Text=PersonName(id),FontSize=11,HorizontalAlignment=HorizontalAlignment.Center});
            button.Content=stack;
            heroPhotos.Children.Add(button);
        }
        HighlightHero();
    }

    private async Task OpenComposite()
    {
        if(postTab!=6 || loading || Selected is not { CanInclude:true } item) return;
        timeline.IsEnabled=advancedOptions.IsEnabled=false;
        sceneHint.Text="正在识别人物与发丝…";
        sceneActions.IsEnabled=sceneOptions.IsEnabled=sceneInputs.IsEnabled=sceneRun.IsEnabled=false;
        moveBackground.IsChecked=false;
        layerTools.Visibility=Visibility.Collapsed;
        if(item.CompositeDraft.Mode==5)
            item.Regions??=new RegionMask(new byte[original!.PixelWidth*original.PixelHeight],original.PixelWidth,original.PixelHeight,default,default){PendingPeople=true};
        else await PrepareParts();
        if(postTab!=6 || Selected!=item || loading) return;
        timeline.IsEnabled=advancedOptions.IsEnabled=true;
        if(item.Regions is not { } r)
        {
            item.CompositeDraft.Mode=5;
            await OpenComposite();
            sceneHint.Text="没有可用的人物蒙版。可以整图编辑，或在蒙版页重新识别。";
            return;
        }
        var d=item.CompositeDraft;
        if(!d.DefaultsApplied)
        {
            d.DefaultsApplied=true;
            d.Engine=preferences.Engine;
            d.Fast=preferences.Fast;
            d.Resolution=preferences.Resolution;
        }
        syncingScene=true;
        try
        {
            int center=r.CentralPerson();
            sceneHero.ItemsSource=Enumerable.Range(0,r.People+1).Select(i=>i==0?"全部识别人物":PersonName(i)+(i==center?" · 主角推荐":""))
                .Append("不保留 · 整图交给 AI").ToArray();
            if(d.Subject<0 || d.Subject>r.People) d.Subject=r.PendingPeople?-1:center;
            sceneHero.SelectedIndex=d.Mode==5 ? r.People+1 : d.Subject;
            ShowPeople(r);
            sceneMode.SelectedIndex=d.Mode;
            sceneEngine.SelectedIndex=d.Engine;
            sceneResolution.SelectedIndex=SizeRow(d.Resolution);
            quickVenue.IsChecked=d.Fast;
            useGuide.IsChecked=d.UseGuide;
            originalInput.IsChecked=d.FromOriginal;
            seedBox.Text=d.FixedSeed?.ToString()??"";
            UpdateEngineHint();
            sceneType.SelectedIndex=d.Preset;
            sceneCount.SelectedIndex=d.Count-1;
            scenePrompt.Text=d.Prompt;
            Put("sceneVariation",d.Variation*100);
            ShowReference(d);
        }
        finally {syncingScene=false;}
        SceneModeChanged();
        SyncLayers();
        sceneActions.IsEnabled=sceneOptions.IsEnabled=sceneInputs.IsEnabled=sceneRun.IsEnabled=true;
    }

    private void SyncLayers()
    {
        if(Selected is not { Regions:{ } r } item) return;
        var d=item.CompositeDraft;
        syncingScene=true;
        try
        {
            UpdateHistoryButtons();
            UpdateRound();
            SyncFlow(item);
            if(r.Layers.Length==0){d.Selected=-1;sceneGallery.Children.Clear();sceneLayers.ItemsSource=null;return;}
            d.Selected=Math.Clamp(d.Selected,0,r.Layers.Length-1);
            sceneLayers.ItemsSource=r.Layers.Select((l,i)=>$"{i+1}   {l.Label}"+(l.Visible?"":" · 隐藏")).ToArray();
            sceneLayers.SelectedIndex=d.Selected;
            var layer=r.Layers[d.Selected];
            maskLink.Visibility=layer.Painted!=null && layer.Target.Area!=GlowArea.Whole ? Visibility.Visible:Visibility.Collapsed;
            maskLink.Content=layer.LinkMask?"使用生成时的独立蒙版":"联动当前蒙版";
            sceneEye.Content=layer.Visible?"隐藏图层":"显示图层";
            sceneGallery.Children.Clear();
            for(int i=0;i<layer.Choices.Length;i++)
            {
                int index=i;
                var button=ActionButton("",()=>{
                    if(ActiveLayer is { } current) ChangeLayer(current with {Choice=index,Visible=true});
                    return Task.CompletedTask;
                });
                var plate=layer.Choices[i];
                var tile=new StackPanel();
                tile.Children.Add(new Image { Source=SmallPlate(plate), Height=54, Stretch=Stretch.Uniform });
                tile.Children.Add(new TextBlock{Text=plate.BaseChoice<0?$"候选 {i+1}":plate.VersionName.Split(' ')[0]+" 超分",
                    HorizontalAlignment=HorizontalAlignment.Center,FontSize=10});
                button.Content=tile;
                button.ToolTip=$"{plate.Width} × {plate.Height}  {plate.VersionName}";
                if(layer.Choice==i) button.BorderBrush=(Brush)FindResource("Accent");
                sceneGallery.Children.Add(button);
            }
            SyncSceneLighting(layer);
            ShowRecipe(layer);
            UpdateSuperPanel();
            backgroundTools.Visibility=layer.Background && !layer.Venue && layer.Crop==null?Visibility.Visible:Visibility.Collapsed;
            lightMode.SelectedIndex=layer.Relight?1:0;
            postSliders["scenerim"].IsEnabled=layer.Relight;
            postSliders["scenerestore"].IsEnabled=!layer.Background;
            foreach(string name in new[]{"scale","offsetX","offsetY"}) postSliders["scene"+name].IsEnabled=layer.Background && !layer.Venue && layer.Crop==null;
            void Set(string name,float f)=>Put("scene"+name,Math.Round(f*100));
            Set("mix",layer.Amount); Set("faceLock",layer.FaceLock);Set("depth",layer.Blur);Set("rim",layer.Wrap);
            Set("ground",layer.Shadow);Set("balance",layer.Match);Set("texture",layer.Grain);Set("restore",layer.Detail);
            Set("scale",layer.Scale);Set("offsetX",layer.X);Set("offsetY",layer.Y);
        }
        finally {syncingScene=false;}
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScenePlate,BitmapSource> plateThumbnails=new();

    private BitmapSource SmallPlate(ScenePlate plate) => plateThumbnails.GetValue(plate,source=>
    {
        var small=BuildDraft((source.Pixels,source.Width,source.Height),160);
        return DisplayOriginal(small.Pixels,small.Width,small.Height,source.Space);
    });

    private void ChangeLayer(SceneLayer next,bool sync=true)
    {
        if(EditingScene is not { } d || Selected is not { Regions:{ } r } item || ActiveLayer==null) return;
        if(!layerGesture) d.Remember(r.Layers);
        layerGesture=draggingSetting;
        var layers=(SceneLayer[])r.Layers.Clone();
        layers[d.Selected]=next;
        item.Regions=r with {Layers=layers};
        UpdateHistoryButtons();
        MarkLocallyAdjusted(item);
        if(sync) SyncLayers();
        else if(!draggingSetting){UpdateRound();UpdateSuperPanel();}
        if(draggingSetting) draftPending=true;
        else _=RenderPreview();
    }

    private Task DeleteLayer()=>EditingScene is { } d && Selected?.Regions is { } r
        ? SetLayers(r.Layers.Where((_,i)=>i!=d.Selected).ToArray()) : Task.CompletedTask;
    private Task ClearComposite()=>ActiveLayer!=null?SetLayers([]):Task.CompletedTask;

    private Task StepScene(int direction)
    {
        if(EditingScene is not { } d || Selected?.Regions is not { } r || draggingSetting) return Task.CompletedTask;
        var stack=direction<0?d.Undo:d.Redo;
        if(stack.Count==0) return Task.CompletedTask;
        var snapshot=stack[^1];
        stack.RemoveAt(stack.Count-1);
        var opposite=direction<0?d.Redo:d.Undo;
        if(snapshot.Glow is { } glow)
        {
            var current=GetSettings();
            opposite.Add(([],d.Selected,(current.Strength,current.PresetAmount)));
            UpdateHistoryButtons();
            return ShowPreset(current with { Strength=glow.Strength,PresetAmount=glow.Amount });
        }
        opposite.Add((r.Layers,d.Selected,null));
        return SetLayers(snapshot.Layers,snapshot.Index,false);
    }

    private Task MoveLayer(int direction)
    {
        if(EditingScene is not { } d || Selected?.Regions is not { } r) return Task.CompletedTask;
        int next=d.Selected+direction;
        if((uint)next>=r.Layers.Length) return Task.CompletedTask;
        var layers=(SceneLayer[])r.Layers.Clone();
        (layers[next],layers[d.Selected])=(layers[d.Selected],layers[next]);
        return SetLayers(layers,next);
    }

    private bool StartBackdrop(Point p)
    {
        if(EditingScene==null || moveBackground.IsChecked!=true || ActiveLayer is not { Background:true, Venue:false, Visible:true,Crop:null } layer ||
            !IsOnPhoto(p) || !ImageViewport.CaptureMouse()) return false;
        CompareEffect.IsChecked=true;
        backdropDrag=(p,layer);
        layerGesture=false;
        SettingGesture_Started(this,EventArgs.Empty);
        return true;
    }

    private void MoveBackdrop(Point p)
    {
        if(backdropDrag is not { } drag || EditingScene==null) return;
        var l=drag.Layer;
        var plate=l.Choices[l.Choice];
        float zoom=Math.Max(1.12f,l.Scale);
        double w=PreviewCanvas.ActualWidth,h=PreviewCanvas.ActualHeight;
        double ratio=Math.Max(w/plate.Width,h/plate.Height)*zoom;
        float x=(float)Math.Clamp(l.X+2*(p.X-drag.Origin.X)/(plate.Width*ratio-w),-1,1);
        float y=(float)Math.Clamp(l.Y+2*(p.Y-drag.Origin.Y)/(plate.Height*ratio-h),-1,1);
        ChangeLayer(l with {Scale=zoom,X=x,Y=y},false);
        syncingScene=true;
        try {Put("scenescale",zoom*100);Put("sceneoffsetX",x*100);Put("sceneoffsetY",y*100);}
        finally {syncingScene=false;}
    }

    private Task SetLayers(SceneLayer[] layers,int? selected=null,bool remember=true)
    {
        if(EditingScene is not { } d || Selected is not {Regions:{ } r} item) return Task.CompletedTask;
        if(remember) d.Remember(r.Layers);
        item.Regions=r with {Layers=layers};
        d.Selected=selected??layers.Length-1;
        MarkLocallyAdjusted(item);
        SyncLayers();
        CompareEffect.IsChecked=true;
        return RenderPreview(immediate:true);
    }
}
