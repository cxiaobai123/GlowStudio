using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private StudioSettings preferences=StudioSettings.Load();
    private DisplayTransform monitor=new(RgbSpace.Srgb,true);
    private BitmapSource? monitorOriginal;
    private string? monitorFailure;
    private static readonly string[] CanvasColors=["#101113","#292B30","#777777","#000000"];
    private static readonly string[] PlotModes=["RGB 叠加","亮度","红通道","绿通道","蓝通道"];
    private static readonly string[] PlotScales=["线性","平方根","对数"];
    private static readonly string[] SizeLabels=["兼容 · 1024²","兼容 · 1280²","兼容 · 768²","极致 · 4096 长边","720P · 1280 长边","1080P · 1920 长边","2K · 2560 长边","4K UHD · 3840 长边","自定义长边"];
    // Stored IDs are stable across project versions. Keep everyday sizes at the top of every picker.
    private static readonly int[] SizeOrder=[4,5,6,7,3,8,2,0,1];
    private static readonly string[] OrderedSizes=SizeOrder.Select(index=>SizeLabels[index]).ToArray();
    private static int SelectedSize(ComboBox box)=>box.SelectedIndex<0?6:SizeOrder[box.SelectedIndex];
    private static int SizeRow(int id)=>Array.IndexOf(SizeOrder,id);
    private static readonly string[] SuperLabels=["Remacri · 人像自然","UltraSharp · 服饰与建筑","AnimeSharp · 插画线条"];

    private void InitializeStudio()
    {
        try { monitor=preferences.Resolve(); }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            monitorFailure=ex.Message;
            monitor=new(RgbSpace.Srgb,preferences.FitGamut);
        }
        ApplyStudioView();
        ApplyWorkspace(null);
    }

    private void ApplyWorkspace(StudioSettings? previous)
    {
        SceneWorker.Preferences=preferences;
        recoveryTimer.Interval=TimeSpan.FromSeconds(preferences.Interval);
        if(previous==null || previous.Output!=preferences.Output) outputFolder=Directory.Exists(preferences.Output)?preferences.Output:null;
        if(previous==null || previous.BrushHard!=preferences.BrushHard || previous.BrushOpacity!=preferences.BrushOpacity)
        {
            MaskHardness.Value=preferences.BrushHard;
            MaskOpacity.Value=preferences.BrushOpacity;
            Put("fixHard",preferences.BrushHard);
        }
        FontSize=preferences.UiFont;
        ((FrameworkElement)Content).LayoutTransform=new ScaleTransform(preferences.ZoomUI/100d,preferences.ZoomUI/100d);
        QueuePanel.Width=preferences.RailWidth;
        ResizeTools();
        if(previous!=null && previous.Overlay!=preferences.Overlay) RefreshProtectionPreview();
        if(!preferences.CachePreview) fullLayer=draftLayer=null;
        if(previous!=null && previous.PromptLanguage!=preferences.PromptLanguage && postTab==6) UpdateRound();
        if(previous!=null && previous.Resolution!=preferences.Resolution && !cleaning) cleanSize.SelectedIndex=SizeRow(preferences.Resolution);
        if(previous!=null && previous.Engine!=preferences.Engine && !cleaning) cleanEngine.SelectedIndex=preferences.Engine;
    }

    private void ApplyStudioView()
    {
        plateThumbnails.Clear();
        PreviewFrame.Background=(Brush)new BrushConverter().ConvertFromString(CanvasColors[preferences.Backdrop])!;
        SetPreviewSampling();
        HistogramMode.ItemsSource=PlotModes;
        HistogramMode.SelectedIndex=preferences.Histogram;
        HistogramSource.IsChecked=preferences.OriginalPlot;
        UpdateColorBadge();
        UpdateHistogram();
        SetSuperDefaults();
    }

    private void SetPreviewSampling()
    {
        var sampling=preferences.PixelEdges && zoom>1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality;
        RenderOptions.SetBitmapScalingMode(PreviewImage,sampling);
        RenderOptions.SetBitmapScalingMode(SplitImage,sampling);
    }

    private void UpdateColorBadge()
    {
        string label=monitor.Monitor.Native ? "屏幕 ICC" : "sRGB";
        ColorModeLabel.Text=$"{selectedDocument?.ColorMode??"预览"} → {label}"+(preferences.Proof?" · sRGB 模拟":"")+(monitorFailure!=null?" ⚠":"");
        ColorModeLabel.ToolTip=string.Join("\n",selectedDocument?.ProfileName,
            monitorFailure ?? (monitor.Monitor.Native?preferences.MonitorProfile:"按 sRGB 显示"),
            preferences.FitGamut?"超出显示范围时按亮度收敛色彩。":"超出显示范围时裁切各通道。",
            "屏幕设置不会写进照片。");
    }

    private BitmapSource DisplayOriginal(ushort[] data,int w,int h,RgbSpace space) =>
        MakeBitmap(space.ForMonitor(data,w,h,monitor),w,h,preferences.Dither);

    private bool settingsOpen;
    private bool SettingsBusy => Busy || loading || compositeJob!=null || cleanupRequest!=null || partRequest!=null || regionRequest!=null || activeBrush!=null;

    private async void StudioSettings_Click(object sender,RoutedEventArgs args)
    {
        if(settingsOpen) return;
        settingsOpen=true;
        try { await EditStudioSettings(); }
        catch(Exception ex)
        {
            GlowLog.Write("settings.dialog",error:ex);
            MessageBox.Show(this,ex.Message,"设置窗口出现问题",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally { settingsOpen=false; }
    }

    private async Task EditStudioSettings()
    {
        var previous=preferences;
        bool retryMonitor=monitorFailure!=null;
        var area=SystemParameters.WorkArea;
        var window=new Window {
            Owner=this,Title="光效工作台 · 设置",Width=Math.Min(870,area.Width*.94),Height=Math.Min(716,area.Height*.92),
            MinWidth=Math.Min(540,area.Width*.94),MinHeight=Math.Min(370,area.Height*.92),
            WindowStartupLocation=WindowStartupLocation.CenterScreen,Topmost=Topmost,
            Background=Background,Foreground=Foreground,FontFamily=FontFamily,FontSize=13,
            ShowInTaskbar=false,UseLayoutRounding=true
        };
        window.Resources.MergedDictionaries.Add(Resources);
        Brush Tone(string key)=>(Brush)FindResource(key);
        var layout=new DockPanel();
        window.Content=layout;
        var footer=new DockPanel{LastChildFill=false};
        var bar=new Border{Child=footer,BorderBrush=Tone("Line"),BorderThickness=new Thickness(0,1,0,0),
            Padding=new Thickness(18,14,18,14)};
        DockPanel.SetDock(bar,Dock.Bottom);
        layout.Children.Add(bar);
        var notice=new TextBlock{Foreground=Tone("Accent"),TextWrapping=TextWrapping.Wrap,
            Text="当前任务结束后即可保存。你可以先修改设置。",Margin=new Thickness(20,6,20,6)};
        DockPanel.SetDock(notice,Dock.Bottom);
        layout.Children.Add(notice);
        var nav=new StackPanel{Margin=new Thickness(12,20,12,10)};
        nav.Children.Add(new TextBlock{Text="偏好设置",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(12,0,0,20)});
        var rail=new Border{Width=174,Background=Tone("Panel"),BorderBrush=Tone("Line"),BorderThickness=new Thickness(0,0,1,0),
            Child=new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        DockPanel.SetDock(rail,Dock.Left);
        layout.Children.Add(rail);
        var view=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        layout.Children.Add(view);
        var panel=new StackPanel();
        var tabs=new List<RadioButton>();
        int active=0;
        var keys=new List<string>();
        void Section(string text,string icon)
        {
            int index=tabs.Count;
            keys.Add(text);
            var page=new StackPanel{Margin=new Thickness(26,20,26,20)};
            panel=page;
            var row=new StackPanel{Orientation=Orientation.Horizontal,Width=108};
            row.Children.Add(new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text=icon,Width=28,VerticalAlignment=VerticalAlignment.Center});
            row.Children.Add(new TextBlock{Text=text});
            var tab=new RadioButton{Content=row,Style=(Style)FindResource("ViewTab"),GroupName="Preferences",
                FontSize=13,Padding=new Thickness(6,10,6,10),Margin=new Thickness(0,0,0,5)};
            System.Windows.Automation.AutomationProperties.SetName(tab,text);
            tab.Checked+=(_,_)=>{ active=index; view.Content=page; view.ScrollToTop();if(preferences.Motion) page.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(140))); };
            tabs.Add(tab);
            nav.Children.Add(tab);
            panel.Children.Add(new TextBlock{Text=text,FontSize=19,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,14)});
            panel.Children.Add(new Border{Height=1,Background=Tone("Line"),Margin=new Thickness(0,0,0,12)});
        }
        TextBlock Note(string text)
        {
            var note=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Foreground=(Brush)FindResource("Muted"),
                FontSize=12,Margin=new Thickness(0,4,0,5)};
            panel.Children.Add(note);
            return note;
        }
        CheckBox Check(string text)
        {
            var c=new CheckBox{Content=text,Margin=new Thickness(0,4,0,4)};
            panel.Children.Add(c);
            return c;
        }
        var search=new TextBox{Margin=new Thickness(0,0,0,8),Padding=new Thickness(6),ToolTip="搜索分类和选项",Background=Background,Foreground=Foreground};
        nav.Children.Add(new TextBlock{Text="搜索设置",Foreground=Tone("Muted")});nav.Children.Add(search);
        var nothing=new TextBlock{Text="没有匹配的设置",TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,Foreground=Tone("Muted")};
        nav.Children.Add(nothing);

        var defaults=new StudioSettings();
        var fields=new List<(int Page,Action<StudioSettings> Load,Action<StudioSettings> Read)>();
        void Bind(string key,string text,Action<object> put,Func<object> get)
        {
            int page=tabs.Count-1;
            keys[page]+=" "+text+" "+key;
            var prop=typeof(StudioSettings).GetProperty(key)!;
            fields.Add((page,s=>put(prop.GetValue(s)!),s=>prop.SetValue(s,get())));
        }
        void Toggle(string key,string label,string tip="")
        {
            var c=Check(label);c.ToolTip=tip.Length==0?label:tip;
            Bind(key,label,v=>c.IsChecked=(bool)v,()=>c.IsChecked==true);
        }
        void Select(string key,string label,string[] list)
        {
            var c=Choice(panel,label,list);
            Bind(key,label+" "+string.Join(" ",list),v=>c.SelectedIndex=(int)v,()=>Math.Max(0,c.SelectedIndex));
        }
        GlideSlider Number(string key,string name,int min,int max,string unit="",int step=1)
        {
            var header=new DockPanel{Margin=new Thickness(0,9,0,0)};
            var value=new TextBlock{Foreground=Tone("Accent"),FontWeight=FontWeights.SemiBold};
            DockPanel.SetDock(value,Dock.Right);header.Children.Add(value);
            header.Children.Add(new TextBlock{Text=name});
            panel.Children.Add(header);
            var slider=new GlideSlider{Minimum=min,Maximum=max,TickFrequency=step,SmallChange=step,LargeChange=step*5,
                DefaultValue=(int)typeof(StudioSettings).GetProperty(key)!.GetValue(defaults)!,IsSnapToTickEnabled=true,Height=30,ToolTip="双击滑块恢复默认值"};
            System.Windows.Automation.AutomationProperties.SetName(slider,name);
            panel.Children.Add(slider);
            void Label()=>value.Text=key=="FluxCfg"?$"{slider.Value/10:0.0}":$"{slider.Value:0}{unit}";
            slider.ValueChanged+=(_,_)=>Label();
            Bind(key,name,v=>{slider.Value=(int)v;Label();},()=>(int)Math.Round(slider.Value));
            return slider;
        }
        void Folder(string key,string label,string fallback)
        {
            Note(label);
            var row=new DockPanel();
            panel.Children.Add(row);
            string folder="";
            var path=new TextBlock{TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
            void Set(string s){folder=s;path.Text=s.Length==0?fallback:s;}
            void Btn(string name,Action action)
            {
                var b=new Button{Content=name,Margin=new Thickness(3)};
                DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);b.Click+=(_,_)=>action();
            }
            Btn("默认",()=>Set(""));
            Btn("浏览…",()=>{
                var pick=new OpenFolderDialog{Title=label};
                if(Directory.Exists(folder)) pick.InitialDirectory=folder;
                if(pick.ShowDialog(window)==true) Set(pick.FolderName);
            });
            row.Children.Add(path);
            Bind(key,label,v=>Set((string)v),()=>folder);
        }
        Section("显示与色彩","\uE7F4");
        Note("只影响查看，不会改变 AI 输入或导出的 ICC。");
        var profile=Note("");
        string profilePath="";
        void Profile(string p){profilePath=p;profile.Text=p.Length==0?"标准 sRGB 显示":p;}
        var profiles=new UniformGrid{Columns=2};panel.Children.Add(profiles);
        profiles.Children.Add(ActionButton("选择显示器 ICC…",()=>{
            var dlg=new OpenFileDialog{Filter="显示器 ICC|*.icc;*.icm",InitialDirectory=Path.Combine(Environment.SystemDirectory,"spool","drivers","color")};
            if(dlg.ShowDialog(window)==true) Profile(dlg.FileName);
            return Task.CompletedTask;
        }));
        profiles.Children.Add(ActionButton("使用标准 sRGB",()=>{Profile("");return Task.CompletedTask;}));
        Bind("MonitorProfile","显示器 ICC",v=>Profile((string)v),()=>profilePath);
        if(monitorFailure!=null) Note(monitorFailure);
        Toggle("FitGamut","保留超出屏幕范围的色彩层次");
        Toggle("Dither","抑制渐变色带");
        Toggle("Proof","模拟 sRGB 导出效果","先模拟 sRGB 的可显示范围，再转换到当前显示器。");
        Toggle("Gamut","进入色彩页时提示超出 sRGB 的区域");
        Section("预览质量","\uE91B");
        var percent=Number("PreviewPercent","预览质量 · 按原片宽高",10,100,"%",5);
        var dimensions=Note("");
        GlideSlider? memory=null;
        void ShowSize()
        {
            if(selectedDocument is not {} doc){dimensions.Text="载入照片后可查看预计预览尺寸。100% 以原片尺寸为目标。";return;}
            var planned=preferences with {PreviewPercent=(int)percent.Value, MemoryGB=(int)(memory?.Value??preferences.MemoryGB)};
            int edge=planned.Edge(doc),longSide=Math.Max(doc.Width,doc.Height);
            double scale=(double)edge/longSide;
            dimensions.Text=$"原片 {doc.Width} × {doc.Height}    →    预计预览 {Math.Max(1,Math.Round(doc.Width*scale))} × {Math.Max(1,Math.Round(doc.Height*scale))}"+
                (edge<Math.Round(longSide*percent.Value/100)?$"\n受预览内存预算限制，预计为 {scale:P1}。可在「性能」中调整。":"");
        }
        percent.ValueChanged+=(_,_)=>ShowSize();
        Note("50% 的宽高保留四分之一像素。100% 处理大图会占用更多内存。此选项不改变模型生成尺寸或导出尺寸。");
        Toggle("DynamicPreview","拖动滑杆时降低分辨率，松手恢复");
        Select("Draft","拖动时的预览长边",["流畅 · 600 px","均衡 · 880 px","精细 · 1200 px"]);
        Toggle("PixelEdges","放大时显示像素边界");
        Select("Backdrop","画布底色",["深炭灰","深灰","中性灰","纯黑"]);
        Section("直方图","\uE9D2");
        Select("Histogram","默认通道",PlotModes);
        Select("PlotScale","分布高度",PlotScales);
        Toggle("OriginalPlot","默认查看原图，关闭则跟随效果");
        Toggle("ClipAlert","显示全黑和通道到顶比例");
        Note("比例根据预览像素统计。接近溢出的警告范围可能大于已经剪切的像素范围。");
        Section("AI 生成","\uE8B9");
        var resolution=Choice(panel,"默认生成尺寸 · 保持原图比例",OrderedSizes);
        Bind("Resolution","生成尺寸 1080P 2K 4K 720P",n=>resolution.SelectedIndex=SizeRow((int)n),()=>SelectedSize(resolution));
        Number("CustomEdge","自定义长边 · 同时用于自定义超分",512,4096," px",16);
        Number("Context","局部重绘 · 选区周围保留范围",5,80,"%");
        Toggle("ReviewAi","生成后先对照本轮修改，再决定是否采用");
        Toggle("ProtectTexture","多轮编辑保留相似区域的明暗纹理");
        Toggle("Fast","千问整图编辑优先使用 14 步");
        Number("QwenSteps","千问标准步数",10,60," 步");
        Number("FluxSteps","FLUX.2 Base 步数",10,80," 步");
        Number("FluxCfg","FLUX.2 提示词引导强度",10,80);
        Note("分辨率与模型默认值仅用于新照片。当前照片可在「合成 → 模型与精度」直接修改。");
        Section("超分辨率","\uE8A3");
        Select("UpscaleModel","超分模型",SuperLabels);
        Select("UpscaleScale","默认目标尺寸",SuperTargets);
        Toggle("Auto4K","生成后自动把首个候选超分至 4K","不影响其他候选。达到目标尺寸时跳过。");
        Toggle("LockColor","锁定原有色彩");
        Toggle("FaceSafe","保护已识别的面部细节");
        Number("Sharpen","默认锐化",0,100,"%");
        Note("4K 采用长边 3840。超分只增强当前图层的素材，导出时再和其他图层合成。");
        Section("工程恢复","\uE74E");
        Toggle("AutoRecover","自动保存有修改的照片");
        Number("Interval","保存间隔",10,300," 秒",5);
        Number("RecoveryGB","恢复目录容量提醒",1,200," GB");
        Folder("RecoveryHome","恢复目录",Path.Combine(PresetLibrary.Home,"Recovery"));
        Note("包含原图副本、提示词、图层和历史记录。超出容量只提醒，不自动删除。更换目录不会移动旧工程。");
        Toggle("RestorePost","回看历史轮次时同时恢复后期参数");
        Section("常规","\uE713");
        Toggle("Maximize","普通启动时最大化窗口");
        Toggle("AskExit","退出前确认");
        Toggle("EscapeClose","没有正在使用的工具时，允许 Esc 退出工作台");
        Toggle("RememberPrompts","本机记录最近 20 条成功生成的提示词");
        Note("关闭后保存会清除最近提示词，不影响收藏和已保存工程中的内容。");
        Select("PromptLanguage","生成指令语言",["按模型自动选择","中文","English"]);
        Section("界面","\uE790");
        Number("ZoomUI","界面缩放",80,140,"%",5);
        Number("UiFont","基础字号",11,18," px");
        Select("StartupPage","启动时打开",["上次使用的工具","快修","AI 合成","辉光","特效","人像","蒙版","色彩","镜头"]);
        Number("PanelWidth","调节栏宽度",310,490," px");
        Number("RailWidth","队列宽度",160,300," px");
        Toggle("Motion","切换设置分类时淡入");
        Section("性能","\uE950");
        Toggle("LowMemory","节省显存 · 使用较小解码和超分分块");
        Number("Threads","AI 工作进程 CPU 线程数",1,32);
        Toggle("CachePreview","保留预览中间结果，加快反复调色");
        memory=Number("MemoryGB","预览内存预算",2,64," GB");
        memory.ValueChanged+=(_,_)=>ShowSize();
        Note("按像素量估算工作缓冲区。超过预算时降低主预览尺寸，原寸对照和导出保持独立。");
        Folder("Scratch","AI 临时文件目录",Path.GetTempPath());
        Section("AI 模型","\uE9CE");
        panel.Children.Add(ActionButton("管理 AI 接口 · OpenAI / Gemini / 千问 / 自定义",()=>{
            ApiDialog(window,false);return Task.CompletedTask;
        }));
        panel.Children.Add(ActionButton("fal.ai · 蒙版、局部重绘、超分",()=>{FalDialog(window);return Task.CompletedTask;}));
        Note("接口配置单独保存。每次发送照片前都会询问。无需密钥也能离线修图。");
        Select("Engine","新照片默认本地模型",Engines);
        Folder("ComfyHome","本机 ComfyUI · 只选择可信安装目录",SceneWorker.DefaultHome);
        Note("以下为当前已保存目录的模型状态。更换目录后，保存并重新打开设置查看。");
        foreach(var f in SceneWorker.FluxFiles)
            Note((File.Exists(Path.Combine(SceneWorker.Home,"models",f))?"已找到  ":"缺少  ")+Path.GetFileName(f));
        for(int i=0;i<SuperLabels.Length;i++) Note((SceneWorker.HasUpscaler(i)?"已找到  ":"缺少  ")+SuperLabels[i]);
        Section("蒙版与画笔","\uE70F");
        Number("BrushHard","默认画笔硬度",0,100,"%");
        Number("BrushOpacity","保护画笔不透明度",1,100,"%");
        Number("Grow","新选区扩展或收缩",-20,20);
        Number("Feather","新选区羽化",0,20);
        Select("Overlay","保护区域颜色",["绿色","青蓝","明黄"]);
        Note("清场区域一直使用红色，避免与保护区域混淆。");
        Section("导出与接入","\uEDE1");
        Select("ExportKind","导出副本默认格式",["TIFF","PNG","JPEG","WebP"]);
        Number("Quality","JPEG / WebP 质量",1,100,"%");
        Toggle("Deep","TIFF / PNG 默认 16 位");
        Toggle("Embed","默认保留源 ICC");
        Folder("Output","导出副本目录","跟随照片目录");
        Note("Capture One 写回沿用原尺寸和文件格式。下方入口可独立修改自动收图和输出配方。");
        var connect=new Button{Content="打开 Capture One 接入…",Margin=new Thickness(0,10,0,0)};
        panel.Children.Add(connect);
        bool connectionRequested=false;
        connect.Click+=(_,_)=>{if(SettingsBusy)return;connectionRequested=true;window.DialogResult=false;};
        Section("快捷键","\uE765");
        Note("照片队列中 Ctrl 点击切换勾选，Shift 点击选择连续区间，Ctrl+Shift 点击追加区间。文字编辑优先使用系统快捷键。");
        Note("F1 查快捷键，Ctrl+, 打开设置，Ctrl+Enter 开始合成，空格查看原图。以上操作固定。");
        Note("按操作名称或快捷键筛选，清空即可查看全部。");
        var findKey=PromptBox(32);
        findKey.AcceptsReturn=false;
        panel.Children.Add(findKey);
        var keyRows=Commands.Select(_=>new StackPanel()).ToArray();
        var bindings=Commands.Select((name,i)=>Choice(keyRows[i],name,Chords)).ToArray();
        foreach(var row in keyRows)panel.Children.Add(row);
        findKey.TextChanged+=(_,_)=>{
            for(int i=0;i<bindings.Length;i++)
                keyRows[i].Visibility=(Commands[i]+" "+bindings[i].SelectedItem).Contains(findKey.Text.Trim(),StringComparison.OrdinalIgnoreCase)
                    ?Visibility.Visible:Visibility.Collapsed;
        };
        panel.Children.Add(ActionButton("仅恢复默认快捷键",()=>{
            for(int i=0;i<bindings.Length;i++)bindings[i].SelectedItem=Defaults[i];
            return Task.CompletedTask;
        }));
        keys[^1]+=" "+string.Join(" ",Commands);
        fields.Add((tabs.Count-1,s=>{
            var map=KeyMap(s);
            for(int i=0;i<bindings.Length;i++)bindings[i].SelectedItem=Chords.Contains(map[i])?map[i]:Defaults[i];
        },s=>{}));
        void Fill(StudioSettings s,int only=-1)
        {
            foreach(var f in fields) if(only<0||f.Page==only) f.Load(s);
            ShowSize();
        }
        StudioSettings Read()
        {
            var map=bindings.Select(b=>b.SelectedItem as string??"未绑定").ToArray();
            for(int i=0;i<map.Length;i++){
                int other=Array.IndexOf(map,map[i]);
                if(map[i]!="未绑定" && other!=i){
                    findKey.Clear();
                    tabs[^1].IsChecked=true;
                    throw new IOException($"{Commands[other]} 和 {Commands[i]} 同时使用 {map[i]}，请更换其中一个。");
                }
            }
            var result=preferences with {HasUhdOption=true,MultiSize=true,Shortcuts=map};
            foreach(var f in fields) f.Read(result);
            return StudioSettings.Normalize(result);
        }
        Fill(preferences);
        tabs[monitorFailure==null?1:0].IsChecked=true;
        search.TextChanged+=(_,_)=>{
            string word=search.Text.Trim();
            for(int i=0;i<tabs.Count;i++) tabs[i].Visibility=keys[i].Contains(word,StringComparison.OrdinalIgnoreCase)?Visibility.Visible:Visibility.Collapsed;
            var first=tabs.FirstOrDefault(t=>t.Visibility==Visibility.Visible);
            nothing.Visibility=first==null?Visibility.Visible:Visibility.Collapsed;
            if(first!=null && tabs[active].Visibility!=Visibility.Visible) first.IsChecked=true;
        };
        var save=new Button{Content="保存设置",Style=(Style)FindResource("PrimaryButton"),MinWidth=96,IsDefault=true};
        var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(8,0,8,0)};
        DockPanel.SetDock(save,Dock.Right);DockPanel.SetDock(cancel,Dock.Right);
        footer.Children.Add(save);footer.Children.Add(cancel);
        void Tool(string name,Action action){
            var button=new Button{Content=name,Margin=new Thickness(0,0,5,0)};
            footer.Children.Add(button);
            button.Click+=(_,_)=>{try{action();}catch(Exception ex){MessageBox.Show(window,ex.Message,"设置操作未完成");}};
        }
        Tool("帮助中心",()=>OpenHelp(window,"settings"));
        Tool("恢复本页默认",()=>Fill(defaults,active));
        Tool("导出…",()=>{
            var dlg=new SaveFileDialog{Filter="工作台设置|*.json",FileName="光效工作台-偏好设置.json"};
            if(dlg.ShowDialog(window)==true) File.WriteAllText(dlg.FileName,System.Text.Json.JsonSerializer.Serialize(Read(),new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
        });
        Tool("导入…",()=>{
            var dlg=new OpenFileDialog{Filter="工作台设置|*.json"};
            if(dlg.ShowDialog(window)!=true)return;
            if(new FileInfo(dlg.FileName).Length>262144) throw new InvalidDataException("配置文件过大。");
            var data=System.Text.Json.JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(dlg.FileName))??throw new InvalidDataException("设置无效。");
            var old=Read();
            Fill(StudioSettings.Normalize(data) with {ComfyHome=old.ComfyHome,RecoveryHome=old.RecoveryHome,Scratch=old.Scratch,Output=old.Output,MonitorProfile=old.MonitorProfile});
            MessageBox.Show(window,"已载入设置，点击保存后生效。本机路径和显示器配置保持不变。","导入设置");
        });
        void RefreshBusy()
        {
            connect.IsEnabled=!SettingsBusy && nativeJob==null;
            save.IsEnabled=!SettingsBusy;
            notice.Visibility=SettingsBusy?Visibility.Visible:Visibility.Collapsed;
        }
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
        timer.Tick+=(_,_)=>RefreshBusy();
        RefreshBusy();
        save.Click+=(_,_)=>{
            if(SettingsBusy){RefreshBusy();return;}
            try
            {
                var next=Read();
                if(next.ComfyHome!=previous.ComfyHome && next.ComfyHome.Length>0 && !File.Exists(Path.Combine(next.ComfyHome,".venv","Scripts","python.exe")))
                    throw new IOException("该目录缺少 .venv 中的 Python，请选择 ComfyUI 根目录。");
                bool clear=previous.RememberPrompts && !next.RememberPrompts;
                if(clear && MessageBox.Show(window,"保存后将清除本机提示词历史，收藏仍保留。继续保存吗？",
                    "清除提示词历史",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                var transform=next.MonitorProfile==previous.MonitorProfile && monitorFailure==null
                    ? new DisplayTransform(monitor.Monitor,next.FitGamut,next.Proof) : next.Resolve();
                next.Save();
                if(clear)
                {
                    try { PromptShelf.ClearHistory(); }
                    catch(Exception err){MessageBox.Show(window,err.Message,"已保存，但未能清除历史");}
                }
                monitor=transform;monitorFailure=null;preferences=next;
                window.DialogResult=true;
            }
            catch(Exception ex){if(ex is InvalidDataException) tabs[0].IsChecked=true;MessageBox.Show(window,ex.Message,"设置未保存");}
        };
        timer.Start();
        try { if(window.ShowDialog()!=true){ if(connectionRequested) Connection_Click(this,new RoutedEventArgs());return; } }
        finally {timer.Stop();}
        ApplyWorkspace(previous);
        if(!loading && Selected!=null && postTab==6){UpdateEngineHint();UpdateSuperPanel();}
        if(previous.Gamut!=preferences.Gamut) gamutWarning.IsChecked=preferences.Gamut;
        if(previous.ClipAlert!=preferences.ClipAlert) UpdateHistogram();
        bool reloadPreview=(previous.PreviewPercent!=preferences.PreviewPercent || previous.MemoryGB!=preferences.MemoryGB) && Selected!=null;
        if(previous.Histogram!=preferences.Histogram) HistogramMode.SelectedIndex=preferences.Histogram;
        if(previous.OriginalPlot!=preferences.OriginalPlot) HistogramSource.IsChecked=preferences.OriginalPlot;
        if(previous.PlotScale!=preferences.PlotScale) UpdateHistogram();
        if(Selected==null) SetSuperDefaults();
        if(previous.Backdrop!=preferences.Backdrop)
            PreviewFrame.Background=(Brush)new BrushConverter().ConvertFromString(CanvasColors[preferences.Backdrop])!;
        if(previous.PixelEdges!=preferences.PixelEdges) SetPreviewSampling();
        if(previous.DraftEdge!=preferences.DraftEdge && original!=null)
        {
            draftLayer=null;
            draftPreview=BuildDraft(preview,preferences.DraftEdge);
        }
        bool displayChanged=previous.MonitorProfile!=preferences.MonitorProfile || previous.Dither!=preferences.Dither ||
            previous.FitGamut!=preferences.FitGamut || previous.Proof!=preferences.Proof || retryMonitor;
        if(displayChanged)
        {
            previewRequest?.Cancel();
            UpdateColorBadge();
            plateThumbnails.Clear();
            foreach(var item in filmstripTiles.Values.Distinct().ToArray())
            {
                InvalidateThumbnail(item);
                if(item!=Selected) QueueFilmstripThumbnail(item);
            }
            if(!reloadPreview && original!=null && selectedDocument is { } doc && !loading)
            {
                monitorOriginal=DisplayOriginal(preview.Pixels,preview.Width,preview.Height,doc.WorkingSpace);
                if(postTab==6 && Selected?.Regions is { } r){ ShowPeople(r); SyncLayers();ShowReference(Selected.CompositeDraft); }
                await RenderPreview(immediate:true);
            }
        }
        // Reloading the preview must come last: it replaces the preview image and rendering state.
        if(reloadPreview) await LoadPreview(Selected!);
    }
}
