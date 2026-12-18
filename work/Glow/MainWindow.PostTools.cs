using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly Dictionary<string, GlideSlider> postSliders = [];
    private ComboBox spaceMode = null!, lensMode = null!, inspectionMode = null!;
    private CheckBox paintOnly = null!, showGuide = null!;
    private ToggleButton placePoint = null!, drawPath = null!;
    private int postTab, grainSeed;
    private MaskPoint? spaceCenter;
    private string? savedSpacePath;
    private List<MaskPoint>? spaceStroke;
    private Inspection CurrentInspection => postTab switch
    {
        3 => (Inspection)inspectionMode.SelectedIndex,
        5 when showClipping.IsChecked == true => Inspection.Clipping,
        _ => Inspection.None
    };
    private GlideSlider StrengthSlider = null!, RadiusSlider = null!, ThresholdSlider = null!, KneeSlider = null!,
        SoftnessSlider = null!, ProtectionSlider = null!, SaturationSlider = null!, WarmthSlider = null!, StreaksSlider = null!;

    private void InitializeGlowSliders()
    {
        StrengthSlider = SliderRow(GlowBasics, "Strength", "光晕亮度", 0, 100, 48, tip: "光晕的基础亮度。顶部全局辉光强度可调整整个辉光预设。", unit: "%");
        RadiusSlider = SliderRow(GlowBasics, "Radius", "扩散半径", .2, 10, 2.2, .1, "占图像短边的百分比。", "%");
        ThresholdSlider = SliderRow(GlowBasics, "Threshold", "发光阈值", 0, 100, 68, tip: "数值越高，越少区域产生光晕。", unit: "%");
        KneeSlider = SliderRow(GlowLightDetails, "Knee", "阈值过渡", 0, 100, 45, tip: "控制哪些亮部逐步开始发光。", unit: "%");
        SoftnessSlider = SliderRow(GlowLightDetails, "Softness", "光晕柔度", 0, 100, 45, tip: "控制近处光晕和外圈柔光的比例。", unit: "%");
        ProtectionSlider = SliderRow(GlowBasics, "Protection", "高光保护", 0, 100, 60, tip: "在较亮的区域保留细节。", unit: "%");
        SliderRow(GlowLightDetails,"blackProtection","暗部保护",0,100,0,unit:"%",
            tip:"减少暗处叠加的光，保留黑衣、暗纹和背景层次。");
        SliderRow(GlowLightDetails,"colorGuard","舞台灯保色",0,100,0,unit:"%",
            tip:"降低杂色光晕对饱和色的影响，减轻红蓝灯和亮色服装泛白。");
        SaturationSlider = SliderRow(GlowColor, "Saturation", "光晕饱和度", 0, 200, 100, tip: "只调整光晕的色彩。", unit: "%");
        WarmthSlider = SliderRow(GlowColor, "Warmth", "光晕冷暖", -100, 100, 0, tip: "负值偏蓝，正值偏暖。", unit: "");
        StreaksSlider = SliderRow(GlowColor, "Streaks", "星芒", 0, 100, 0, tip: "为明亮点光源添加星芒。", unit: "%");
    }

    private async Task AutoLight()
    {
        if(Busy || loading || Selected is not {CanInclude:true} item || selectedDocument is not { } doc) return;
        var sample=draftPreview;
        var region=item.Regions;
        var settings=GetSettings();
        var mask=item.GetProtectionMask();
        var space=doc.WorkingSpace;
        try
        {
            var threshold=await Task.Run(()=>
            {
                int w=sample.Width,h=sample.Height;
                var hand=MaskRaster.Render(mask,w,h);
                bool block=mask?.BlocksEmission==true;
                var basis=PhotoEffects.PrepareBase(sample.Pixels,w,h,region,space,hand,CancellationToken.None);
                var (_,emission)=region?.GlowMasks(w,h,hand,block,CancellationToken.None)
                    ?? (hand,block?hand:null);
                return Bloom.SuggestThreshold(basis,space,settings.LuminanceOnly,emission);
            });
            if(postTab!=0 || Busy || loading || item!=Selected || region!=item.Regions || settings!=GetSettings()) return;
            await ShowPreset(settings with {Threshold=threshold});
        }
        catch(Exception ex){StatusLabel.Text="无法估算发光阈值。"+ex.Message;}
    }

    private void InitializePostTools()
    {
        InitializeSections();
        var optics = GlowOpticsDetails;
        var space = new StackPanel();
        var lens = new StackPanel();
        var portrait = new StackPanel();
        var color = CreateColorTools();
        var sections = new StackPanel?[] { null, space, lens, portrait, CreateRegionTools(), color, CreateComposite(), SimplePanel };
        string[] names = ["辉光", "特效", "镜头", "人像", "蒙版", "色彩", "AI 合成", "快修"];
        // Keep the existing tool IDs stable for projects and programmatic navigation.

        string[] headings = ["实时辉光", "空间特效", "镜头质感", "人像精修", "蒙版与分区", "色彩与明暗", "AI 大合成", "快速修图"];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var tab = new RadioButton
            {
                Content = names[i], GroupName = "PostTools", Style = (Style)FindResource("ViewTab"),
                IsChecked = i == 0, Padding = new Thickness(2, 6, 2, 6)
            };
            int position = Array.IndexOf(ToolOrder, i);
            Grid.SetRow(tab, position / 4);
            Grid.SetColumn(tab, position % 4);
            tab.TabIndex = position;
            tab.ToolTip = headings[i];
            tab.Checked += async (_, _) =>
            {
                lampPick.IsChecked=false;
                postTab = index;
                RefreshLampGuide();
                ToolReset.Visibility = index == QuickTab ? Visibility.Collapsed : Visibility.Visible;
                if (index == QuickTab) SyncSimplePanel();
                else StopQuickPreviews();
                ShowSection(index);
                UpdateThresholdLine();
                UpdateHistoryButtons();
                if (index != 4) StopParts();
                facePick.IsChecked = false;
                regionClickMode = 0;
                ProtectionCard.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
                if (index != 4) ProtectionPanel.IsExpanded = false;
                ToolHeading.Text = headings[index];
                GlowControls.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
                ExtraToolHost.Content = sections[index];
                ExtraToolHost.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (SystemParameters.ClientAreaAnimation)
                {
                    var target = index == 0 ? (FrameworkElement)GlowControls : ExtraToolHost;
                    target.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(
                        .55, 1, TimeSpan.FromMilliseconds(135)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
                }
                ResizeTools();
                ToolScroll.ScrollToTop();
                placePoint.IsChecked = drawPath.IsChecked = false;
                RefreshSpaceGuide();
                if (index == 4) _ = PrepareParts();
                if (index == 6) _ = OpenComposite();
                else CancelComposite();
                if (index != 0 && (CompareSources.IsChecked == true || CompareGlow.IsChecked == true))
                    CompareEffect.IsChecked = true;
                else if (!Busy && !loading && original != null)
                    await RenderPreview();
            };
            ToolTabs.Children.Add(tab);
        }

        var profiles = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 4) };
        Button ApplyGlow(string label, Func<BloomSettings, BloomSettings> update) =>
            ActionButton(label, async () =>
            {
                if (Busy || loading) return;
                await ShowPreset(update(GetSettings()));
            });
        var quickGlow=new UniformGrid{Columns=2,Margin=new Thickness(0,5,0,3)};
        quickGlow.Children.Add(ActionButton("自动选亮部",AutoLight));
        quickGlow.Children.Add(ApplyGlow("舞台保色",s=>s with
        {
            Strength=.36,Threshold=.70,Knee=.38,Softness=.62,RadiusPercent=2.1,Saturation=1.04,
            HighlightProtection=.88,LuminanceOnly=false,SourceCeiling=.92,Streaks=0,Warmth=0,
            BlendMode=BloomBlendMode.Natural,Optics=new(0,0,0,null,0,0,0,.63,.82)
        }));
        GlowBasics.Children.Add(quickGlow);
        profiles.Children.Add(ApplyGlow("黑柔", s => s with
        {
            Strength = .48, Threshold = .72, Softness = .84, RadiusPercent = 2.4, HighlightProtection = .82,
            BlendMode = BloomBlendMode.Natural, Streaks = 0, Optics = default, PresetAmount = 1
        }));
        profiles.Children.Add(ApplyGlow("白柔", s => s with
        {
            Strength = .72, Threshold = .39, Softness = .86, RadiusPercent = 4.4, Saturation = .58,
            BlendMode = BloomBlendMode.Screen, Streaks = 0, Optics = default, PresetAmount = 1
        }));
        profiles.Children.Add(ApplyGlow("星芒", s => s with
        {
            Strength = .65, Threshold = .64, Streaks = .85, RadiusPercent = 4.2, PresetAmount = 1,
            Optics = new GlowOptics(0, 0, 0, 2, 0, 2, 0)
        }));
        profiles.Children.Add(ApplyGlow("宽幕拉丝", s => s with
        {
            Strength = .64, Threshold = .65, Streaks = 0, RadiusPercent = 3.2, PresetAmount = 1,
            Optics = new GlowOptics(0, -.23, .18, null, 0, 0, .76)
        }));
        optics.Children.Add(profiles);
        SliderRow(optics, "exposure", "光晕曝光 EV", -3, 3, 0, .1);
        SliderRow(optics, "tint", "光晕色调（蓝紫 ↔ 暖红）", -100, 100, 0);
        SliderRow(optics, "dispersion", "光晕色散", 0, 100, 0);
        SliderRow(optics, "starLength", "星芒长度 ×", .2, 4, 1, .1);
        SliderRow(optics, "starAngle", "星芒旋转 °", -90, 90, 0);
        SliderRow(optics, "starAxes", "星芒轴数", 1, 4, 2);
        SliderRow(optics, "anamorphic", "宽幕拉丝", 0, 100, 0);

        space.Children.Add(ActionButton("挑选特效   ·   三款对比与试放…",ShowSpaceGallery));
        AddFxSets(space);
        SliderRow(space,"fxFocus","整组虚化    清晰 → 柔焦",0,100,50,unit:"%",
            tip:"0% 取消所有粒子层的景深虚化，50% 保持各层原设定，100% 加强柔焦。双击圆点恢复 50%。");
        AddFxLayers(space);
        spaceMode = Choice(space, "效果", ["关闭", "热浪", "气流", "刀光",
            "自然 · 飞雪", "自然 · 枫叶", "自然 · 樱花瓣", "自然 · 银杏", "自然 · 竹叶", "自然 · 细雨",
            "光效 · 萤火虫", "光效 · 飞溅火星", "光效 · 十字星光", "光效 · 飘落金箔", "光效 · 彩色散景",
            "幻想 · 蓝蝶", "幻想 · 虹彩泡泡", "幻想 · 流星雨", "幻想 · 钻石碎晶", "幻想 · 白羽",
            "幻想 · 爱心光斑", "幻想 · 蒲公英",
            "幻想 · 月牙","光效 · 三棱镜","自然 · 玫瑰花瓣","自然 · 莲花","幻想 · 音符","庆典 · 彩纸",
            "幻想 · 魔法阵","自然 · 冰晶","光效 · 光环","幻想 · 星系","光效 · 六芒星","庆典 · 天灯",
            "光效 · 星尘", "光效 · 极光丝带", "光效 · 镜头耀斑", "光效 · 衍射彩环", "光效 · 斜射光柱", "光效 · 彗星", "光效 · 菱形星芒", "光效 · 夜光球", "自然 · 冰雨", "自然 · 冰雹", "自然 · 雾雨", "自然 · 云雾", "自然 · 草籽", "自然 · 松针", "自然 · 四叶草", "自然 · 雏菊", "自然 · 桃花", "自然 · 柳叶", "自然 · 露珠", "自然 · 向日葵", "幻想 · 蜻蜓", "幻想 · 光蛾", "幻想 · 精灵翼", "幻想 · 六边护盾", "幻想 · 电弧", "幻想 · 时空门", "幻想 · 水晶柱", "幻想 · 星轨", "幻想 · 符文", "庆典 · 王冠", "庆典 · 气球", "庆典 · 卷带", "庆典 · 烟花", "庆典 · 五角星"]);
        var particles = new StackPanel { Visibility=Visibility.Collapsed };
        var exportMap=ActionButton("导出位移图…", SaveSpaceMap);
        spaceMode.SelectionChanged += async (_, _) =>
        {
            if(!settingPreset)RefreshFxNames();
            bool scatter=spaceMode.SelectedIndex >= (int)SpaceEffect.Snow;
            particles.Visibility=scatter ? Visibility.Visible : Visibility.Collapsed;
            exportMap.Visibility=scatter ? Visibility.Collapsed : Visibility.Visible;
            if (settingPreset) return;
            if(scatter && V("spaceAmount")==0 && fxScene==default){
                var current=ReadSpace();
                await ShowPreset(GetSettings() with {Space=current with {Amount=.55,Scene=new FxScene(2,60,0,false,Random:current.Path==null && spaceCenter==null,Occlusion:ParticleOcclusion.Midground)}});
                return;
            }
            if (spaceMode.SelectedIndex > 0 && V("spaceAmount") == 0) postSliders["spaceAmount"].Value = 55;
            else await PostChanged();
        };
        SliderRow(space, "spaceAmount", "特效强度", 0, 100, 0);
        SliderRow(space, "spaceRange", "影响范围", 3, 90, 26);
        var spaceDetails = new StackPanel();
        AddSceneTools(space,particles,spaceDetails);
        var pathTools = new UniformGrid { Columns = 3, Margin = new Thickness(0, 4, 0, 5) };
        placePoint = new ToggleButton { Content = "定位", Margin = new Thickness(2), Padding = new Thickness(4) };
        drawPath = new ToggleButton { Content = "画路径", Margin = new Thickness(2), Padding = new Thickness(4) };
        placePoint.Checked += (_, _) => { drawPath.IsChecked = false; ProtectionPanel.IsExpanded = false; };
        drawPath.Checked += (_, _) => { placePoint.IsChecked = false; ProtectionPanel.IsExpanded = false; };
        ProtectionPanel.Expanded += (_, _) => { placePoint.IsChecked = drawPath.IsChecked = false; };
        pathTools.Children.Add(placePoint);
        pathTools.Children.Add(drawPath);
        pathTools.Children.Add(ActionButton("清除定位", async () =>
        {
            spaceCenter = null;
            savedSpacePath = null;
            fxScene=fxScene with {Random=false,Zone=null};
            fxZone.Content="圈选范围…";fxHint.Text="按位置和路径分布";
            await PostChanged();
        }));
        space.Children.Add(pathTools);
        showGuide = new CheckBox { Content = "显示定位、路径和圈选边界", IsChecked = true,
            Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 0, 4) };
        showGuide.Checked += (_, _) => RefreshSpaceGuide();
        showGuide.Unchecked += (_, _) => RefreshSpaceGuide();
        space.Children.Add(showGuide);
        space.Children.Add(particles);
        SliderRow(particles,"particleSize","粒子大小",20,250,100,unit:"%");
        SliderRow(particles,"particleCount","疏密",1,100,44);
        particles.Children.Add(ActionButton("换一组分布",()=>{
            postSliders["particlePattern"].Value=((int)V("particlePattern")+1)%1000;
            return Task.CompletedTask;
        }));
        space.Children.Add(new Expander { Content = spaceDetails, Style = (Style)FindResource("MoreOptions") });
        SliderRow(spaceDetails, "spaceAngle", "方向 °", -180, 180, 0);
        SliderRow(spaceDetails, "spaceFeather", "边缘过渡", 5, 100, 65);
        SliderRow(spaceDetails, "spaceLight", "亮边与光泽", 0, 100, 35);
        var patternControls=new StackPanel();
        patternControls.SetBinding(VisibilityProperty,new Binding("Visibility"){Source=particles});
        spaceDetails.Children.Add(patternControls);
        SliderRow(patternControls,"particlePattern","分布编号",0,999,0);
        space.Children.Add(exportMap);

        var studio=new StackPanel();
        studioDrawer.Content=studio;
        lens.Children.Add(studioDrawer);
        studio.Children.Add(lampPick);
        studio.Children.Add(sculptLight);
        sculptLight.Click+=async (_,_)=>await PostChanged();
        SliderRow(studio,"lampFill","补光强度",0,100,0,unit:"%");
        studioDrawer.Expanded+=(_,_)=>RefreshLampGuide();
        studioDrawer.Collapsed+=(_,_)=>RefreshLampGuide();
        PreviewCanvas.SizeChanged+=(_,_)=>RefreshLampGuide();
        postSliders["lampFill"].ValueChanged+=(_,_)=>RefreshLampGuide();
        SliderRow(studio,"lampWarm","冷暖",-100,100,0);
        SliderRow(studio,"lampWidth","照射范围",5,100,45,unit:"%");
        studio.Children.Add(ActionButton("仅重置补光",()=>{
            var s=GetSettings();
            return ShowPreset(s with {Lens=s.Lens with {Fill=0,Temperature=0,Spread=0,LightAt=null,FlatFill=false}});
        }));
        lensMode = Choice(lens, "主效果", ["关闭", "自然胶片", "CCD 直闪", "蓝调胶片", "CRT 扫描线", "像素化", "风切拖影", "棱片破碎"]);
        lensMode.SelectionChanged += async (_, _) =>
        {
            if (settingPreset) return;
            if (lensMode.SelectedIndex > 0 && V("lensAmount") == 0) postSliders["lensAmount"].Value = 55;
            else await PostChanged();
        };
        SliderRow(lens, "lensAmount", "主效果强度", 0, 100, 0);
        SliderRow(lens, "grain", "胶片颗粒", 0, 100, 0);
        var lensDetails = AddMoreOptions(lens);
        SliderRow(lensDetails, "lensScale", "尺度 / 拖影长度", 5, 100, 35);
        SliderRow(lensDetails, "lensAngle", "拖影与破碎方向 °", -180, 180, 0);
        SliderRow(lensDetails, "vignette", "暗角", 0, 100, 0);
        SliderRow(lensDetails, "halation", "高光暖边（卤化）", 0, 100, 0);
        SliderRow(lensDetails, "lensDispersion", "边缘色散", 0, 100, 0);
        lensDetails.Children.Add(ActionButton("重掷颗粒与碎片", async () =>
        {
            grainSeed = Random.Shared.Next();
            await PostChanged();
        }));

        inspectionMode = Choice(portrait, "检查视图（仅预览）", ["正常", "瑕疵与明暗", "饱和度", "偏色", "溢出 · 红亮蓝暗",
            "低频色块", "高频纹理", "蒙版"]);
        inspectionMode.SelectionChanged += async (_, _) =>
        {
            if (Selected == null || loading || Busy) return;
            if (CompareEffect.IsChecked != true) CompareEffect.IsChecked = true;
            else await RenderPreview();
        };
        paintOnly = new CheckBox { Content = "仅修涂抹区", Margin = new Thickness(0, 6, 0, 3),
            Foreground = (Brush)FindResource("Muted"),
            ToolTip = "在「蒙版」的「手绘保护」里涂出修饰范围。其他工具仍使用原来的保护蒙版。" };
        paintOnly.Checked += async (_, _) =>
        {
            if (!settingPreset && IsLoaded && Selected?.GetProtectionMask() == null) OpenHandMask();
            await PostChanged();
        };
        paintOnly.Unchecked += async (_, _) => await PostChanged();
        portrait.Children.Add(paintOnly);
        SliderRow(portrait, "soften", "磨皮去色块", 0, 100, 0);
        SliderRow(portrait, "sharpen", "高频纹理 / 局部锐化", 0, 100, 0);
        SliderRow(portrait, "neutral", "中性灰明暗", -100, 100, 0);
        var portraitDetails = AddMoreOptions(portrait);
        SliderRow(portraitDetails, "frequencySize", "高低频半径（短边 %）", .1, 8, .65, .05);
        SliderRow(portraitDetails, "dodge", "提亮曲线", 0, 100, 0);
        SliderRow(portraitDetails, "burn", "压暗曲线", 0, 100, 0);
        SliderRow(portraitDetails, "contrast", "局部反差", -100, 100, 0);
        SliderRow(portraitDetails, "heal", "笔刷选区内容修补", 0, 100, 0);
        SliderRow(portraitDetails, "maskFeather", "修饰边缘羽化", 0, 100, 0);
        var merged = new Button { Content = "导出合成副本…", Margin = new Thickness(0, 5, 0, 0) };
        merged.Click += Export_Click;
        portrait.Children.Add(merged);
    }

    private StackPanel AddMoreOptions(Panel section)
    {
        var details = new StackPanel();
        section.Children.Add(new Expander { Content = details, Style = (Style)FindResource("MoreOptions") });
        return details;
    }

    private static Button ActionButton(string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(4, 5, 4, 5) };
        button.Click += async (_, _) => await action();
        return button;
    }

    private ComboBox Choice(Panel section, string label, string[] choices)
    {
        section.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("ParameterLabel"), Margin = new Thickness(0, 4, 0, 3) });
        var box = new ComboBox { ItemsSource = choices, SelectedIndex = 0, Style = (Style)FindResource("PostSelect") };
        AutomationProperties.SetName(box, label);
        section.Children.Add(box);
        return box;
    }

    private GlideSlider SliderRow(Panel section, string key, string title, double min, double max, double initial,
        double tick = 1, string? tip = null, string? unit = null, bool recordSettings = true)
    {
        var header = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var value = new TextBox { Width = 50, Style = (Style)FindResource("ValueEntry") };
        FrameworkElement number = value;
        if (unit != null)
        {
            var display = new Grid { Width = 61 };
            value.Width = double.NaN;
            display.Children.Add(value);
            display.Children.Add(new TextBlock { Text = unit, Style = (Style)FindResource("UnitLabel") });
            number = display;
        }
        DockPanel.SetDock(number, Dock.Right);
        header.Children.Add(number);
        var group = key switch
        {
            "Radius" => Link("柔度", "增大范围时，同步柔化光晕和发光阈值过渡。", ("Softness", 6), ("Knee", 4)),
            "Protection" => Link("限幅", "加强高光保护时，同时降低最亮光源的贡献。", ("Ceiling", -.45)),
            "spaceRange" => Link("羽化", "扩大空间特效时，同步柔化边缘。", ("spaceFeather", .4)),
            "soften" => Link("纹理", "磨皮时保留部分高频细节，避免皮肤显得过平。", ("sharpen", .28)),
            "highlights" => Link("阴影", "压低高光时，轻提暗部衣纹。", ("shadows", .32)),
            "grain" => Link("暗角", "增加颗粒时，轻微压暗画面四角。", ("vignette", .3)),
            _ => null
        };
        var label = new TextBlock { Text = title, Style = (Style)FindResource("ParameterLabel"),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
        header.Children.Add(label);
        section.Children.Add(header);
        var slider = new GlideSlider
        {
            Minimum = min, Maximum = max, Value = initial, DefaultValue = initial, TickFrequency = tick,
            SmallChange = tick, LargeChange = 5 * tick, IsSnapToTickEnabled = true, ToolTip = tip
        };
        AutomationProperties.SetName(slider, title);
        AutomationProperties.SetName(value, title + "数值");
        value.SetBinding(TextBox.TextProperty, new Binding(nameof(Slider.Value))
        {
            Source = slider, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            StringFormat = tick == 1 ? "F0" : (unit != null ? "F1" : "0.##")
        });
        value.Name = key + "Value";
        RegisterName(value.Name, value);
        slider.Name = key + "Slider";
        RegisterName(slider.Name, slider);
        value.PreviewKeyDown += ValueEditor_KeyDown;
        value.GotKeyboardFocus += ValueEditor_Focus;
        label.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) slider.ResetToDefault(); };
        slider.GestureStarted += SettingGesture_Started;
        slider.GestureCompleted += SettingGesture_Completed;
        group?.Invoke(slider);
        if (recordSettings) slider.ValueChanged += Settings_Changed;
        section.Children.Add(slider);
        postSliders.Add(key, slider);
        return slider;

        Action<GlideSlider> Link(string name, string help, params (string Key, double Ratio)[] links)
        {
            var toggle = new CheckBox { Content = "联动" + name, IsChecked = true, FontSize = 11,
                Foreground = (Brush)FindResource("Accent"), Margin = new Thickness(4, 0, 6, 0),
                ToolTip = help + " 按住 Ctrl 拖动可临时单独调整，取消勾选可关闭联动。" };
            DockPanel.SetDock(toggle, Dock.Right);
            header.Children.Add(toggle);
            return primary =>
            {
                double anchor = 0;
                double[]? baseline = null;
                primary.GestureStarted += (_, _) => baseline = null;
                primary.GestureCompleted += (_, _) => baseline = null;
                primary.ValueChanged += (_, change) =>
                {
                    if (settingPreset || loading || Busy || Selected == null || toggle.IsChecked != true ||
                        System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control))
                    {
                        baseline = null;
                        return;
                    }
                    GlideSlider Target(string id) => id == "Ceiling" ? CeilingSlider : postSliders[id];
                    if (baseline == null || !draggingSetting)
                    {
                        baseline = links.Select(l => Target(l.Key).Value).ToArray();
                        anchor = change.OldValue;
                    }
                    // Commit the group as one adjustment through the primary slider's normal handler.
                    settingPreset = true;
                    try
                    {
                        for (int i = 0; i < links.Length; i++)
                        {
                            var target = Target(links[i].Key);
                            double next = baseline[i] + (change.NewValue - anchor) * links[i].Ratio;
                            target.Value = Math.Clamp(Math.Round(next), target.Minimum, target.Maximum);
                        }
                    }
                    finally { settingPreset = false; }
                };
            };
        }
    }

    private double V(string key) => postSliders[key].Value;
    private void Put(string key, double value) => postSliders[key].Value = value;

    private GlowOptics ReadOptics() => new(V("exposure"), V("tint") / 100, V("dispersion") / 100,
        V("starLength") == 1 ? null : V("starLength"), V("starAngle"),
        V("starAxes") == 2 ? 0 : (int)V("starAxes"), V("anamorphic") / 100,
        V("blackProtection")/100,V("colorGuard")/100);
    private SpaceSettings ReadSpace() => new((SpaceEffect)spaceMode.SelectedIndex, V("spaceAmount") / 100,
        V("spaceRange") / 100, V("spaceAngle"), V("spaceFeather") / 100, V("spaceLight") / 100,
        spaceCenter?.X ?? .5, spaceCenter?.Y ?? .5, savedSpacePath,
        (int)V("particleCount")==50 ? 0 : (int)V("particleCount"),
        (int)V("particleSize")==100 ? 0 : (int)V("particleSize"),(int)V("particlePattern"),fxVariant,fxMask,fxHidden,fxOthers,fxSlot,ReadFxScene());
    private LensSettings ReadLens() => new((LensEffect)lensMode.SelectedIndex, V("lensAmount") / 100,
        V("lensScale") / 100, V("lensAngle"), V("grain") / 100, V("vignette") / 100,
        V("halation") / 100, V("lensDispersion") / 100, grainSeed,(int)V("lampFill"),(int)V("lampWarm"),
        V("lampWidth")==45?0:(int)V("lampWidth"),lampPosition,sculptLight.IsChecked!=true);
    private PortraitSettings ReadPortrait() => new(V("soften") / 100, V("sharpen") / 100, V("dodge") / 100,
        V("burn") / 100, V("frequencySize") / 100, paintOnly.IsChecked == true, V("neutral") / 100,
        V("heal") / 100, V("contrast") / 100, V("maskFeather") / 100);

    private void SetPostControls(BloomSettings s)
    {
        var o = s.Optics;
        Put("exposure", o.Exposure); Put("tint", o.Tint * 100); Put("dispersion", o.Dispersion * 100);
        Put("starLength", o.StarLength ?? 1); Put("starAngle", o.Angle); Put("starAxes", o.StarAxes == 0 ? 2 : o.StarAxes);
        Put("anamorphic", o.Anamorphic * 100);
        Put("blackProtection",o.BlackProtection*100);Put("colorGuard",o.ColorGuard*100);
        var sp = s.Space;
        SetFxScene(sp.Scene);
        fxOthers=sp.Others;fxSlot=sp.Slot;fxHidden=sp.Hidden;fxMask=sp.LocalMask;fxVariant=sp.Variant;
        spaceMode.SelectedIndex = Enum.IsDefined(sp.Mode) ? (int)sp.Mode : 0;
        Put("spaceAmount", sp.Amount * 100); Put("spaceRange", sp.Range == 0 ? 26 : sp.Range * 100);
        Put("spaceAngle", sp.Angle); Put("spaceFeather", sp.Feather == 0 ? 65 : sp.Feather * 100);
        Put("spaceLight", sp == default ? 35 : sp.Light * 100);
        Put("particleCount",sp.Density==0?44:sp.Density);
        Put("particleSize",sp.ParticleSize==0?100:sp.ParticleSize);
        Put("particlePattern",sp.Pattern);
        spaceCenter = sp.X == .5 && sp.Y == .5 || sp == default ? null : new MaskPoint(sp.X, sp.Y);
        savedSpacePath = sp.Path;
        RefreshFxNames();
        var l = s.Lens;
        lampPosition=l.LightAt;
        RefreshLampGuide();
        sculptLight.IsChecked=!l.FlatFill;
        lampPick.IsChecked=false;
        Put("lampFill",l.Fill);Put("lampWarm",l.Temperature);Put("lampWidth",l.Spread==0?45:l.Spread);
        lensMode.SelectedIndex = Enum.IsDefined(l.Mode) ? (int)l.Mode : 0;
        Put("lensAmount", l.Amount * 100); Put("lensScale", l.Scale == 0 ? 35 : l.Scale * 100);
        Put("lensAngle", l.Angle); Put("grain", l.Grain * 100); Put("vignette", l.Vignette * 100);
        Put("halation", l.Halation * 100); Put("lensDispersion", l.Dispersion * 100); grainSeed = l.Seed;
        var p = s.Portrait;
        Put("soften", p.Soften * 100); Put("sharpen", p.Sharpen * 100); Put("dodge", p.Dodge * 100); Put("burn", p.Burn * 100);
        Put("frequencySize", p.Radius == 0 ? .65 : p.Radius * 100); paintOnly.IsChecked = p.PaintOnly;
        Put("neutral", p.Neutral * 100); Put("heal", p.Heal * 100); Put("contrast", p.Contrast * 100);
        Put("maskFeather", p.Feather * 100);
        RefreshSpaceGuide();
    }

    private async Task SaveSpaceMap()
    {
        if (Busy || loading || selectedDocument == null || Selected is not { } item) return;
        var settings = ReadSpace();
        if(SectionMix.Level(ReadSectionMix().Space)==0)
        {StatusLabel.Text="空间效果已关闭。请提高空间效果强度后再导出位移图。";return;}
        if (!settings.Active || settings.Mode>=SpaceEffect.Snow)
        {
            StatusLabel.Text = "先选择热浪、气流或刀光，再导出位移图。";
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出 RGB 16 位位移图", Filter = "PNG 图像|*.png",
            FileName = Path.GetFileNameWithoutExtension(item.InputPath) + "_displacement.png"
        };
        if (dialog.ShowDialog(this) != true) return;
        if (Busy || loading) return;
        if (string.Equals(dialog.FileName, item.InputPath, StringComparison.OrdinalIgnoreCase))
        {
            StatusLabel.Text = "请选择另一个文件名，以保留输入图像。";
            return;
        }
        int w = selectedDocument.Width, h = selectedDocument.Height;
        var mask = item.GetProtectionMask();
        string destination = dialog.FileName;
        string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var stop = new CancellationTokenSource();
        batchStop = stop;
        UpdateControls();
        StopButton.Visibility = Visibility.Collapsed;
        try
        {
            StatusLabel.Text = "正在导出 RGB 16 位位移图…";
            await Task.Run(() =>
            {
                var pixels = PhotoEffects.SpaceMap(w, h, settings, MaskRaster.Render(mask, w, h));
                var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb48, null, pixels, checked(w * 6));
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = new FileStream(staging, FileMode.CreateNew))
                    encoder.Save(stream);
                File.Move(staging, destination, overwrite: true);
            });
            StatusLabel.Text = "位移图已保存 · " + Path.GetFileName(destination);
        }
        catch (Exception ex)
        {
            GlowLog.Write("map.export.failed", new { destination }, ex);
            StatusLabel.Text = "无法导出位移图。" + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(batchStop, stop)) batchStop = null;
            FileSafety.DeleteTemporary(staging);
            UpdateControls();
        }
    }

    private async Task PostChanged()
    {
        if (Selected == null || settingPreset || Busy || loading) return;
        RecordSettings();
        RefreshSpaceGuide();
        await RenderPreview();
    }

    private bool StartSpaceGesture(Point point)
    {
        if (postTab != 1 || Busy || loading || Selected is not { CanInclude: true } ||
            (placePoint.IsChecked != true && drawPath.IsChecked != true) || !PreviewCanvas.IsMouseOver)
            return false;
        fxScene=fxScene with {Random=false,Zone=null};
        fxZone.Content="圈选范围…";fxHint.Text="按位置和路径分布";
        spaceCenter = ToMaskPoint(point);
        if (drawPath.IsChecked == true && ImageViewport.CaptureMouse())
        {
            spaceStroke = [spaceCenter.Value];
            RefreshSpaceGuide();
            return true;
        }
        savedSpacePath = null;
        placePoint.IsChecked = false;
        _ = PostChanged();
        return true;
    }

    private void ExtendSpaceGesture(Point point)
    {
        if (spaceStroke is not { } path) return;
        var next = ToMaskPoint(point);
        var previous = path[^1];
        if (Math.Abs(next.X - previous.X) + Math.Abs(next.Y - previous.Y) < .006) return;
        if (path.Count >= 48)
            for (int i = path.Count - 2; i > 0; i -= 2) path.RemoveAt(i);
        path.Add(next);
        RefreshSpaceGuide();
    }

    private void FinishSpaceGesture()
    {
        if (spaceStroke is not { } path) return;
        spaceStroke = null;
        savedSpacePath = PhotoEffects.EncodePath(path);
        drawPath.IsChecked = false;
        _ = PostChanged();
    }

    private void RefreshSpaceGuide()
    {
        if (SpaceGuide == null) return;
        SpaceGuide.Children.Clear();
        if (postTab != 1 || original == null || (showGuide.IsChecked != true && drawPath.IsChecked != true && placePoint.IsChecked != true)
            || holdingOriginal || CompareOriginal.IsChecked == true ||
            !double.IsFinite(PreviewCanvas.Width) || !double.IsFinite(PreviewCanvas.Height))
            return;
        IReadOnlyList<MaskPoint> points = spaceStroke is { } stroke ? stroke : PhotoEffects.DecodePath(savedSpacePath);
        Point Map(MaskPoint p) => new(p.X * PreviewCanvas.Width, p.Y * PreviewCanvas.Height);
        var brush = (Brush)FindResource("Accent");
        if(fxScene.Zone is {Length:>=3} zone){
            var path=new PointCollection(zone.Select(Map));path.Add(path[0]);
            SpaceGuide.Children.Add(new Polyline {Points=path,Stroke=brush,StrokeThickness=1.2,StrokeDashArray=[3,3],Opacity=.66});
            return;
        }
        if(fxScene.Random)return;
        if (points.Count > 1)
        {
            SpaceGuide.Children.Add(new Polyline { Points = new PointCollection(points.Select(Map)), Stroke = brush,
                StrokeThickness = 1.4, StrokeDashArray = [3, 2], Opacity = .82 });
        }
        else if (spaceCenter is { } center)
        {
            var p = Map(center);
            var marker = new Ellipse { Width = 12, Height = 12, Stroke = brush, StrokeThickness = 1.5 };
            Canvas.SetLeft(marker, p.X - 6);
            Canvas.SetTop(marker, p.Y - 6);
            SpaceGuide.Children.Add(marker);
        }
    }
}
