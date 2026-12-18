using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.IO;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly CheckBox queueSwitch=new(){Content="本地后台处理 · 结果到顶部「AI 任务」领取",IsChecked=true,
        Margin=new Thickness(2,6,2,4),ToolTip="切图不会取消。任务与待领结果仅在本次窗口中保留。关闭此项可直接等待结果。"};
    private ComboBox roleA=null!,roleB=null!;
    private static readonly string[] guideRoles=["环境与建筑","光向与阴影","色调与胶片","服装与材质","特效与氛围","镜头与景深"];
    private ComboBox GuideRole(bool second)
    {
        var box=new ComboBox{ItemsSource=guideRoles,Margin=new Thickness(1,3,1,7),SelectedIndex=second?1:0,
            ToolTip=second?"图 3 的参考用途":"图 2 的参考用途"};
        box.SelectionChanged+=(_,_)=>{
            if(EditingScene is not {} d || box.SelectedIndex<0)return;
            if(second)d.GuideRoleB=box.SelectedIndex;else d.GuideRoleA=box.SelectedIndex;
            UpdateRound();
        };
        return box;
    }
    private static string ReferenceInstructions(SceneDraft d,bool zh)
    {
        string[] roles=zh?["仅借鉴环境和建筑风格，透视以原片为准","仅借鉴光源方向、软硬、投影与轮廓光","仅借鉴色调、对比和胶片颗粒，保护肤色","仅借鉴衣料、刺绣和表面质感，不替换服装设计","仅借鉴粒子、雾气与光效层次","仅借鉴虚化、焦外光斑和景深"]:
            ["environment and architecture only, keeping original perspective","lighting direction, softness, rim and shadows only","palette, contrast and film grain only, preserving skin tones","fabric texture and embroidery only, keeping the costume design","atmosphere, particles, haze and optical effects only","depth of field, bokeh and lens rendering only"];
        string Role(int n,int r)=>zh?$"图 {n} {roles[r]}。":$"Use image {n} for {roles[r]}. ";
        return (zh?"只编辑图 1，不复制参考人物、文字、标志和构图。":"Edit only image 1. Do not copy reference people, text, logos or framing. ")+
            Role(2,d.GuideRoleA)+(d.Second==null?"":Role(3,d.GuideRoleB));
    }

    private sealed class RenderTicket(BatchItem item,string name,GlowProject snapshot,string path,FileStream lease)
    {
        internal readonly BatchItem Item=item;
        internal readonly string Name=name;
        internal readonly GlowProject Snapshot=snapshot;
        internal readonly string Path=path;
        internal readonly FileStream Lease=lease;
        internal Task Save=Task.CompletedTask;
        internal bool Dirty;
        internal readonly FileVersion Source=FileVersion.Read(item.InputPath);
        internal CancellationTokenSource Stop=new();
        internal string Status="等待中";
        internal Func<Task<bool>>? Receive;
        internal bool Failed,Running;
        internal bool Removed;
        internal readonly SemaphoreSlim SaveGate=new(1,1);
    }
    private readonly List<RenderTicket> aiJobs=[];
    private bool pumping,receiving;
    private void RefreshJobs()
    {
        int ready=aiJobs.Count(j=>j.Receive!=null),failed=aiJobs.Count(j=>j.Failed);
        JobsButton.Content=aiJobs.Count==0?"AI 任务":$"AI 任务 {aiJobs.Count} · 待看 {ready}"+(failed>0?$" · 失败 {failed}":"");
        JobsButton.ToolTip=aiJobs.FirstOrDefault(j=>j.Running)?.Status??"查看任务和领取候选";
    }

    private void EnqueueAi(BatchItem item,string name,SceneState before,QueuePlan plan)
    {
        if(nativeJob!=null) throw new InvalidOperationException("Capture One 往返窗口逐张前台处理，确保回传包含本次结果。");
        if(aiJobs.Count>=12)throw new InvalidOperationException("已有 12 个任务，请先领取或移除一些结果。");
        Directory.CreateDirectory(JobHome);
        string path=Path.Combine(JobHome,$"{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}.glowproj");
        var snapshot=GlowProject.Capture(item,0,0,65,true) with {Work=before,Pending=plan};
        var ticket=new RenderTicket(item,name,snapshot,path,LockTicket(path));
        aiJobs.Add(ticket);
        ticket.Save=Persist(ticket);
        StatusLabel.Text=sceneHint.Text="已提交 "+item.FileName+" · 可以切图，完成后从顶部「AI 任务」查看。";
        RefreshJobs();
        _=PumpAi();
    }
    private async Task PumpAi()
    {
        if(pumping)return;
        pumping=true;
        try{
            while(aiJobs.FirstOrDefault(t=>!t.Failed && t.Receive==null && !t.Stop.IsCancellationRequested) is {} job){
                job.Running=true;
                job.Status="正在准备输入…";
                try{
                    var token=job.Stop.Token;
                    await job.Save;
                    token.ThrowIfCancellationRequested();
                    var doc=await Task.Run(job.Item.OpenDocument,token);
                    var plan=job.Snapshot.Pending!;
                    bool done=plan.Output!=null || plan.Enlarged!=null;
                    plan.Failed=false;
                    var receive=await RunPlan(job.Item,doc,job.Snapshot.Work,plan,token,new Progress<string>(s=>{if(job.Running){job.Status=s;RefreshJobs();}}));
                    token.ThrowIfCancellationRequested();
                    if(!done || job.Dirty){
                        job.Status="正在保存候选…";
                        await (job.Save=Persist(job));
                        token.ThrowIfCancellationRequested();
                    }
                    job.Receive=receive;
                    job.Status=job.Dirty?"已完成 · 存盘失败，请退出前领取":"已完成 · 已保存";
                }catch(OperationCanceledException)when(job.Stop.IsCancellationRequested){if(!job.Removed)aiJobs.Remove(job);}
                catch(Exception ex){
                    if(job.Removed){GlowLog.Write("queue.ai",new{removed=true},ex);}
                    else{job.Failed=true;job.Status=ex.Message;job.Snapshot.Pending!.Failed=true;await (job.Save=Persist(job));GlowLog.Write("queue.ai",error:ex);}
                }
                finally{job.Running=false;RefreshJobs();}
            }
        }finally{pumping=false;}
    }
    private async void ShowJobs(object sender,RoutedEventArgs args)
    {
        if(receiving)return;
        var panel=new DockPanel{Margin=new Thickness(14)};
        var win=SceneDialog("AI 任务  /  后台生成与超分",760,610,panel);
        var info=new TextBlock{Text="自动保存底图副本、任务和候选。重开后未完成任务从头运行，已完成结果直接领取。恢复的照片作为独立副本打开。",ToolTip=JobHome,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,3,4,12)};
        DockPanel.SetDock(info,Dock.Top);panel.Children.Add(info);
        var background=new CheckBox{Content="后台处理整图、高清重绘与超分",IsChecked=queueSwitch.IsChecked,IsEnabled=nativeJob==null,Margin=new Thickness(4,0,4,10)};
        if(nativeJob==null)background.Click+=(_,_)=>queueSwitch.IsChecked=background.IsChecked;
        DockPanel.SetDock(background,Dock.Top);panel.Children.Add(background);
        var list=new StackPanel();
        panel.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        RenderTicket? selected=null;
        var updates=new List<Action>();
        void Fill(){
            updates.Clear();list.Children.Clear();
            if(aiJobs.Count==0)list.Children.Add(new TextBlock{Text="暂无任务。在合成页勾选后台处理后生成。"});
            foreach(var job in aiJobs.ToArray()){
                var card=new DockPanel{Margin=new Thickness(4,6,4,10)};
                var actions=new StackPanel{Orientation=Orientation.Horizontal};
                DockPanel.SetDock(actions,Dock.Right);card.Children.Add(actions);
                var receive=new Button{Margin=new Thickness(3)};
                var discard=new Button{Margin=new Thickness(3)};
                actions.Children.Add(receive);actions.Children.Add(discard);
                var text=new TextBlock{ToolTip=job.Item.InputPath,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
                card.Children.Add(text);list.Children.Add(card);
                updates.Add(()=>{
                    text.Text=(job.Dirty?"[未存盘] ":"")+job.Item.FileName+"   "+job.Name+"\n"+job.Status;
                    receive.Content=job.Failed?"重新提交":"查看结果";
                    receive.IsEnabled=!job.Running && (job.Failed||job.Receive!=null);
                    discard.Content=job.Receive!=null||job.Failed?"移除":"取消";
                });
                receive.Click+=(_,_)=>{
                    if(job.Failed){
                        job.Stop.Dispose();job.Stop=new();job.Failed=false;job.Snapshot.Pending!.Failed=false;job.Save=Persist(job);job.Status="等待中";RefreshJobs();_=PumpAi();return;
                    }
                    selected=job;win.DialogResult=true;
                };
                discard.Click+=(_,_)=>{
                    if(job.Receive!=null && MessageBox.Show(win,"移除此任务和未领取的结果？","AI 任务",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                    ForgetTicket(job);RefreshJobs();Fill();
                };
            }
            updates.ForEach(a=>a());
        }
        Fill();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        timer.Tick+=(_,_)=>updates.ForEach(a=>a());
        timer.Start();
        try{win.ShowDialog();}finally{timer.Stop();}
        if(selected?.Receive is not {} accept)return;
        receiving=true;
        try{
            var item=selected.Item;
            if(Busy || loading || compositeJob!=null || cleanupRequest!=null || activeBrush!=null)
                throw new InvalidOperationException("请先结束当前操作，候选仍保留。");
            if(!queue.Contains(item) || !item.CanInclude || FileVersion.Read(item.InputPath)!=selected.Source)
                throw new InvalidOperationException("原照片已被移出、写回或更换，已阻止错误回贴。");
            if(Selected!=item){QueueList.SelectedItem=item;QueueList.ScrollIntoView(item);await Dispatcher.Yield();}
            while(loading && Selected==item)await Task.Delay(80);
            if(Selected!=item || selectedDocument==null)return;
            ((RadioButton)ToolTabs.Children[6]).IsChecked=true;
            await Dispatcher.Yield(DispatcherPriority.Background);
            while((partRequest!=null || regionRequest!=null) && Selected==item && postTab==6)await Task.Delay(80);
            if(Selected!=item || EditingScene==null || item.Regions==null)return;
            if(await accept()){ForgetTicket(selected);RefreshJobs();}
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"接收 AI 结果");}
        finally{receiving=false;}
    }
}
