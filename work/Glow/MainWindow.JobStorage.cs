using System.IO;
using System.Windows;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private static string JobHome=>Path.Combine(PresetLibrary.Home,"AiQueue");
    private int writingJobs;
    private bool recoveringJobs,waitJobs;
    private static FileStream LockTicket(string path)=>new(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
    private async Task Persist(RenderTicket job)
    {
        await job.SaveGate.WaitAsync();
        writingJobs++;
        try{
            if(job.Removed){job.Dirty=false;return;}
            await Task.Run(()=>job.Snapshot.Save(job.Item,job.Path,File.Exists(job.Path)?FileVersion.Read(job.Path):null));
            job.Dirty=false;
        }catch(Exception ex){
            if(job.Removed){job.Dirty=false;return;}
            job.Dirty=true;
            StatusLabel.Text="后台任务未能保存，请先领取再退出。"+ex.Message;
            GlowLog.Write("queue.save",error:ex);
        }finally{writingJobs--;job.SaveGate.Release();}
    }
    private async void ForgetTicket(RenderTicket job)
    {
        job.Removed=true;
        job.Stop.Cancel();
        aiJobs.Remove(job);
        writingJobs++;
        try{
            await job.SaveGate.WaitAsync();
            try{File.Delete(job.Path);}
            finally{job.SaveGate.Release();}
        }catch(Exception ex){GlowLog.Write("queue.remove",error:ex);StatusLabel.Text="任务记录未能删除，重启时可能再次出现。";}
        finally{job.Lease.Dispose();writingJobs--;}
    }
    private async Task CloseWhenSaved()
    {
        waitJobs=true;StatusLabel.Text="正在保存后台任务，请稍候…";
        while(recoveringJobs || writingJobs>0)await Task.Delay(120);
        waitJobs=false;
        Close();
    }
    private async Task RestoreTickets()
    {
        if(recoveringJobs || !Directory.Exists(JobHome))return;
        recoveringJobs=true;
        try{
            foreach(var file in Directory.GetFiles(JobHome,"*.glowproj").OrderBy(f=>f)){
                FileStream lease;
                try{lease=LockTicket(file);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){continue;}
                BatchItem? item=null;
                try{
                    var opened=await Task.Run(()=>GlowProject.Open(file));
                    var project=opened.Project;
                    item=opened.Item;
                    var plan=project.Pending??throw new InvalidDataException("缺少任务信息");
                    item.CompositeDraft.ProjectPath=null;
                    item.CompositeDraft.SavedVersion=null;
                    var job=new RenderTicket(item,plan.Label,project,file,lease){Failed=plan.Failed,
                        Status=plan.Failed?"上次执行失败，可重新提交":"已恢复 · 等待处理"};
                    if(plan.Output!=null || plan.Enlarged!=null){
                        var doc=await Task.Run(item.OpenDocument);
                        job.Receive=await RunPlan(item,doc,project.Work,plan,job.Stop.Token,new Progress<string>());
                        job.Failed=false;job.Status="已恢复 · 待查看";
                    }
                    item.PropertyChanged+=QueueItem_Changed;
                    if(queue.Count==0)ExpandWindow();
                    inputPaths.Add(item.InputPath);queue.Add(item);
                    QueuePanel.Visibility=Visibility.Visible;
                    aiJobs.Add(job);
                    RefreshJobs();
                    StatusLabel.Text=$"已恢复 {aiJobs.Count} 项后台任务 · 点顶部 AI 任务查看。";
                }catch(Exception ex){
                    if(item!=null)DeleteTemporary(item.InputPath,true);
                    lease.Dispose();GlowLog.Write("queue.restore",error:ex);
                    StatusLabel.Text="有任务无法恢复，已保留存档。"+ex.Message;
                }
            }
        }catch(Exception ex){GlowLog.Write("queue.load",error:ex);}
        finally{recoveringJobs=false;_=PumpAi();}
    }
}
