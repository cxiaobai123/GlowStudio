using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private bool cleaning, freePainting;
    private Button pickObjects=null!;
    private Button freePaint=null!;
    private async Task OpenFreePaint()
    {
        if(EditingScene is not {} d || Selected is not { Regions:not null } item ) return;
        cleanEngine.SelectedIndex=d.Engine==1?0:d.Engine;
        cleanSize.SelectedIndex=SizeRow(d.Resolution>=3?d.Resolution:6);
        cleanPrompt.Text=d.Prompt;
        refineScene.IsChecked=rebuildScene.IsChecked=true;
        ((RadioButton)ToolTabs.Children[4]).IsChecked=true;
        if(Selected==item && !cleaning) await ToggleCleanup(free:true);
    }
    private CancellationTokenSource? cleanupRequest;
    private readonly StackPanel cleanPanel = new() { Visibility = Visibility.Collapsed };
    private readonly WrapPanel removePeople = new();
    private readonly WrapPanel categories = new();
    private ComboBox cleanEngine=null!,cleanSize=null!;
    private readonly StackPanel cleanOptions=new(), cleanQwen=new();
    private readonly TextBox cleanPrompt=PromptBox(48);
    private readonly CheckBox refineScene = new() { Content = "AI 精修红区", Margin = new Thickness(4,4,0,5) };
    private readonly CheckBox rebuildScene = new() { Content = "高清局部重绘 · 只改红区",
        ToolTip = "关闭后保留局部快速修补，只用模型轻补纹理。" };
    private bool scanning;
    private readonly TextBlock cleanupHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3,4,3,4) };
    private Button openClean = null!, undoClean = null!, keepOne = null!, runClean = null!;
    private PartKey EditPart(BatchItem item) => cleaning ? (freePainting ? RegionMask.FreeKey : RegionMask.CleanupKey) : item.CurrentPart;

    private bool PickRemoval(Point point)
    {
        var mods = System.Windows.Input.Keyboard.Modifiers;
        if (freePainting || !cleaning || !IsOnPhoto(point) || !CanEditProtection || cleanupRequest != null ||
            (mods & (System.Windows.Input.ModifierKeys.Shift | System.Windows.Input.ModifierKeys.Control)) == 0 ||
            Selected?.Regions is not { Owners: { } ids } r) return false;
        int x = Math.Clamp((int)(point.X * r.Width / PreviewCanvas.ActualWidth), 0, r.Width - 1);
        int y = Math.Clamp((int)(point.Y * r.Height / PreviewCanvas.ActualHeight), 0, r.Height - 1);
        int id = ids[y * r.Width + x];
        if (id == 0) { cleanupHint.Text = "这里没识别到人，请点衣服内部，或直接涂抹。"; return true; }
        if (mods.HasFlag(System.Windows.Input.ModifierKeys.Control))
        {
            if (Selected is { } item) _ = ChangeHero(item, id);
            return true;
        }
        var fix = r.Fix(RegionMask.CleanupKey);
        if (id == fix.Hero) { cleanupHint.Text = "主角已锁定。Ctrl 点击其他人物可换主角。"; return true; }
        var targets = fix.Targets;
        TargetPeople(targets.Contains(id) ? targets.Where(i => i != id).ToArray() : [.. targets, id]);
        return true;
    }

    private void CreateCleanup(Panel panel)
    {
        var tools = new UniformGrid { Columns = 2, Margin = new Thickness(0,2,0,4) };
        panel.Children.Add(tools);
        openClean = ActionButton("AI 清场", ()=>ToggleCleanup());
        undoClean = ActionButton("撤销清场", async () =>
        {
            if (!CanEditProtection || Selected is not { Regions: { } r } item) return;
            int index=Array.FindLastIndex(r.Layers,l=>l.Recipe?.Mode==6 && l.Painted!=null);
            if(index<0 && r.Repairs.Length==0)return;
            if (cleaning) EndFix();
            if(index>=0)
            {
                item.CompositeDraft.Remember(r.Layers);
                item.Regions=r with {Layers=r.Layers.Where((_,i)=>i!=index).ToArray()};
                item.CompositeDraft.Selected=Math.Clamp(item.CompositeDraft.Selected,-1,item.Regions.Layers.Length-1);
            }
            else item.Regions = r with { Repairs = r.Repairs[..^1] };
            MarkLocallyAdjusted(item);
            SyncPart(item);
            await RenderPreview(immediate: true);
        });
        tools.Children.Add(openClean);
        tools.Children.Add(undoClean);
        panel.Children.Add(cleanPanel);
        cleanPanel.Children.Add(cleanupHint);
        cleanPanel.Children.Add(categories);
        cleanPanel.Children.Add(removePeople);
        cleanPanel.Children.Add(pickObjects=ActionButton("逐个选择 · 灯架、杂物与远处路人…",PickObjects));
        cleanPanel.Children.Add(refineScene);
        cleanPanel.Children.Add(cleanOptions);
        cleanOptions.Visibility=Visibility.Collapsed;
        cleanEngine=Choice(cleanOptions,"精修模型",Engines);
        cleanEngine.SelectedIndex=preferences.Engine;
        cleanSize=Choice(cleanOptions,"局部生成尺寸",OrderedSizes);
        cleanSize.SelectedIndex=SizeRow(preferences.Resolution);
        cleanOptions.Children.Add(cleanQwen);
        cleanQwen.Children.Add(rebuildScene);
        cleanQwen.Children.Add(new TextBlock {Text="仅重建红区 · 千问限研究和评估，商用需另行授权。",FontSize=11,TextWrapping=TextWrapping.Wrap});
        AddPromptPicker(cleanQwen,cleanPrompt);
        cleanPrompt.Text=PromptLibrary.Value.FirstOrDefault(e=>e.Title=="场照清场")?.Content ?? "清除路人和摄影器材，保持场馆透视和原有光线。";
        cleanQwen.Children.Add(cleanPrompt);
        void ModelChanged(){
            cleanSize.IsEnabled=cleanEngine.SelectedIndex!=1;
            cleanQwen.Visibility=cleanSize.IsEnabled?Visibility.Visible:Visibility.Collapsed;
        }
        cleanEngine.SelectionChanged+=(_,_)=>ModelChanged();
        ModelChanged();
        refineScene.Checked+=(_,_)=>cleanOptions.Visibility=Visibility.Visible;
        refineScene.Unchecked+=(_,_)=>cleanOptions.Visibility=Visibility.Collapsed;
        var actions = new UniformGrid { Columns = 2 };
        cleanPanel.Children.Add(actions);
        keepOne = ActionButton("扫描背景", ScanScene);
        actions.Children.Add(keepOne);
        runClean = ActionButton("清除红区", ()=>RunCleanup());
        actions.Children.Add(runClean);
        cleanPanel.Children.Add(ActionButton("API 重绘红区 · FLUX Fill",()=>cleanupRequest==null?RunCleanup(true):Task.CompletedTask));
    }

    private async Task ChangeHero(BatchItem item, int id)
    {
        if (freePainting || !cleaning || item != Selected || cleanupRequest != null || item.Regions is not { } r) return;
        item.LocalPerson = id;
        item.LocalArea = GlowArea.Person;
        SyncPart(item);
        if (r.Fix(RegionMask.CleanupKey).Hero != id) await ScanScene();
    }

    private async Task ToggleCleanup(bool fromScene=false,bool free=false)
    {
        if (cleaning) { EndFix(); return; }
        if (!CanEditProtection || Selected?.Regions == null || activeBrush != null) return;
        if (fixing) EndFix();
        cleaning = true;
        freePainting=free;
        localPanel.Visibility = Visibility.Collapsed;
        cleanPanel.Visibility = Visibility.Visible;
        BeginFix(false);
        if(free) return;
        if (Selected is { Regions: { } region, LocalPerson: > 0 } item)
        {
            var draft = region.Fix(RegionMask.CleanupKey);
            if(fromScene && !draft.Active && (draft.Hero!=item.LocalPerson || draft.Scene==null)) await ScanScene();
            else if (draft.Hero > 0 && draft.Hero != item.LocalPerson) await ChangeHero(item, draft.Hero);
            else if (!draft.Active && region.Repairs.Length == 0) await ScanScene();
        }
    }

    private async Task ScanScene()
    {
        if (!cleaning || cleanupRequest != null || !CanEditProtection || selectedDocument is not { } doc ||
            Selected is not { Regions: { Owners: not null } r, LocalPerson: > 0 } item) return;
        int hero = item.LocalPerson;
        using var request = cleanupRequest = new CancellationTokenSource();
        scanning = true;
        UpdateControls();
        SyncCleanup(item);
        cleanupHint.Text = $"保留人物 {hero} · 本地识别路人、灯架、线缆与杂物…";
        string? message = null;
        byte[]? scene = null;
        try
        {
            scene = await SceneWorker.Scan(preview.Pixels, preview.Width, preview.Height,
                doc.WorkingSpace, r, hero, request.Token);
        }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            GlowLog.Write("cleanup.scan", error: ex);
            message = "背景扫描未完成，可重新扫描或手涂。" + ex.Message;
        }
        finally
        {
            if (cleanupRequest == request)
            {
                cleanupRequest = null;
                scanning = false;
                UpdateControls();
                if (cleaning && Selected == item) SyncCleanup(item);
            }
        }
        if (!cleaning || Selected != item || doc != selectedDocument ||
            item.Regions != r || item.LocalPerson != hero || !CanEditProtection) return;
        if (scene == null || request.IsCancellationRequested)
        {
            if (r.Fix(RegionMask.CleanupKey).Hero is > 0 and var old && old != hero)
            {
                item.LocalPerson = old;
                SyncPart(item);
            }
            cleanupHint.Text = message ?? "已取消扫描。";
            return;
        }
        var previous = r.Fix(RegionMask.CleanupKey);
        showFix.IsChecked = true;
        SaveFix(previous with { Hero = hero, Scene = scene,
            Targets = Enumerable.Range(1, r.People).Where(id => id != hero).ToArray(),
            Grow = previous.Active ? previous.Grow : 2, Feather = previous.Active ? previous.Feather : 1 });
    }

    private void TargetPeople(int[] ids)
    {
        if (Selected?.Regions is not { } r || cleanupRequest != null) return;
        var fix = r.Fix(RegionMask.CleanupKey);
        if (fix.Targets.Length == 0 && !fix.Active && ids.Length != 0) fix = fix with { Grow = 2, Feather = 1 };
        showFix.IsChecked = true;
        SaveFix(fix with { Targets = ids });
    }

    private void SyncCleanup(BatchItem item)
    {
        var r = item.Regions;
        bool running = cleanupRequest != null;
        openClean.Content = cleaning ? "退出清场" : "AI 清场";
        openClean.IsEnabled = r != null;
        int steps = r==null?0:r.Repairs.Length+r.Layers.Count(l=>l.Recipe?.Mode==6 && l.Painted!=null);
        undoClean.Content = steps == 0 ? "撤销清场" : $"撤销清场  ({steps})";
        undoClean.IsEnabled = steps > 0 && !running;
        clearPart.Content = cleaning ? "清空红区" : "恢复 AI";
        clearPart.ToolTip = cleaning ? "清除当前清场标记，可撤销。" : "只恢复本区的 AI 边界，保留辉光和色彩。可撤销。";
        if (!cleaning || r == null) return;
        var fix = r.Fix(RegionMask.CleanupKey);
        runClean.Content = running ? (scanning ? "取消扫描" : "取消处理") : "清除红区";
        keepOne.IsEnabled = !running && r.People > 0 && item.LocalPerson > 0;
        keepOne.Content = item.LocalPerson > 0 ? $"留 {item.LocalPerson} · 扫描背景" : "扫描背景";
        personChoice.IsEnabled = !running && r.People > 0;
        cleanOptions.IsEnabled = refineScene.IsEnabled = categories.IsEnabled = !running;
        pickObjects.Visibility=!freePainting && fix.Scene!=null ? Visibility.Visible:Visibility.Collapsed;
        pickObjects.IsEnabled=!running;
        keepOne.Visibility=removePeople.Visibility=categories.Visibility=refineScene.Visibility=rebuildScene.Visibility=freePainting?Visibility.Collapsed:Visibility.Visible;
        cleanEngine.IsEnabled=cleanSize.IsEnabled=!freePainting;
        if(freePainting)
        {
            fixTools.IsEnabled=fixBar.IsEnabled=!running;
            personChoice.IsEnabled=false;
            openClean.Content=finishPart.Content="退出重绘";
            runClean.Content=running?"取消处理":"重绘红区";
            if(!running) cleanupHint.Text="补选要改的地方，擦除多余红色。可涂到脸、假发和衣服，保护画笔仍有效。";
            return;
        }
        cleanSize.IsEnabled=cleanEngine.SelectedIndex!=1;
        categories.Children.Clear();
        if (fix.Scene is { } map)
        {
            int flags = 0;
            foreach (byte value in map) flags |= value;
            foreach (var (bit,title) in new[] { (1,"远处路人"), (2,"摄影器材"), (4,"临时杂物"), (8,"阴影倒影") })
            {
                var box = new CheckBox { Content = title, IsEnabled = (flags & bit) != 0,
                    IsChecked = (flags & bit & fix.Categories) != 0, Margin = new Thickness(4,3,8,3) };
                box.Click += (_, _) => { showFix.IsChecked = true; SaveFix(fix with { Categories = fix.Categories ^ bit }); };
                categories.Children.Add(box);
            }
        }
        removePeople.IsEnabled = !running;
        fixTools.IsEnabled = !running;
        fixBar.IsEnabled = !running;
        if (!running)
            cleanupHint.Text = r.People == 0 ? "未分出人物。请手涂杂物，注意避开主角。" :
                fix.Hero > 0 ? $"已锁定人物 {fix.Hero} · Ctrl 点人换主角。灰色类别未检出。绿色保护，红色删除，黄框为参考范围。" :
                "点扫描背景自动清场，或手涂需要清除的区域。";
        if (!running && !(refineScene.IsChecked==true && rebuildScene.IsChecked==true && cleanEngine.SelectedIndex!=1 && SelectedSize(cleanSize)>=3) && r.Layers.Any(l=>l.Background && l.Visible && l.Amount>0))
            cleanupHint.Text += " 当前有换景层覆盖原场馆，请先到合成页隐藏该层。";
        removePeople.Children.Clear();
        var ids = r.Fix(RegionMask.CleanupKey).Targets;
        for (int i = 1; i <= r.People; i++)
        {
            if (i == fix.Hero) continue;
            int id = i;
            var check = new CheckBox { Content = $"移除 {id}", IsChecked = ids.Contains(i), Margin = new Thickness(4,4,8,4) };
            check.Click += (_, _) => TargetPeople(check.IsChecked == true ? [.. ids, id] : ids.Where(x => x != id).ToArray());
            removePeople.Children.Add(check);
        }
    }

    private void CloseCleanup()
    {
        if (!cleaning) return;
        cleanupRequest?.Cancel();
        cleanupRequest = null;
        scanning = false;
        UpdateControls();
        cleaning = false;
        freePainting=false;
        fixBar.IsEnabled=true;
        personChoice.IsEnabled=Selected?.Regions?.People>0;
        cleanPanel.Visibility = Visibility.Collapsed;
        fixTools.IsEnabled = true;
        localPanel.Visibility = Visibility.Visible;
    }

    private async Task RunCleanup(bool online=false)
    {
        if (cleanupRequest != null) { cleanupRequest.Cancel(); return; }
        if (!cleaning || !CanEditProtection || Selected is not { Regions: { } r } item ||
            fixPreview == null || selectedDocument is not { } doc || activeBrush != null) return;
        var paintKey=EditPart(item);
        bool free=freePainting;
        var mask = (byte[])fixPreview.Clone();
        if (displayedProtection is { } protect)
            for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(mask[i] * (255 - protect[i]) / 255);
        if (!mask.Any(v => v != 0)) { cleanupHint.Text = free?"请先涂选要重绘的区域。":"没有可清除的区域。请涂杂物或勾选要删除的人。"; return; }
        if (mask.All(v => v > 0)) { cleanupHint.Text = "需要保留一部分周围环境，才能补回背景。"; return; }
        var cloud=online?FalDialog(this,"API 局部重绘 · FLUX Fill",$"发送红区附近的裁剪图、黑白蒙版和描述。大范围选区可能包含整图。只有红区会写入新图层。\n描述  {cleanPrompt.Text}"):null;
        if(online&&(cloud==null||Selected!=item||item.Regions!=r||!cleaning))return;
        using var request = cleanupRequest = new CancellationTokenSource();
        bool refine = refineScene.IsChecked == true;
        bool flux=cleanEngine.SelectedIndex==2,qwen=cleanEngine.SelectedIndex!=1;
        bool exact=SelectedSize(cleanSize)>=3;
        string prompt=cleanPrompt.Text;
        int resolution=SceneEdge(SelectedSize(cleanSize));
        var restored=item.CompositeDraft.Restored;
        if(restored?.Mode!=6 || restored.Freehand!=free || restored.Engine!=cleanEngine.SelectedIndex || restored.Resolution!=SelectedSize(cleanSize)) restored=null;
        if(restored is {Edge:>=512 and <=4096}) resolution=restored.Edge;
        int context=restored is {Context:>=5 and <=80}?restored.Context:preferences.Context;
        var before=SceneState.Capture(item);
        before=before with { Form=before.Form with {Mode=6,Prompt=prompt,Subject=item.LocalPerson,Engine=cleanEngine.SelectedIndex,Resolution=SelectedSize(cleanSize)} };
        UpdateControls();
        SyncCleanup(item);
        cleanupHint.Text = online?"正在准备 API 重绘…":"正在准备本地模型…";
        var progress = new Progress<string>(s => { if (cleanupRequest == request) cleanupHint.Text = s; });
        try
        {
            bool rebuild=refine && qwen && rebuildScene.IsChecked==true;
            if(cloud!=null || rebuild && exact)
            {
                var d=item.CompositeDraft;
                var space=doc.WorkingSpace;
                var frozenHand=item.GetProtectionMask();
                int engine=cleanEngine.SelectedIndex,size=SelectedSize(cleanSize);
                int steps=restored is {Steps:>=1 and <=80}?restored.Steps:flux?preferences.FluxSteps:preferences.QwenSteps;
                double cfg=restored is {Cfg:>=1 and <=8}?restored.Cfg:preferences.FluxCfg/10d;
                int seed=item.CompositeDraft.FixedSeed??Random.Shared.Next(1,int.MaxValue-5);
                var plan=new QueuePlan(1,free?"自由重绘":"精准清场",new SceneRecipe(6,engine,size,steps,seed,"当前合成",prompt,"","",0,1,false,resolution,cfg,context,free),paintKey);
                if(cloud==null && queueSwitch.IsChecked==true){
                    EnqueueAi(item,plan.Label,before,plan);
                    cleanupRequest=null;EndFix();UpdateControls();
                }else{
                    var receive=await RunPlan(item,doc,before,plan,request.Token,progress,cloud);
                    if(Selected==item && cleaning && item.Regions==r)await receive();
                }
                return;
            }
            var canvas=preview;
            if(!exact || !qwen){canvas=await Task.Run(()=>doc.MakePreview(1700),request.Token);}
            if(refine && qwen && exact || canvas.Width!=preview.Width || canvas.Height!=preview.Height)
            {
                var hand=item.GetProtectionMask();
                var token=request.Token;
                if(refine && qwen && exact) canvas=await Task.Run(()=>rebuild?doc.MakePreview(Math.Max(doc.Width,doc.Height)):doc.MakePreview(resolution,true),token);
                mask=await Task.Run(()=>{
                    var key=paintKey;
                    var area=r.SampleArea(key.Area,canvas.Width,canvas.Height,token,key.Owner)!;
                    var locked=MaskRaster.Render(hand,canvas.Width,canvas.Height,cancellationToken:token);
                    if(locked!=null)
                        for(int i=0;i<area.Length;i++) area[i]=rebuild && exact && locked[i]<255 ? area[i] : (byte)(area[i]*(255-locked[i])/255);
                    return area;
                },token);
                if(!mask.Any(v=>v!=0) || mask.All(v=>v>0)) throw new InvalidDataException("高清清场选区无效，请检查红区。");
            }
            var patches = rebuild
                ? await SceneWorker.Rebuild(canvas.Pixels,canvas.Width,canvas.Height,doc.WorkingSpace,
                    r.Repairs,mask,prompt,resolution,progress,request.Token,flux,exact,preferences.Context)
                : await PartParser.Repair(canvas.Pixels, canvas.Width, canvas.Height, doc.WorkingSpace,
                    r.Repairs, mask, progress, request.Token);
            if (refine && !rebuild)
            {
                cleanupHint.Text = "正在重建红区纹理…";
                patches = await SceneWorker.Refine(canvas.Pixels, canvas.Width, canvas.Height, doc.WorkingSpace,
                    r.Repairs, patches, mask, request.Token,qwen,prompt,progress,resolution,flux,exact);
            }
            if (request.IsCancellationRequested || Selected != item || !cleaning || item.Regions != r ||
                !CanEditProtection || doc != selectedDocument) return;
            item.Regions = r.SetFix(RegionMask.CleanupKey, PartFix.Empty) with { Repairs = [.. r.Repairs, patches] };
            item.PartHistories.Remove(RegionMask.CleanupKey);
            fixedHits.Remove(RegionMask.CleanupKey);
            MarkLocallyAdjusted(item);
            EndFix();
            SceneTurn.Append(item,"局部清场",before,true);
            _=SaveRecovery([item]);
            partHint.Text = "清场已加入当前照片，可撤销。按住空格看原图。";
            await RenderPreview(immediate: true);
        }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            GlowLog.Write("cleanup.failed", error: ex);
            if (Selected == item && cleaning) StatusLabel.Text = "已保留红区。" + ex.Message +
                (free ? " 请退出重绘，在合成页调低生成尺寸再试。" : refine ? " 可取消勾选 AI 精修红区再试。" : "");
        }
        finally
        {
            if (cleanupRequest == request)
            {
                cleanupRequest = null;
                UpdateControls();
                if (Selected == item && cleaning) SyncCleanup(item);
            }
        }
    }
}
