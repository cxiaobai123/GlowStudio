using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace CaptureOneGlow;

internal sealed record QueuePlan(int Kind,string Label,SceneRecipe? Recipe,PartKey Target,SuperConfig? Super=null,
    int Slot=0,int Index=0,int Width=0,int Height=0,bool Texture=true)
{
    public SceneLayer? Output {get;set;}
    public ScenePlate? Enlarged {get;set;}
    public bool Failed {get;set;}
}

public partial class MainWindow
{
    private Task<Func<Task<bool>>> RunPlan(BatchItem item,TiffDocument doc,SceneState before,QueuePlan plan,CancellationToken cancel,IProgress<string> report,CloudEdit? cloud=null)
    {
        var d=item.CompositeDraft;
        var r=before.Region??throw new InvalidDataException("未找到合成图层。");
        if(plan.Kind==2){
            var config=plan.Super!;
            int w=plan.Width,h=plan.Height,index=plan.Index,model=config.Model;
            var layer=r.Layers[plan.Slot];
            var source=layer.Choices[index];
            double sharp=config.Sharp/100,strength=config.Detail/100;
            bool protect=config.Protect,color=config.LockColor;
            return Enhance(cancel,report);
        async Task<Func<Task<bool>>> Enhance(CancellationToken cancel,IProgress<string> report)
        {
            ScenePlate result;
            if(plan.Enlarged is {} ready) result=ready;
            else{
            byte[]? face=null;
            if(protect && (r.Face!=null || r.ParsedFaces!=null))
            {
                face=await Task.Run(()=>{
                    if(layer.Crop is not { } rect) return r.SampleArea(GlowArea.Face,source.Width,source.Height,cancel);
                    var all=r.SampleArea(GlowArea.Face,rect.FullW,rect.FullH,cancel);
                    if(all==null) return null;
                    var part=new byte[source.Width*source.Height];
                    for(int y=0;y<source.Height;y++)
                    for(int x=0;x<source.Width;x++)
                        part[y*source.Width+x]=all[(rect.Y+(int)((y+.5)*rect.H/source.Height))*rect.FullW+rect.X+(int)((x+.5)*rect.W/source.Width)];
                    return part;
                },cancel);
            }
            result=cloud!=null?await Task.Run(()=>cloud.Enlarge(source,w,h,index,strength,color,face,sharp,cancel),cancel):await SceneWorker.Upscale(source,model,w,h,strength,color,index,report,cancel,face,sharp);
            cancel.ThrowIfCancellationRequested();
            plan.Enlarged=result;
            }
            return async ()=>{
                if(Selected!=item || EditingScene==null || item.Regions is not {} current)return false;
                int position=Array.FindIndex(current.Layers,l=>l.Choices.Length>index && ReferenceEquals(l.Choices[index],source));
                if(position<0)throw new InvalidOperationException("原候选不在当前图层中，请先回到提交时的历史版本。");
                var layers=(SceneLayer[])current.Layers.Clone();
                var live=layers[position];
                layers[position]=live with {Choices=[..live.Choices,result],Choice=live.Choices.Length,Visible=true};
                var render=SetLayers(layers,position);
                d.Super=config;
                SceneTurn.Append(item,$"{w} × {h} 超分",before,false,config);
                _=SaveRecovery([item]);
                SyncLayers();
                await render;
                if(Selected==item && postTab==6){
                    sceneHint.Text=$"已添加 {result.Width} × {result.Height} 超分候选，原候选仍可选。";
                    superPanel.IsExpanded=true;superPanel.BringIntoView();
                }
                return true;
            };
        }

        }
        if(plan.Kind==1){
            var space=doc.WorkingSpace;
            var job=plan.Recipe!;
            int engine=job.Engine,size=job.Resolution,resolution=job.Edge,seed=job.Seed,steps=job.Steps,context=job.Context;
            double cfg=job.Cfg;
            bool free=job.Freehand,flux=engine==2;
            var paintKey=plan.Target;
            string prompt=job.Request;
            return GeneratePatch(cancel,report);
                async Task<Func<Task<bool>>> GeneratePatch(CancellationToken token,IProgress<string> report)
                {
                    SceneLayer patch;
                    if(plan.Output is {} ready) patch=ready;
                    else{
                    var hand=before.Hand;
                    var canvas=await Task.Run(()=>doc.MakePreview(Math.Max(doc.Width,doc.Height)),token);
                    var mask=await Task.Run(()=>{
                        var area=r.SampleArea(paintKey.Area,canvas.Width,canvas.Height,token,paintKey.Owner)!;
                        var locked=MaskRaster.Render(hand,canvas.Width,canvas.Height,cancellationToken:token);
                        if(locked!=null)
                            for(int i=0;i<area.Length;i++)if(locked[i]!=0)area[i]=cloud!=null?(byte)((area[i]*(255-locked[i])+127)/255):locked[i]==255?(byte)0:area[i];
                        if(!area.Any(v=>v!=0)||area.All(v=>v>0))throw new InvalidDataException("高清清场选区无效，请检查红区。");
                        return area;
                    },token);
                var local=await Task.Run(()=>{
                    var basis=PhotoEffects.PrepareBase(canvas.Pixels,canvas.Width,canvas.Height,r,space,
                        MaskRaster.Render(hand,canvas.Width,canvas.Height,cancellationToken:token),token);
                    return GenerationGrid.Extract(basis,mask,canvas.Width,canvas.Height,resolution,context,token);
                },token);
                var source=new ScenePlate(local.Pixels,local.Width,local.Height,space);
                var mapped=await Task.Run(()=>space.ForAi(local.Pixels,local.Width,local.Height,token),token);
                string instruction=(flux?"Repair only the masked region. Continue surrounding textures and perspective. ":"仅重绘红区，保持周边材质、透视和光照。")+prompt;
                if(free) instruction=(flux?"Edit only the painted area. Keep surrounding lighting and perspective. ":"仅编辑手绘区域，保留周围光影、透视和材质。")+
                    (string.IsNullOrWhiteSpace(prompt)?(flux?"Recover realistic fine details.":"恢复自然细节。"):prompt);
                if(cloud!=null)report.Report("正在使用 FLUX Fill 重绘选区…");
                var choices=cloud!=null?await Task.Run(()=>cloud.Fill(mapped,local.Mask,local.Width,local.Height,instruction,token),token):await SceneWorker.Generate(mapped,local.Mask,local.Width,local.Height,6,instruction,1,1,
                    token,true,resolution,report,seed:seed,flux:flux,exact:true,steps:steps,cfgOverride:cfg);
                choices[0]=await Task.Run(()=>choices[0].RestoreColor(source,mapped,token),token);
                token.ThrowIfCancellationRequested();
                var recipe=new SceneRecipe(6,engine,size,steps,seed,"当前合成 · 手绘红区",
                    prompt,instruction,"",0,1,false,resolution,cfg,context,free);
                patch=new SceneLayer((cloud!=null?"API · ":"")+$"高清局部 · {local.Width} × {local.Height}",choices,new PartKey(0,GlowArea.Whole),
                    Relight:false,Blur:0,Match:0,Grain:0,FaceLock:0,Shadow:0,Wrap:0,Detail:0,Recipe:recipe,
                    Crop:local.Crop,Painted:GenerationGrid.Freeze(mask,local.Crop));
                plan.Output=patch;
                }
                return async ()=>{
                    if(Selected!=item || item.Regions is not {} current || Busy || !item.CanInclude)return false;
                    var layer=patch with {RoundId=d.Turns.Count+1};
                    if(preferences.ReviewAi || current!=r){
                        var accepted=await ReviewAiLayer(item,current,layer,doc,token);
                        if(accepted==null)return !receiving;
                        if(Selected!=item || item.Regions!=current)return false;
                        layer=accepted;
                    }
                    d.Remember(current.Layers);
                    if(current.Fix(paintKey)==r.Fix(paintKey)){
                        current=current.SetFix(paintKey,PartFix.Empty);
                        item.PartHistories.Remove(paintKey);fixedHits.Remove(paintKey);
                    }
                    item.Regions=current with {Layers=[..current.Layers,layer]};
                    d.Selected=current.Layers.Length;
                    MarkLocallyAdjusted(item);
                    if(cleaning){cleanupRequest=null;EndFix();}
                    SceneTurn.Append(item,"高清局部重绘",before,true);
                    _=SaveRecovery([item]);
                    UpdateControls();
                    if(postTab!=6)((RadioButton)ToolTabs.Children[6]).IsChecked=true;
                    else SyncLayers();
                    await RenderPreview(immediate:true);
                    if(cloud==null && preferences.Auto4K && layer.Visible && ActiveLayer==layer && Selected==item && Math.Max(layer.Choices[0].Width,layer.Choices[0].Height)<3840)
                    {
                        superFactor.SelectedIndex=3;
                        superPanel.IsExpanded=true;
                        if(superRun.IsEnabled) await RunSuper();
                    }
                    return true;
                };
                }

        }
        {
            var form=before.Form;
            var recipe=plan.Recipe;
            bool direct=recipe==null;
            int mode=form.Mode,count=form.Count,resolution=recipe?.Edge??0,context=recipe?.Context??25,seed=recipe?.Seed??0;
            bool flux=form.Engine==2,qwen=form.Engine!=1,exact=cloud!=null || qwen && !direct && form.Resolution>=3;
            bool guided=qwen && mode is 5 or 7 && form.UseGuide,edit=mode is 4 or 5 or 7,texture=plan.Texture;
            var region=r;
            var hand=before.Hand;
            var label=plan.Label;
            var target=plan.Target;
            double cfg=recipe?.Cfg??4;
            return Produce(cancel,report);
        async Task<Func<Task<bool>>> Produce(CancellationToken token,IProgress<string> progress)
        {
            SceneLayer layer;
            int w,h;
            if(plan.Output is {} ready){
                layer=ready;w=ready.Choices[0].Width;h=ready.Choices[0].Height;
            }else{
            var resultName=label;
            SceneCrop? crop=null;
            byte[]? frozen=null;
            var sample=direct?preview:default;
            w=sample.Width;h=sample.Height;
            if(exact)
            {
                progress.Report("正在从原片和可见图层构建高清输入…");
                sample=await Task.Run(()=>mode==2 ? doc.MakePreview(Math.Max(doc.Width,doc.Height)) :
                    doc.MakePreview(resolution,true),token);
                token.ThrowIfCancellationRequested();
                w=sample.Width;h=sample.Height;
            }
            else if(!direct) {
                sample=await Task.Run(()=>doc.MakePreview(1700),token);
                w=sample.Width;h=sample.Height;
            }
            var mask=await Task.Run(()=>PhotoEffects.SceneMask(region,target,w,h,token),token);
            if(!mask.Any(x=>x>=100) || (target.Area==GlowArea.Background && !mask.Any(x=>x<100)))
                throw new InvalidDataException("未找到有效选区，请先到蒙版页检查人物或补选。");
            ScenePlate[] choices;
            if(direct) choices=[form.Reference!];
            else
            {
                var space=doc.WorkingSpace;
                var reference=form.Reference;
                var prepared=await Task.Run(()=>
                {
                    ScenePlate? guide=null, basis=null;
                    if(guided && reference!=null)
                        guide=reference with {Pixels=reference.Space.ForAi(reference.Pixels,reference.Width,reference.Height,token),Space=RgbSpace.Srgb};
                    ushort[] data;
                    if(mode is 1 or 3) data=ReferenceFrame(reference!,w,h,mode==3,mask,token);
                    else if(mode==0) data=new ushort[sample.Pixels.Length];
                    else
                    {
                        var pixels=form.FromOriginal ? sample.Pixels : PhotoEffects.PrepareBase(sample.Pixels,w,h,region,space,
                            MaskRaster.Render(hand,w,h,cancellationToken:token),token);
                        if(mode==2 && exact)
                            {
                            var originalMask=mask;
                            (pixels,mask,w,h,crop)=GenerationGrid.Extract(pixels,mask,w,h,resolution,context,token);
                            frozen=GenerationGrid.Freeze(originalMask,crop);
                        }
                        basis=new ScenePlate(pixels,w,h,space);
                        data=space.ForAi(pixels,w,h,token);
                    }
                    return (data,basis,guide);
                },token);
                if(mode==3 && !mask.Any(x=>x>0))
                    throw new InvalidDataException("参考图和原片比例相同，无需扩展。请直接使用参考图。");
                var amount=edit && qwen ? 1f : (float)form.Variation;
                choices=cloud!=null
                    ? await Task.Run(()=>cloud.Run(prepared.data,w,h,recipe!.Prompt,prepared.guide,guided?form.Second:null,progress,token),token)
                    : await SceneWorker.Generate(prepared.data,mask,w,h,edit?5:mode,recipe!.Prompt,amount,count,token,
                    qwen,resolution,progress,form.Fast,seed,prepared.guide,flux,exact,recipe.Steps,guided?form.Second:null,cfg);
                if(exact) resultName+=$" · {w} × {h}";
                if(qwen && edit && texture && prepared.basis!=null && !form.FromOriginal &&
                    (region.Layers.Any(l=>l.Visible && l.Amount>0) || region.Repairs.Length>0))
                {
                    progress.Report("正在对照上一轮，保留相似区域的纹理…");
                    await Task.Run(()=>{
                        foreach(var choice in choices) ColorPipeline.RetainTexture(choice,prepared.data,token);
                    },token);
                }
                if(prepared.basis is {Space.Native:true} basis)
                    await Task.Run(()=>
                    {
                        for(int n=0;n<choices.Length;n++)
                            choices[n]=choices[n].RestoreColor(basis,prepared.data,token);
                    },token);
            }
            token.ThrowIfCancellationRequested();
            
            layer=edit || crop!=null ? new SceneLayer(resultName,choices,target,Blur:0,Match:0,FaceLock:0,Detail:0,Grain:0,Relight:false,Shadow:0,Wrap:0,Venue:mode is 4 or 7,Recipe:recipe) :
                new SceneLayer(resultName,choices,target,Blur:mode==2 || direct || mode==3 ? 0 : qwen ? .20f : .6f,
                FaceLock:1,Grain:mode==2 ? 0 : qwen && !direct ? .18f : .65f,Recipe:recipe);
            layer=layer with {RoundId=0,Crop=crop,Painted=frozen};
            if(crop==null && target.Area!=GlowArea.Whole)
            {
                var snapshot=await Task.Run(()=>PhotoEffects.SceneMask(region,target,w,h,token),token);
                layer=layer with {Painted=snapshot,MaskGrid=new(0,0,w,h,w,h)};
                token.ThrowIfCancellationRequested();
                
            }
            plan.Output=layer;
            }
            return async ()=>{
                if(Selected!=item || item.Regions is not {} current || postTab!=6 || Busy || !item.CanInclude || EditingScene==null)return false;
                var chosen=layer with {RoundId=d.Turns.Count+1};
                bool changed=!current.Layers.SequenceEqual(region.Layers) || !current.Repairs.SequenceEqual(region.Repairs);
                if(changed && MessageBox.Show(this,"提交后底图已改变。将在当前图层上方预览旧结果，原图层仍会保留。继续吗？","底图已更新",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return false;
                if(!direct && (preferences.ReviewAi || changed)){
                    var accepted=await ReviewAiLayer(item,current,chosen,doc,token);
                    if(accepted==null)return !receiving;
                    if(Selected!=item || item.Regions!=current || postTab!=6 || EditingScene==null)return false;
                    chosen=accepted;
                }
            var render=SetLayers([..current.Layers,chosen]);
            SceneTurn.Append(item,label.Split('·')[0].Trim(),before,!direct);
            _=SaveRecovery([item]);
            historyPanel.IsExpanded=superPanel.IsExpanded=false;
            SyncLayers();
            await render;
            if(recipe!=null && preferences.RememberPrompts) PromptShelf.Remember(recipe.Request);
            if(cloud==null && preferences.Auto4K && chosen.Visible && !direct && Selected==item && ActiveLayer==chosen && Math.Max(w,h)<3840)
            {
                superFactor.SelectedIndex=3;
                superPanel.IsExpanded=true;
                if(superRun.IsEnabled) await RunSuper();
                else sceneHint.Text="原候选已保留，自动超分未执行。请查看超分面板。";
                return true;
            }
            if(Selected==item && postTab==6)
            {
                sceneHint.Text=!chosen.Visible?"已保留为隐藏图层。":mode==4?"已加入清场图层。可以修人物边缘、继续合成或超分。":
                    chosen.Crop!=null?"局部重绘已加入图层，选区外沿用原画面。":target.Area==GlowArea.Face?"面部默认锁定，请调低本层面部保护看重绘效果。":"已加入新图层，可点缩略图切换候选。";
                ToolScroll.ScrollToTop();
            }
        
                return true;
            };
        }

        }
    }
}
