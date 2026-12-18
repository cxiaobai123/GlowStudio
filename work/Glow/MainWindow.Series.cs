using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private enum SeriesMode { Smart, Glow, Color, All }
    private readonly Dictionary<BatchItem, AdjustmentHistory?> lastSeries = [];
    private bool analyzingSeries;

    private void ForgetSeriesItem(BatchItem item)
    {
        if (lastSeries.Remove(item)) UpdateSeriesControls(queue.Count(InBatch));
    }

    private void Series_Click(object sender, RoutedEventArgs e)
    {
        if (Busy || loading || draggingSetting) return;
        var menu = new ContextMenu { PlacementTarget = SeriesButton, Placement = PlacementMode.Bottom };
        Add("逐张智能起调 · 跳过已调节和有蒙版的照片", SeriesMode.Smart);
        menu.Items.Add(new Separator());
        Add("同步当前辉光", SeriesMode.Glow);
        Add("同步当前色彩", SeriesMode.Color);
        Add("同步整套效果", SeriesMode.All);
        if (lastSeries.Count > 0)
        {
            menu.Items.Add(new Separator());
            var undo = new MenuItem { Header = $"撤销上次批量调节 · {lastSeries.Count} 张" };
            undo.Click += async (_, _) => await UndoSeries();
            menu.Items.Add(undo);
        }
        menu.IsOpen = true;

        void Add(string title, SeriesMode mode)
        {
            int count = Targets(mode).Count();
            var option = new MenuItem
            {
                Header = $"{title} ({count})", IsEnabled = count > 0,
                ToolTip = mode == SeriesMode.Smart ? "按每张照片的亮暗和彩灯选择起点。" :
                    "将这一组参数同步到其他勾选的照片。保留各自的蒙版、定位和路径。"
            };
            option.Click += async (_, _) => await ApplySeries(mode);
            menu.Items.Add(option);
        }
    }

    private IEnumerable<BatchItem> Targets(SeriesMode mode)
    {
        if (mode != SeriesMode.Smart && !Adjustments.IsEnabled) yield break;
        foreach (var item in queue)
        {
            if (!InBatch(item) || automaticItems.Contains(item)) continue;
            if (mode == SeriesMode.Smart)
            {
                if (item.HasLocalEdits) continue;
            }
            else if (item == Selected) continue;
            yield return item;
        }
    }

    private async Task ApplySeries(SeriesMode mode)
    {
        if (Busy || loading || draggingSetting) return;
        if (regionRequest != null)
        {
            SeriesNote.Text = "请等人物识别结束，再批量调节。";
            return;
        }
        var targets = Targets(mode).ToArray();
        if (targets.Length == 0) return;
        var source = GetSettings();
        var changes = new Dictionary<BatchItem, BloomSettings>();
        int failed = 0;
        if (mode == SeriesMode.Smart)
        {
            using var stop = new CancellationTokenSource();
            batchStop = stop;
            analyzingSeries = true;
            previewRequest?.Cancel();
            BatchProgress.Maximum = targets.Length;
            BatchProgress.Value = 0;
            BatchProgress.Visibility = Visibility.Visible;
            UpdateControls();
            try
            {
                foreach (var item in targets)
                {
                    if (stop.IsCancellationRequested) break;
                    StatusLabel.Text = $"正在分析 {changes.Count + failed + 1} / {targets.Length} · {item.FileName}";
                    try
                    {
                        var stats = item.InputScene ??= await Task.Run(() =>
                        {
                            var document = item.OpenDocument();
                            return SceneStats.Measure(document.MakePreview(1700).Pixels, document.WorkingSpace);
                        });
                        changes[item] = SmartStart(stats, item.Adjustments?.Current ?? PresetLibrary.Default);
                    }
                    catch (Exception ex)
                    {
                        GlowLog.Write("series.analysis.failed", new { item.InputPath }, ex);
                        failed++;
                    }
                    BatchProgress.Value = changes.Count + failed;
                }
            }
            finally
            {
                analyzingSeries = false;
                batchStop = null;
                BatchProgress.Visibility = Visibility.Collapsed;
                UpdateControls();
            }
            if (stop.IsCancellationRequested)
            {
                SeriesNote.Text = "已取消，本次分析结果已丢弃。";
                await RenderPreview();
                return;
            }
        }
        else
        {
            foreach (var item in targets)
            {
                var own = item.Adjustments?.Current ?? PresetLibrary.Default;
                changes[item] = mode switch
                {
                    SeriesMode.Color => own with { Color = source.Color,Mix=own.Mix with {Color=source.Mix.Color} },
                    SeriesMode.Glow => WithGlow(own, source),
                    _ => source with { Space = MergeWholeSpace(source.Space, own.Space) }
                };
            }
        }

        if (changes.Count > 0) lastSeries.Clear();
        var available = queue.ToHashSet();
        foreach (var (item, settings) in changes)
        {
            if (!available.Contains(item) || !item.CanInclude) continue;
            lastSeries[item] = item.Adjustments;
            var next = item.Adjustments?.Copy() ?? new AdjustmentHistory(PresetLibrary.Default);
            next.Record(settings);
            // Explicit sync also pins a setting equal to the default against the batch fallback.
            next.Edited = true;
            SetSeriesItem(item, next);
        }
        UpdateControls();
        SeriesNote.Text = changes.Count == 0 ? $"读取失败 {failed} 张。" :
            $"已调节 {lastSeries.Count} 张，可在菜单中撤销。" + (failed > 0 ? $"读取失败 {failed} 张。" : "");
        if (mode == SeriesMode.Smart || (Selected != null && changes.ContainsKey(Selected)))
            await RenderPreview(immediate: true);
    }

    // Whole-effect sync takes every layer's effect from the source photo, while each
    // destination layer keeps its own position, path, hand mask and spatial selections.
    private static SpaceSettings MergeWholeSpace(SpaceSettings template, SpaceSettings own)
    {
        var sourceLayers = template.Layers();
        var ownLayers = own.Layers();
        var merged = new List<SpaceSettings>(sourceLayers.Count);
        for (int i = 0; i < sourceLayers.Count; i++)
        {
            var layer = sourceLayers[i].Flat();
            if (i < ownLayers.Count && ownLayers[i].Mode != SpaceEffect.None)
            {
                var keep = ownLayers[i];
                layer = layer with
                {
                    X = keep.X, Y = keep.Y, Path = keep.Path, LocalMask = keep.LocalMask,
                    Scene = layer.Scene with { Zone = keep.Scene.Zone, Focus = keep.Scene.Focus, Random = keep.Scene.Random, Exclude = keep.Scene.Exclude }
                };
            }
            else layer = layer with { X = .5, Y = .5, Path = null, LocalMask = null, Scene = layer.Scene.Neutral() };
            merged.Add(layer);
        }
        return SpaceSettings.Pack(merged, Math.Clamp(template.Slot, 0, Math.Max(0, merged.Count - 1)));
    }

    private void SetSeriesItem(BatchItem item, AdjustmentHistory? state)
    {
        item.Adjustments = state;
        item.NotifyAdjustments();
        if (item == Selected && original != null)
        {
            adjustments = item.Adjustments ??= new AdjustmentHistory(PresetLibrary.Default);
            SetSliders(adjustments.Current);
            UpdateHistoryButtons();
        }
        else
        {
            InvalidateThumbnail(item);
            unavailableThumbnails.Remove(item);
            QueueFilmstripThumbnail(item);
        }
    }

    private async Task UndoSeries()
    {
        if (Busy || loading || draggingSetting) return;
        int restored = 0;
        var available = queue.ToHashSet();
        foreach (var (item, before) in lastSeries)
        {
            if (!item.CanInclude || !available.Contains(item)) continue;
            SetSeriesItem(item, before);
            restored++;
        }
        lastSeries.Clear();
        UpdateControls();
        SeriesNote.Text = $"已撤销 {restored} 张的批量调节。";
        await RenderPreview(immediate: true);
    }
}
