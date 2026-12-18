using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private readonly StackPanel timeline=new(),editFlow=new();
    private readonly Dictionary<int,Button> taskButtons=[];
    private StackPanel advancedOptions=null!;
    private readonly TextBlock stageLabel=new(){FontSize=13,FontWeight=FontWeights.SemiBold,
        TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,5)};
    private ComboBox turns=null!;
    private Button goTurn=null!,changeTurn=null!,backToResult=null!;
    private readonly StackPanel turnList=new();
    private readonly Expander historyPanel=new(){Margin=new Thickness(0,3,0,4)};
    private readonly CheckBox restorePost=new(){Content="同时恢复这轮的后期参数",Margin=new Thickness(2,5,0,4),
        ToolTip="默认保留当前辉光、空间、镜头、人像、色彩和分区强度。图层、选区与局部笔迹会随历史版本恢复。"};
    private void AddTimeline(Panel panel)
    {
        panel.Children.Add(timeline);
        stageLabel.Foreground=(Brush)FindResource("Accent");
        timeline.Children.Add(stageLabel);
        timeline.Children.Add(historyPanel);
        historyPanel.Content=turnList;
        turns=Choice(turnList,"选择要查看或修改的一轮",[]);
        turnList.Children.Add(restorePost);
        var actions=new UniformGrid{Columns=2};
        actions.Children.Add(goTurn=ActionButton("查看此版",()=>VisitTurn(turns.SelectedIndex+1,false)));
        actions.Children.Add(changeTurn=ActionButton("改提示词重做",()=>VisitTurn(turns.SelectedIndex+1,true)));
        turnList.Children.Add(actions);
        turns.SelectionChanged+=(_,_)=>{
            if(Selected?.CompositeDraft is not { } d || (uint)turns.SelectedIndex>=d.Turns.Count) return;
            var t=d.Turns[turns.SelectedIndex];
            changeTurn.IsEnabled=t.CanRewrite;
            changeTurn.ToolTip=t.CanRewrite?"恢复当时的输入和选区，重做将另存一版。":"超分和直接贴图没有独立提示词，可选择它之前的生成轮次。";
            turns.ToolTip=t.Before.Form.Prompt;
        };
        backToResult=ActionButton("返回结果",()=>{
            if(EditingScene is not { } d || Selected is not { } item) return Task.CompletedTask;
            if(d.Rewriting>0) return VisitTurn(d.Rewriting,false);
            d.Results=true;SyncLayers();ToolScroll.ScrollToTop();
            return Task.CompletedTask;
        });
        timeline.Children.Add(backToResult);
    }

    private void SyncFlow(BatchItem item)
    {
        var d=item.CompositeDraft;
        bool layers=item.Regions?.Layers.Length>0;
        bool results=layers && d.Results;
        editFlow.Visibility=results?Visibility.Collapsed:Visibility.Visible;
        layerTools.Visibility=results?Visibility.Visible:Visibility.Collapsed;
        sceneActions.Visibility=results || d.Mode is not 5 ? Visibility.Visible:Visibility.Collapsed;
        backToResult.Visibility=!results && (layers || d.Rewriting>0)?Visibility.Visible:Visibility.Collapsed;
        backToResult.Content=d.Rewriting>0?"取消修改 · 回到旧版":"返回当前结果";
        stageLabel.Text=d.Rewriting>0?$"重做第 {d.Rewriting} 轮 · 生成后另存一版":
            results?$"第 {d.CurrentTurn} 轮 · 选结果，再继续修或超分":
            d.CurrentTurn>0?$"接着第 {d.CurrentTurn} 轮修":"先选任务，再写要求";
        historyPanel.Visibility=d.Turns.Count>0?Visibility.Visible:Visibility.Collapsed;
        historyPanel.Header=$"历史版本 · 共 {d.Turns.Count} 轮";
        turns.ItemsSource=d.Turns.Select(t=>t.Caption).ToArray();
        turns.SelectedIndex=(d.Rewriting>0?d.Rewriting:d.CurrentTurn)-1;
        if(results) sceneHint.Text="点小图切换候选。满意后可超分或直接导出。";
    }

    private Task RewriteLayer()=>ActiveLayer is {RoundId:>0} layer?VisitTurn(layer.RoundId,true):ReuseRecipe();

    private async Task VisitTurn(int id,bool rewrite)
    {
        if(EditingScene is not { } d || Selected is not { } item || draggingSetting || id<1 || id>d.Turns.Count) return;
        var t=d.Turns[id-1];
        if(rewrite && !t.CanRewrite) return;
        SceneTurn.KeepManualChanges(item);
        historyPanel.IsExpanded=false;
        var state=rewrite?t.Before:t.After;
        previewRequest?.Cancel();
        var post=item.Adjustments;
        state.Restore(item);
        if(restorePost.IsChecked!=true && post!=null) item.Adjustments=post;
        d.CurrentTurn=rewrite?t.Parent:t.Id;
        d.Rewriting=rewrite?t.Id:0;
        d.Results=!rewrite;
        d.Baseline=SceneState.Capture(item);
        if(t.Super!=null) {d.Super=t.Super;ApplySuperConfig(t.Super);}
        if(rewrite && t.After.Region?.Layers.LastOrDefault(l=>l.RoundId==id)?.Recipe is { } recipe)
        {d.FixedSeed=recipe.Seed;d.Restored=recipe;}
        adjustments=item.Adjustments!;
        fullLayer=draftLayer=null;
        SetSliders(adjustments.Current);
        UpdateRegionControls(item);
        RefreshProtectionPreview();
        MarkLocallyAdjusted(item);
        CompareEffect.IsChecked=true;
        await OpenComposite();
        if(Selected!=item || postTab!=6) return;
        ToolScroll.ScrollToTop();
        superPanel.IsExpanded=t.Super!=null;
        if(rewrite)
        {
            sceneHint.Text="已恢复生成前的底图和选区。修改描述再生成，原版本仍在历史里。";
            scenePrompt.Focus();
            scenePrompt.CaretIndex=scenePrompt.Text.Length;
        }
        await RenderPreview(immediate:true);
    }
}
