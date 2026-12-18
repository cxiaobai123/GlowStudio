using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private static string LastToolPath => Path.Combine(PresetLibrary.Home, "last-tool-v5.txt");
    private static readonly int[] ToolOrder = [QuickTab, 6, 0, 1, 3, 4, 5, 2];

    private void ResizeTools()
    {
        double width = preferences.PanelWidth;
        if (postTab == 6) width = Math.Max(width, Math.Min(490, ActualWidth * .29));
        ControlPanel.Width = width;
    }

    private void RestoreTool()
    {
        int id = QuickTab;
        if (preferences.StartupPage > 0 && preferences.StartupPage <= ToolOrder.Length)
            id = ToolOrder[preferences.StartupPage - 1];
        else
        {
            try
            {
                if (File.Exists(LastToolPath) && int.TryParse(File.ReadAllText(LastToolPath), out int saved)
                    && ToolOrder.Contains(saved)) id = saved;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { GlowLog.Write("workspace.read", error: ex); }
        }
        ((RadioButton)ToolTabs.Children[id]).IsChecked = true;
    }

    private void SaveLastTool()
    {
        if (!usedWorkspace) return;
        try
        {
            Directory.CreateDirectory(PresetLibrary.Home);
            File.WriteAllText(LastToolPath, postTab.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { GlowLog.Write("workspace.save", error: ex); }
    }

    private bool usedWorkspace;
    private CancellationTokenSource? quickRender;
    private ushort[]? quickSource;
    private DisplayTransform? quickMonitor;
    private BloomSettings quickPreset;
    private RegionMask? quickRegion;
    private ProtectionMask? quickHand;

    private void StopQuickPreviews(bool clear=true)
    {
        quickRender?.Cancel();
        quickRender = null;
        quickSource = null;
        quickMonitor = null;
        quickRegion=null;
        quickHand=null;
        if(clear) foreach (var image in quickImages.Values) image.Source = null;
    }

    private async void StartQuickPreviews()
    {
        if (loading || draggingSetting || selectedDocument is not {} document || preview.Pixels == null || Selected is not {} item) return;
        var current=GetSettings();
        var basePreset=current with {Space=default,Mix=current.Mix with {Space=null}};
        var hand=item.GetProtectionMask();
        var regions=item.Regions;
        if(quickSource==preview.Pixels && quickMonitor==monitor && quickPreset==basePreset &&
            quickRegion==regions && quickHand==hand)return;
        StopQuickPreviews(quickSource!=preview.Pixels);
        quickHand=hand;
        quickRegion=regions;
        quickPreset=basePreset;
        quickSource = preview.Pixels;
        quickMonitor = monitor;
        using var job = new CancellationTokenSource();
        quickRender = job;
        var token = job.Token;
        var sample = BuildDraft(preview, 192);
        var space = document.WorkingSpace;
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 2 };

        try
        {
            // 快修卡片也纳入人物遮挡和中心人物规则，避免卡片穿模而主预览不穿模。
            await Task.Delay(150,token);
            if (regions?.Parsed != true)
            {
                await EnsureFxPeople(item);
                if (token.IsCancellationRequested || item != Selected) return;
                quickRegion = regions = item.Regions;
            }
            var handMask = hand == null ? null : MaskRaster.Render(hand, sample.Width, sample.Height, cancellationToken: token);
            bool handBlock = hand?.BlocksEmission == true;
            bool peopleReady = regions is { Parsed: true, PendingPeople: false };
            foreach (var set in CosStacks())
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var bitmap = await Task.Run(() =>
                    {
                        if (peopleReady)
                        {
                            var preset = basePreset with { Space = set.Stack };
                            var pixels = PhotoEffects.Render(sample.Pixels, sample.Width, sample.Height, preset, handMask, handBlock, token, regions: regions, space: space);
                            return DisplayOriginal(pixels, sample.Width, sample.Height, space);
                        }
                        var fallback = sample.Pixels;
                        foreach (var layer in set.Stack.Layers())
                        {
                            token.ThrowIfCancellationRequested();
                            fallback = PhotoEffects.RenderSpace(fallback, sample.Width, sample.Height, layer, handMask, options, space,focusMix:basePreset.Mix.FxFocus??50);
                        }
                        return DisplayOriginal(fallback, sample.Width, sample.Height, space);
                    }, token);
                    if (token.IsCancellationRequested) return;
                    quickImages[set.Name].Source = bitmap;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    GlowLog.Write("workspace.thumbnail", error: ex);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch(Exception ex){
            if(quickRender==job)quickSource=null;
            GlowLog.Write("workspace.previews",error:ex);
        }
        finally { if (quickRender == job) quickRender = null; }
    }
}
