using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private string RecoveryFolder=>string.IsNullOrWhiteSpace(preferences.RecoveryHome)?Path.Combine(PresetLibrary.Home,"Recovery"):preferences.RecoveryHome;
    private readonly DispatcherTimer recoveryTimer=new(){Interval=TimeSpan.FromSeconds(30)};
    private readonly SemaphoreSlim recoveryGate=new(1,1);
    private readonly ConditionalWeakTable<BatchItem,RecoverySlot> recoverySlots=new();
    private bool closingWithRecovery,recoveryDone;

    private sealed class RecoverySlot
    {
        internal string? Path;
        internal FileVersion? Version;
        internal GlowProject? Last;
        internal bool Matches(GlowProject next)
        {
            if(Last is not { } old || Path==null || !File.Exists(Path)) return false;
            // Capture makes fresh container arrays. Their immutable elements are shared.
            return old.Work.Points.SequenceEqual(next.Work.Points) &&
                old.Turns.SequenceEqual(next.Turns) &&
                next with {Turns=old.Turns,Work=next.Work with {Points=old.Work.Points}} == old;
        }
    }

    private static bool HasDraft(BatchItem item) => item.CanInclude &&
        (item.HasLocalEdits || item.CompositeDraft.Turns.Count>0 || item.CompositeDraft.Reference!=null || item.CompositeDraft.Second!=null ||
         !string.IsNullOrWhiteSpace(item.CompositeDraft.Prompt));

    private void StartRecovery()
    {
        recoveryTimer.Tick+=async (_,_)=>{
            if(!preferences.AutoRecover || !CanUseProject || settingsOpen || closingWithRecovery ||
                recoveryGate.CurrentCount==0) return;
            await SaveRecovery(queue.Where(HasDraft).ToArray());
        };
        recoveryTimer.Start();
        if(arguments.Length==0 && nativeJob==null)
        {
            var latest=RecentRecovery().FirstOrDefault();
            if(latest!=null) StatusLabel.Text=$"可从「工程 → 恢复自动保存」继续上次编辑  ·  {latest.LastWriteTime:MM-dd HH:mm}";
        }
    }

    private FileInfo[] RecentRecovery()
    {
        try
        {
            if(!Directory.Exists(RecoveryFolder)) return [];
            return new DirectoryInfo(RecoveryFolder).EnumerateFiles("*"+GlowProject.Suffix)
                .OrderByDescending(f=>f.LastWriteTimeUtc).Take(8).ToArray();
        }
        catch(Exception ex){GlowLog.Write("recovery.list",error:ex);return [];}
    }

    private void RecoveryMenu(ContextMenu menu)
    {
        var group=new MenuItem{Header="恢复自动保存",IsEnabled=CanUseProject && nativeJob==null};
        foreach(var file in RecentRecovery())
        {
            string title=Path.GetFileNameWithoutExtension(file.Name);
            int split=title.LastIndexOf(" · ",StringComparison.Ordinal);
            var entry=new MenuItem{Header=new TextBlock{Text=$"{file.LastWriteTime:MM-dd HH:mm}    {(split>0?title[..split]:title)}"},
                ToolTip=file.FullName};
            entry.Click+=async (_,_)=>await LoadProjectFile(file.FullName,true);
            group.Items.Add(entry);
        }
        var all=new MenuItem{Header="查看全部恢复文件…"};
        all.Click+=async (_,_)=>{
            if(!Directory.Exists(RecoveryFolder)){StatusLabel.Text="还没有自动保存的工程。";return;}
            var picker=new OpenFileDialog{Title="选择自动保存的工程",InitialDirectory=RecoveryFolder,Filter=ProjectFilter};
            if(picker.ShowDialog(this)==true) await LoadProjectFile(picker.FileName,true);
        };
        group.Items.Add(all);
        menu.Items.Add(group);
    }

    private async Task<bool> SaveRecovery(BatchItem[] items)
    {
        await recoveryGate.WaitAsync();
        bool ok=true;
        try
        {
            if(!preferences.AutoRecover) return true;
            foreach(var item in items)
            {
                if(!queue.Contains(item) || !HasDraft(item)) continue;
                try
                {
                    var slot=recoverySlots.GetOrCreateValue(item);
                    var config=Selected==item && !loading ? ReadSuperConfig() : item.CompositeDraft.Super ??
                        new SuperConfig(preferences.UpscaleModel,preferences.UpscaleScale,65,preferences.LockColor);
                    var snapshot=GlowProject.Capture(item,config.Model,config.Factor,config.Detail,config.LockColor,config.Sharp,config.Protect);
                    if(!item.CompositeDraft.DefaultsApplied)
                        snapshot=snapshot with {Work=snapshot.Work with {Form=snapshot.Work.Form with
                            {Resolution=preferences.Resolution,Fast=preferences.Fast}}};
                    if(slot.Path!=null && Path.GetDirectoryName(slot.Path)!=RecoveryFolder) slot.Path=null;
                    if(slot.Matches(snapshot)) continue;
                    Directory.CreateDirectory(RecoveryFolder);
                    if(slot.Path==null || !File.Exists(slot.Path) || slot.Version!=FileVersion.Read(slot.Path))
                    {
                        string name=Path.GetFileNameWithoutExtension(item.FileName);
                        if(name.Length>60) name=name[..60];
                        slot.Path=Path.Combine(RecoveryFolder,$"{name} · {Guid.NewGuid():N}.glowproj");
                        slot.Version=null;
                    }
                    string path=slot.Path;
                    var expected=slot.Version;
                    await Task.Run(()=>snapshot.Save(item,path,expected));
                    slot.Version=FileVersion.Read(path);
                    slot.Last=snapshot;
                    if(new DirectoryInfo(RecoveryFolder).EnumerateFiles("*.glowproj").Sum(f=>f.Length)>preferences.RecoveryGB*1073741824L)
                        StatusLabel.Text=$"工程恢复文件已超过 {preferences.RecoveryGB} GB。请在工程菜单中整理，无文件被自动删除。";
                    ProjectButton.ToolTip=$"自动保存于 {DateTime.Now:HH:mm:ss}  ·  {item.FileName}\n{path}";
                }
                catch(Exception ex)
                {
                    ok=false;
                    GlowLog.Write("recovery.save",error:ex);
                    StatusLabel.Text=$"自动保存失败 · {item.FileName} · {ex.Message}";
                    ProjectButton.ToolTip=StatusLabel.Text;
                }
            }
            return ok;
        }
        finally {recoveryGate.Release();}
    }

    private async Task FinishRecovery()
    {
        closingWithRecovery=true;
        IsEnabled=false;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            var saved=await SaveRecovery(queue.Where(HasDraft).ToArray());
            if(!saved && MessageBox.Show(this,"有修改未能自动保存。仍要退出吗？","恢复文件未保存",
                MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            recoveryDone=true;
        }
        finally {IsEnabled=true;closingWithRecovery=false;}
        Close();
    }
}
