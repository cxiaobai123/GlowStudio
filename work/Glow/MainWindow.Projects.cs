using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private const string ProjectFilter="光效工作台工程|*.glowproj";
    private bool CanUseProject=>!Busy && !loading && compositeJob==null && cleanupRequest==null &&
        partRequest==null && regionRequest==null && !draggingSetting && activeBrush==null;

    private void ProjectMenu_Click(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu{PlacementTarget=(Button)sender,Placement=PlacementMode.Bottom};
        void Add(string name,string key,bool enabled,Func<Task> operation)
        {
            var action=new MenuItem{Header=name,InputGestureText=key,IsEnabled=enabled};
            action.Click+=async (_,_)=>await operation();
            menu.Items.Add(action);
        }
        bool save=CanUseProject && Selected is {CanInclude:true} && original!=null;
        Add("打开工程…","Ctrl+Shift+O",CanUseProject && nativeJob==null,OpenProject);
        RecoveryMenu(menu);
        Add("保存当前照片工程","Ctrl+S",save,()=>SaveProject(false));
        Add("工程另存为…","Ctrl+Shift+S",save,()=>SaveProject(true));
        menu.IsOpen=true;
    }

    private async Task SaveProject(bool copy)
    {
        if(!CanUseProject || Selected is not {CanInclude:true} item || original==null)
        {StatusLabel.Text="请等处理结束，在可编辑的照片上保存工程。";return;}
        var draft=item.CompositeDraft;
        string? file=copy?null:draft.ProjectPath;
        FileVersion? overwrite=file!=null?draft.SavedVersion:null;
        if(file==null)
        {
            var dialog=new SaveFileDialog{Title="保存当前照片工程 · 含原图副本与全部轮次",Filter=ProjectFilter,
                DefaultExt=GlowProject.Suffix,FileName=Path.GetFileNameWithoutExtension(item.FileName)+GlowProject.Suffix,
                InitialDirectory=Path.GetDirectoryName(draft.ProjectPath)??outputFolder??
                    (item.IsTemporary?Environment.GetFolderPath(Environment.SpecialFolder.MyPictures):Path.GetDirectoryName(item.InputPath))};
            if(dialog.ShowDialog(this)!=true || Selected!=item || !CanUseProject) return;
            file=dialog.FileName;
            try {overwrite=File.Exists(file)?FileVersion.Read(file):null;}
            catch(IOException ex){MessageBox.Show(this,ex.Message,"请换一个路径");return;}
        }
        RecordSettings();
        SceneTurn.KeepManualChanges(item);
        if(postTab==6) SyncLayers();
        var project=GlowProject.Capture(item,superModel.SelectedIndex,superFactor.SelectedIndex,superStrength.Value,superLock.IsChecked==true,superSharp.Value,superFace.IsChecked==true);
        using var stop=new CancellationTokenSource();
        batchStop=stop;
        UpdateControls();
        StopButton.Visibility=Visibility.Collapsed;
        StatusLabel.Text="正在保存原图、选区和全部版本…";
        try
        {
            await Task.Run(()=>project.Save(item,file,overwrite));
            draft.ProjectPath=file;
            draft.SavedVersion=FileVersion.Read(file);
            StatusLabel.Text="工程已保存  "+file;
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"工程未保存");}
        finally {batchStop=null; UpdateControls();}
    }

    private async Task OpenProject()
    {
        if(!CanUseProject || nativeJob!=null) return;
        var dialog=new OpenFileDialog{Title="打开光效工作台工程",Filter=ProjectFilter};
        if(dialog.ShowDialog(this)!=true || !CanUseProject) return;
        await LoadProjectFile(dialog.FileName,Path.GetDirectoryName(dialog.FileName)==RecoveryFolder);
    }

    private async Task LoadProjectFile(string file,bool recovery)
    {
        if(!CanUseProject || nativeJob!=null) return;
        using var stop=new CancellationTokenSource();
        batchStop=stop;
        UpdateControls();
        StopButton.Visibility=Visibility.Collapsed;
        StatusLabel.Text="正在恢复工程…";
        BatchItem? pending=null;
        try
        {
            var (p,item)=await Task.Run(()=>GlowProject.Open(file));
            pending=item;
            if(recovery)
            {
                item.CompositeDraft.ProjectPath=null;
                item.CompositeDraft.SavedVersion=null;
                var slot=recoverySlots.GetOrCreateValue(item);
                slot.Path=file;
                slot.Version=FileVersion.Read(file);
                slot.Last=p;
            }
            bool empty=queue.Count==0;
            item.PropertyChanged+=QueueItem_Changed;
            queue.Add(item);
            inputPaths.Add(item.InputPath);
            pending=null;
            if(empty) ExpandWindow();
            QueuePanel.Visibility=Visibility.Visible;
            QueueList.SelectedItem=item;
            batchStop=null;
            await LoadPreview(item);
            if(Selected==item && original!=null)
            {
                if(postTab!=6) ((RadioButton)ToolTabs.Children[6]).IsChecked=true;
                StatusLabel.Text=$"已打开 {Path.GetFileName(file)} · {p.Turns.Length} 轮 · 导出副本不会改动原片。";
            }
        }
        catch(Exception ex)
        {
            if(pending!=null) FileSafety.DeleteTemporary(pending.InputPath);
            StatusLabel.Text="工程未打开。";
            MessageBox.Show(this,ex.Message,"无法打开工程");
        }
        finally {if(batchStop==stop) batchStop=null;UpdateControls();}
    }
}
