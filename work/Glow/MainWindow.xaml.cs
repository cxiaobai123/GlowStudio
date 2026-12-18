using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CaptureOneGlow;

public partial class MainWindow : Window
{
    private static readonly Brush IdleBorder = new SolidColorBrush(Color.FromRgb(57, 73, 87));
    private static readonly Brush DropBorder = new SolidColorBrush(Color.FromRgb(128, 226, 210));
    private const double MaximumZoom = 64;
    private readonly ObservableCollection<BatchItem> queue = [];
    private readonly HashSet<string> inputPaths = new(BatchQueue.PathComparer);
    private readonly string[] arguments;
    private readonly NativeRoundTrip? nativeJob;
    private readonly HashSet<BatchItem> automaticItems = [];
    private readonly DispatcherTimer autoTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer watchTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer gestureTimer = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private DispatcherTimer? nativeCancelTimer;
    private AdjustmentHistory adjustments = new(PresetLibrary.Default);
    private List<BloomSettings> history => adjustments.Entries;
    private StylePreset? recommendedStyle;
    private readonly Dictionary<string, DateTime> watchCandidates = new(BatchQueue.PathComparer);
    private FileSystemWatcher? inboxWatcher;
    private CaptureOneConnection connection = CaptureOneConnection.Load();
    private (ushort[] Pixels, int Width, int Height) preview;
    private (ushort[] Pixels, int Width, int Height) draftPreview;
    private BitmapSource? original;
    private CancellationTokenSource? previewRequest;
    private long previewSequence;
    private CancellationTokenSource? batchStop;
    private bool exportDialogOpen;
    private string? outputFolder;
    private TiffDocument? selectedDocument;
    private double zoom = 1;
    private Point? panStart;
    private Point panOffset;
    private bool holdingOriginal;
    private bool loading;
    private bool settingPreset;
    private bool draggingSetting;
    private bool draftPending;
    private bool renderingDraft;
    private bool updatingQueueSelection;
    private bool draggingSplit;
    private int previewLoadVersion;
    private int historyIndex { get => adjustments.Index; set => adjustments.Index = value; }

    private BatchItem? Selected => QueueList.SelectedItem as BatchItem;
    private bool Busy => batchStop != null;
    private static bool NeedsProcessing(BatchItem item) => item.CanInclude;
    private static bool InBatch(BatchItem item) => item.IsIncluded && NeedsProcessing(item);

    internal MainWindow(string[] arguments) : this(arguments, null) { }

    internal MainWindow(string[] arguments, NativeRoundTrip? nativeJob)
    {
        this.arguments = arguments;
        this.nativeJob = nativeJob;
        InitializeComponent();

        QueueList.ItemsSource = queue;
        InitializeGlowSliders();
        AllowDrop = true;
        UpdateThresholdLine();
        BuildPresetButtons();
        UpdateHistoryButtons();
        GlideSlider[] parameters = [CeilingSlider, PresetAmountSlider];
        // Bind inherited GlideSlider events at compile time. BAML resolves these by name
        // and cannot bind Settings_Changed's more general RoutedEventArgs signature.
        foreach (var slider in parameters)
        {
            slider.DefaultValue = slider.Value;
            slider.ValueChanged += Settings_Changed;
            slider.GestureStarted += SettingGesture_Started;
            slider.GestureCompleted += SettingGesture_Completed;
        }
        SplitSlider.DefaultValue = SplitSlider.Value;
        SplitSlider.ValueChanged += Split_Changed;
        InitializeProtectionControls();
        InitializePostTools();
        InitializeStudio();
        InitializeQuickTools();
        ControlPanel.SizeChanged += (_, e) =>
        {
            HistogramSection.Visibility = e.NewSize.Height < 520 ? Visibility.Collapsed : Visibility.Visible;
            if (e.HeightChanged && postTab == 6) ResizeTools();
        };
        SizeChanged += (_, e) => { if (e.WidthChanged && postTab == 6) ResizeTools(); };
        gestureTimer.Tick += GestureTimer_Tick;
        if (arguments.Length == 0)
        {
            Width = Math.Min(820,SystemParameters.WorkArea.Width);
            Height = 340;
        }
        else if (nativeJob == null && arguments.All(connection.ShouldAutomaticallyProcess))
        {
            ShowActivated = false;
            WindowState = WindowState.Minimized;
        }
        ResetPlaceholder();
        Loaded += LoadFromArguments;
        PreviewKeyDown += OnPreviewKeyDown;
        QueueList.PreviewMouseDown+=RangeClick;
        PreviewKeyUp += OnPreviewKeyUp;
        Deactivated += (_, _) => ReleaseOriginal();
        autoTimer.Tick += AutoTimer_Tick;
        watchTimer.Tick += WatchTimer_Tick;
    }

    private void LoadFromArguments(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadFromArguments;
        StartRecovery();
        if(preferences.Maximize && WindowState!=WindowState.Minimized && nativeJob==null) WindowState=WindowState.Maximized;
        if (nativeJob != null)
        {
            OpenButton.Visibility = Visibility.Collapsed;
            ConnectionButton.Visibility = Visibility.Collapsed;
            AllowDrop = false;
            CancelButton.Content = "返回 Capture One";
            CancelButton.Width = 110;
            Title += " · 原生往返";
            queueSwitch.IsChecked = false;
            queueSwitch.IsEnabled = false;
            queueSwitch.Content = "Capture One 往返 · 当前照片前台处理";
            queueSwitch.ToolTip = "原生往返窗口逐张前台处理，确保回传结果包含本次生成、清场或超分。";
            AddImages(nativeJob.Paths.Select(path => new DroppedImage(path, false)), roundTrip: true);
            nativeCancelTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            nativeCancelTimer.Tick += WatchNativeCancellation;
            nativeCancelTimer.Start();
            return;
        }
        ConfigureWatcher();
        ReceiveCaptureOneFiles(arguments);
        _=RestoreTickets();
    }

    internal void ReceiveCaptureOneFiles(string[] paths)
    {
        if (paths.Length == 0)
            return;

        var images = paths.Where(TiffDocument.IsTiffPath).ToArray();
        var copies = paths.Where(path => ImageDrop.IsSupported(path) && !TiffDocument.IsTiffPath(path))
            .Select(path => new DroppedImage(path, false)).ToArray();
        int skipped = paths.Length - images.Length - copies.Length;
        var automatic = images.Where(connection.ShouldAutomaticallyProcess).ToHashSet(BatchQueue.PathComparer);
        var manual = images.Where(path => !automatic.Contains(path)).Select(path => new DroppedImage(path, false));
        if (images.Length != automatic.Count || skipped > 0)
        {
            AddImages(manual, roundTrip: true, skipped);
            if (WindowState == WindowState.Minimized && images.Length != automatic.Count)
                WindowState = WindowState.Normal;
        }
        if (copies.Length > 0)
        {
            AddImages(copies, roundTrip: false);
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
        }
        if (automatic.Count > 0)
        {
            var added = AddImages(automatic.Select(path => new DroppedImage(path, false)), roundTrip: false, previewFirst: false,
                acceptReexports: true);
            automaticItems.UnionWith(added);
            if (added.Count > 0)
            {
                StatusLabel.Text = $"Capture One 已送达 {added.Count} 张，准备按自动预设导出。";
                autoTimer.Stop();
                autoTimer.Start();
            }
        }
    }

    private List<BatchItem> AddImages(IEnumerable<DroppedImage> files, bool roundTrip, int skipped = 0, bool previewFirst = true,
        bool acceptReexports = false)
    {
        bool wasEmpty = queue.Count == 0;
        int added = 0;
        int duplicate = 0;
        List<BatchItem> newItems = [];
        foreach (var file in files)
        {
            try
            {
                string fullPath = Path.GetFullPath(file.Path);
                if (inputPaths.Contains(fullPath))
                {
                    var old = acceptReexports ? queue.FirstOrDefault(item => BatchQueue.PathComparer.Equals(item.InputPath, fullPath)) : null;
                    if (old is { IsRoundTrip: false } && old.State != BatchState.Processing && old.HasNewInputVersion())
                    {
                        queue.Remove(old);
                        lastSeries.Remove(old);
                        old.PropertyChanged -= QueueItem_Changed;
                        inputPaths.Remove(fullPath);
                        automaticItems.Remove(old);
                    }
                    else
                    {
                        duplicate++;
                        DeleteTemporary(file.Path, file.IsTemporary);
                        continue;
                    }
                }
                if (!File.Exists(fullPath))
                {
                    skipped++;
                    DeleteTemporary(file.Path, file.IsTemporary);
                    continue;
                }

                var item = new BatchItem(fullPath, roundTrip, file.OriginalName, file.IsTemporary);
                item.PropertyChanged += QueueItem_Changed;
                queue.Add(item);
                inputPaths.Add(fullPath);
                newItems.Add(item);
                added++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                skipped++;
                DeleteTemporary(file.Path, file.IsTemporary);
            }
        }

        if (wasEmpty && added > 0)
        {
            ExpandWindow();
        }
        if (queue.Count > 0)
            QueuePanel.Visibility = Visibility.Visible;
        if (previewFirst && QueueList.SelectedIndex < 0 && newItems.Count > 0 && !Busy)
        {
            QueueList.SelectedItem = newItems[0];
        }
        UpdateControls();
        if (added > 0 && (duplicate > 0 || skipped > 0))
            StatusLabel.Text = $"已加入 {added} 张，重复 {duplicate} 张，无法读取 {skipped} 张。";
        else if (added > 0 && !wasEmpty && !Busy)
            StatusLabel.Text = $"已加入 {added} 张，点击队列中的照片可预览。";
        else if (added == 0 && skipped > 0)
            StatusLabel.Text = roundTrip ? "未收到可用 TIFF。请在 Capture One 的「编辑方式」设置 TIFF。"
                                         : "请选择可读取的图片文件。";
        else if (added == 0 && duplicate > 0)
            StatusLabel.Text = "这些文件已在队列中。";
        return newItems;
    }

    private void ExpandWindow()
    {
        var available = SystemParameters.WorkArea;
        double centerX = Left + ActualWidth / 2;
        double centerY = Top + ActualHeight / 2;
        MinWidth = Math.Min(940, available.Width);
        MinHeight = Math.Min(550, available.Height);
        Width = Math.Min(1360, available.Width);
        Height = Math.Min(806, available.Height);
        if (available.Contains(new Point(centerX, centerY)))
        {
            Left = Math.Clamp(centerX - Width / 2, available.Left, available.Right - Width);
            Top = Math.Clamp(centerY - Height / 2, available.Top, available.Bottom - Height);
        }
    }

    private void ResetPlaceholder()
    {
        ShowPlaceholder("把照片拖到这里", "拖入后即可离线修图。需要云端编辑时，打开「AI 合成」→「API 整图编辑」。");
        StatusLabel.Text = "TIFF · JPEG · PNG · WebP · PSD · HEIF · AVIF · JPEG XL";
    }

    private void ShowPlaceholder(string title, string details)
    {
        PreviewMessage.Text = title;
        PreviewDescription.Text = details;
        Placeholder.Visibility = Visibility.Visible;
    }

    private async void Queue_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is { } item)
            QueueList.ScrollIntoView(item);
        if (!Busy)
            await LoadPreview(Selected);
    }

    private void PreviousImage_Click(object sender, RoutedEventArgs e) => MoveQueueSelection(-1);
    private void NextImage_Click(object sender, RoutedEventArgs e) => MoveQueueSelection(1);

    private bool MoveQueueSelection(int direction)
    {
        if (Busy || queue.Count == 0)
            return false;
        int index = Math.Clamp(QueueList.SelectedIndex + direction, 0, queue.Count - 1);
        if (index == QueueList.SelectedIndex)
            return false;
        QueueList.SelectedIndex = index;
        return true;
    }

    private async Task LoadPreview(BatchItem? item)
    {
        int version = ++previewLoadVersion;
        if(selectedDocument!=null)
        {
            var old=queue.FirstOrDefault(x=>BatchQueue.PathComparer.Equals(x.InputPath,selectedDocument.Path));
            if(old!=null) old.CompositeDraft.Super=ReadSuperConfig();
        }
        CancelComposite();
        StopParts();
        facePick.IsChecked = false;
        faceCandidates = null;
        showRegionMask.IsChecked = false;
        regionRequest?.Cancel();
        regionClickMode = 0;
        previewRequest?.Cancel();
        liveThumbnail = null;
        StopQuickPreviews();
        filmstripSample = default;
        original = null;
        monitorOriginal = null;
        inputPlot = effectPlot = null;
        fullLayer = draftLayer = null;
        selectedDocument = null;
        PreviewImage.Source = null;
        PreviewTools.Visibility = Visibility.Collapsed;
        ResetProtectionPreview();
        UpdateSplit();
        if (item == null)
        {
            loading = false;
            FileLabel.Text = "";
            FileLabel.ToolTip = null;
            ControlPanel.Visibility = Visibility.Collapsed;
            QueuePanel.Visibility = queue.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ResetPlaceholder();
            UpdateControls();
            return;
        }

        loading = true;
        UpdateControls();
        FileLabel.Text = item.FileName;
        FileLabel.ToolTip = item.InputPath;
        ShowPlaceholder("正在读取图像", item.FileName);
        StatusLabel.Text = "读取图像中…";
        try
        {
            var loaded = await Task.Run(() =>
            {
                var input = item.State == BatchState.Completed && item.OutputPath is { } saved
                    ? TiffDocument.OpenCopy(saved)
                    : item.OpenDocument();
                var pixels = input.MakePreview(preferences.Edge(input));
                // Segmentation and click correction stay on one grid even after changing preview quality.
                var oldRegion=item.Regions;
                int mw=oldRegion?.Width??0,mh=oldRegion?.Height??0;
                int analysisEdge=mw>0?Math.Max(mw,mh):Math.Min(1700,Math.Max(input.Width,input.Height));
                var analysis=analysisEdge==Math.Max(pixels.Width,pixels.Height)?pixels:input.MakePreview(analysisEdge);
                if(mw>0 && (analysis.Width!=mw || analysis.Height!=mh))
                    analysis=(GenerationGrid.Resize(analysis.Pixels,analysis.Width,analysis.Height,mw,mh),mw,mh);
                var screen = input.WorkingSpace.ForAi(analysis.Pixels, analysis.Width, analysis.Height,CancellationToken.None);
                return (Document: input, Preview: pixels, Draft: BuildDraft(pixels,preferences.DraftEdge), Filmstrip: BuildDraft(pixels, FilmstripEdge),
                    Original: MakeBitmap(screen, analysis.Width, analysis.Height),
                    Monitor: DisplayOriginal(pixels.Pixels,pixels.Width,pixels.Height,input.WorkingSpace),
                    Plot: PlotData.Measure(pixels.Pixels,pixels.Width,pixels.Height,input.WorkingSpace,"原图"));
            });
            if (version != previewLoadVersion)
                return;
            adjustments = item.Adjustments ??= new AdjustmentHistory(PresetLibrary.Default);
            SetSliders(adjustments.Current);
            UpdateRegionControls(item);
            UpdateHistoryButtons();
            preview = loaded.Preview;
            draftPreview = loaded.Draft;
            filmstripSample = loaded.Filmstrip;
            original = loaded.Original;
            monitorOriginal = loaded.Monitor;
            inputPlot = loaded.Plot;
            selectedDocument = loaded.Document;
            if(!item.CompositeDraft.DefaultsApplied)
            {
                item.CompositeDraft.Engine=preferences.Engine;
                item.CompositeDraft.Resolution=preferences.Resolution;
                item.CompositeDraft.Fast=preferences.Fast;
            }
            if(item.CompositeDraft.Super is { } config) ApplySuperConfig(config);
            else { SetSuperDefaults();superStrength.Value=65; }
            superPanel.IsExpanded=historyPanel.IsExpanded=false;
            restorePost.IsChecked=preferences.RestorePost;
            PixelButton.ToolTip=$"1 个预览像素对应 1 个屏幕像素。\n预览 {preview.Width} × {preview.Height}，原片 {loaded.Document.Width} × {loaded.Document.Height}。";
            UpdateColorBadge();
            gamutWarning.Visibility = selectedDocument.WorkingSpace.Native ? Visibility.Visible : Visibility.Collapsed;
            gamutWarning.IsChecked = preferences.Gamut;
            FileLabel.Text = $"{item.FileName}   ·   {loaded.Document.Width} × {loaded.Document.Height}   ·   {loaded.Document.BitDepth} 位   ·   预览 {100d*preview.Width/loaded.Document.Width:0.#}%  {preview.Width} × {preview.Height}   ·   输入 {loaded.Document.ProfileName}";
            FileLabel.ToolTip = item.InputPath + "\n" + loaded.Document.PreviewColorNote;
            PreviewImage.Source = monitorOriginal;
            Placeholder.Visibility = Visibility.Collapsed;
            ControlPanel.Visibility = Visibility.Visible;
            bool completed = item.State == BatchState.Completed;
            ComparisonTools.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
            CompletedPreviewLabel.Visibility = completed ? Visibility.Visible : Visibility.Collapsed;
            PreviewTools.Visibility = Visibility.Visible;
            UpdateHistogram();
            UpdateSceneHint(item);
            UpdateCanvasSize();
            RefreshProtectionPreview();
            RefreshStyleSuggestion();
        }
        catch (Exception ex)
        {
            if (version != previewLoadVersion)
                return;
            GlowLog.Write("preview.failed", new { item.InputPath }, ex);
            ControlPanel.Visibility = Visibility.Collapsed;
            ShowPlaceholder("无法预览这张图片", item.Error ?? ex.Message);
            StatusLabel.Text = item.Error ?? ex.Message;
            return;
        }
        finally
        {
            if (version == previewLoadVersion)
            {
                loading = false;
                UpdateControls();
            }
        }

        if (postTab == 4) _ = PrepareParts();
        if (postTab == 6) _ = OpenComposite();
        await RenderPreview();
    }

    private void UpdateControls()
    {
        bool ready = !loading && !Busy;
        var item = Selected;
        int writes = queue.Count(item => item.IsRoundTrip && InBatch(item));
        int copies = queue.Count(item => !item.IsRoundTrip && InBatch(item));
        int eligible = queue.Count(NeedsProcessing);
        int included = writes + copies;
        QueueCount.Text = $"{included} / {eligible} 张";
        QueueSelection.IsChecked = included == 0 ? false : included == eligible ? true : null;
        QueueSelection.IsEnabled = ready && eligible > 0;
        QueueList.IsEnabled = !Busy;
        PreviousImageButton.IsEnabled = !Busy && QueueList.SelectedIndex > 0;
        NextImageButton.IsEnabled = !Busy && QueueList.SelectedIndex < queue.Count - 1;
        RemoveButton.IsEnabled = ready && item != null;
        RevealButton.IsEnabled = ready && item?.OutputPath != null;
        FileActions.IsEnabled = ready;
        Adjustments.IsEnabled = ready && item != null && NeedsProcessing(item) && original != null;
        ToolTabs.IsEnabled = Adjustments.IsEnabled;
        if (Adjustments.IsEnabled && IsVisible && WindowState != WindowState.Minimized) usedWorkspace = true;
        SectionAmounts.IsEnabled = compositeJob==null && Adjustments.IsEnabled;
        CancelButton.IsEnabled = ready;
        ApplyButton.Visibility = item == null || !NeedsProcessing(item) ? Visibility.Collapsed : Visibility.Visible;
        ApplyButton.IsEnabled = ready && item != null && NeedsProcessing(item);
        ApplyButton.Content = item?.IsRoundTrip == true && selectedDocument?.CanApplyInPlace != false
            ? (queue.Count == 1 ? "应用并返回" : "写回当前") : "导出当前…";
        if (item?.IsRoundTrip != true || selectedDocument?.CanApplyInPlace == false)
            ApplyButton.Visibility = Visibility.Collapsed;
        ExportButton.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = ready && item != null && original != null;
        BatchButton.Visibility = queue.Count > 1 && copies > 0 ? Visibility.Visible : Visibility.Collapsed;
        BatchButton.IsEnabled = ready && copies > 0;
        BatchButton.Content = $"批量导出副本 ({copies})";
        WriteBatchButton.Visibility = queue.Count > 1 && writes > 0 ? Visibility.Visible : Visibility.Collapsed;
        WriteBatchButton.IsEnabled = ready && writes > 0;
        if (cleanupRequest != null || compositeJob != null)
            ApplyButton.IsEnabled = ExportButton.IsEnabled = BatchButton.IsEnabled = WriteBatchButton.IsEnabled = false;
        WriteBatchButton.Content = nativeJob == null ? $"批量写回 C1 ({writes})" : $"应用并回传 ({writes})";
        StopButton.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        StopButton.IsEnabled = Busy && batchStop?.IsCancellationRequested == false;
        UpdateSeriesControls(included);
        UpdateProtectionControls();
        // A newly loaded photo only has its preview ready after the loading flag clears,
        // so refresh the simple panel here as well as from SetSliders.
        if (simpleReady && !loading && original != null) SyncSimplePanel();
    }

    private void UpdateSeriesControls(int included)
    {
        bool ready = !Busy && !loading;
        SeriesTools.Visibility = queue.Count > 1 || lastSeries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SeriesButton.IsEnabled = ready && (included > 0 || lastSeries.Count > 0);
        SeriesButton.Content = $"批量调节 · {included} 张 ▾";
        SeriesNote.Text = lastSeries.Count == 0 ? "勾选照片，逐张起调或同步当前效果。" :
            $"可撤销 {lastSeries.Count} 张。后续单独改过的照片会保留。";
    }

    private void QueueItem_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (!updatingQueueSelection && e.PropertyName == nameof(BatchItem.IsIncluded))
            UpdateControls();
        if (e.PropertyName == nameof(BatchItem.OutputPath) && sender is BatchItem { State: BatchState.Completed } item)
            RefreshCompletedThumbnail(item);
    }

    private void QueueSelection_Click(object sender, RoutedEventArgs e)
    {
        var eligible = queue.Where(NeedsProcessing).ToArray();
        bool include = !eligible.All(item => item.IsIncluded);
        updatingQueueSelection = true;
        foreach (var item in eligible)
            item.IsIncluded = include;
        updatingQueueSelection = false;
        UpdateControls();
    }

    private async void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (QueueList == null || Selected == null || settingPreset || Busy || loading)
            return;
        if(!draggingSetting && sender==PresetAmountSlider && e is RoutedPropertyChangedEventArgs<double> change && change.OldValue>0 && change.NewValue==0)
            Selected.LastGlowAmount=change.OldValue/100;
        if(sender==PresetAmountSlider || sender==StrengthSlider) SyncSceneGlow();

        if (e is RoutedPropertyChangedEventArgs<double>)
        {
            UpdateThresholdLine();
            if (draggingSetting)
            {
                draftPending = true;
                return;
            }
        }
        RecordSettings();
        await RenderPreview();
    }

    private async void Preset_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is string id && PresetLibrary.BuiltIn.FirstOrDefault(p => p.Id == id) is { } preset)
        {
            var current = GetSettings();
            await ShowPreset(WithGlow(current, preset.Settings));
        }
    }

    private void SetSliders(BloomSettings settings)
    {

        settingPreset = true;
        StrengthSlider.Value = settings.Strength * 100;
        RadiusSlider.Value = settings.RadiusPercent;
        ThresholdSlider.Value = settings.Threshold * 100;
        SoftnessSlider.Value = settings.Softness * 100;
        SaturationSlider.Value = settings.Saturation * 100;
        ProtectionSlider.Value = settings.HighlightProtection * 100;
        StreaksSlider.Value = settings.Streaks * 100;
        KneeSlider.Value = (settings.Knee >= 0 ? settings.Knee : settings.Softness) * 100;
        WarmthSlider.Value = settings.Warmth * 100;
        CeilingSlider.Value = settings.SourceCeiling <= 0 ? 100 : settings.SourceCeiling * 100;
        BlendChoice.SelectedIndex = Enum.IsDefined(settings.BlendMode) ? (int)settings.BlendMode : 0;
        LuminanceSources.IsChecked = settings.LuminanceOnly;
        PresetAmountSlider.Value = (settings.PresetAmount ?? 1) * 100;
        SetSectionMix(settings.Mix);
        SyncSceneGlow();
        SetPostControls(settings);
        SetColorControls(settings.Color);
        settingPreset = false;
        UpdateThresholdLine();
        SyncSimplePanel();
    }

    private async Task ShowPreset(BloomSettings settings, bool record = true)
    {
        SetSliders(settings);
        if (record)
            CompareEffect.IsChecked = true;
        if (record)
            RecordSettings();
        await RenderPreview(immediate: true);
    }

    private void RecordSettings()
    {
        var current = GetSettings();
        if (!adjustments.Record(current)) return;
        if (Selected != null) ForgetSeriesItem(Selected);
        Selected?.NotifyAdjustments();
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        if (simpleReady && !draggingSetting && !settingPreset && !loading) SyncSimplePanel();
        if(postTab==6)
        {
            UndoButton.IsEnabled = compositeJob==null && Selected?.CompositeDraft.Undo.Count>0;
            RedoButton.IsEnabled = compositeJob==null && Selected?.CompositeDraft.Redo.Count>0;
            return;
        }
        UndoButton.IsEnabled = historyIndex > 0;
        RedoButton.IsEnabled = historyIndex + 1 < history.Count;
    }

    private async void Undo_Click(object sender, RoutedEventArgs e) => await StepHistory(-1);
    private async void Redo_Click(object sender, RoutedEventArgs e) => await StepHistory(1);

    private async Task StepHistory(int direction)
    {
        if(postTab==6) { await StepScene(direction); return; }
        await StepAdjustmentHistory(direction);
    }

    private async Task StepAdjustmentHistory(int direction)
    {
        int next = historyIndex + direction;
        if (Busy || loading || draggingSetting || next < 0 || next >= history.Count)
            return;
        historyIndex = next;
        if (Selected != null) ForgetSeriesItem(Selected);
        UpdateHistoryButtons();
        await ShowPreset(history[next], record: false);
    }

    private void SettingGesture_Started(object? sender, EventArgs e)
    {
        if(sender==PresetAmountSlider && Selected is { } active && PresetAmountSlider.Value>0)
            active.LastGlowAmount=PresetAmountSlider.Value/100;
        draggingSetting = true;
        draftPending = false;
        previewRequest?.Cancel();
        gestureTimer.Start();
    }

    private async void SettingGesture_Completed(object? sender, EventArgs e)
    {
        draggingSetting = false;
        draftPending = false;
        gestureTimer.Stop();
        if(postTab==6){UpdateRound();UpdateSuperPanel();}
        RecordSettings();
        await RenderPreview(immediate: true);
    }

    private async void GestureTimer_Tick(object? sender, EventArgs e)
    {
        if (!draggingSetting || !draftPending || renderingDraft || loading || Busy)
            return;
        draftPending = false;
        renderingDraft = true;
        try { await RenderPreview(draft: true); }
        finally { renderingDraft = false; }
    }

    internal static (ushort[] Pixels, int Width, int Height) BuildDraft((ushort[] Pixels, int Width, int Height) source, int edge = 880)
    {
        if (Math.Max(source.Width, source.Height) <= edge)
            return source;
        double factor = edge / (double)Math.Max(source.Width, source.Height);
        int width = Math.Max(1, (int)Math.Round(source.Width * factor));
        int height = Math.Max(1, (int)Math.Round(source.Height * factor));
        var pixels = new ushort[width * height * 3];
        for (int y = 0; y < height; y++)
        {
            int sourceY = y * source.Height / height;
            for (int x = 0; x < width; x++)
            {
                int sourceX = x * source.Width / width;
                int i = (sourceY * source.Width + sourceX) * 3;
                int target = (y * width + x) * 3;
                pixels[target] = source.Pixels[i];
                pixels[target + 1] = source.Pixels[i + 1];
                pixels[target + 2] = source.Pixels[i + 2];
            }
        }
        return (pixels, width, height);
    }


    private BloomSettings GetSettings() => new(StrengthSlider.Value / 100, RadiusSlider.Value, ThresholdSlider.Value / 100,
        SoftnessSlider.Value / 100, SaturationSlider.Value / 100, ProtectionSlider.Value / 100, StreaksSlider.Value / 100,
        KneeSlider.Value / 100, WarmthSlider.Value / 100, CeilingSlider.Value / 100,
        LuminanceSources.IsChecked == true, (BloomBlendMode)Math.Max(0, BlendChoice.SelectedIndex), PresetAmountSlider.Value / 100)
        { Optics = ReadOptics(), Space = ReadSpace(), Lens = ReadLens(), Portrait = ReadPortrait(), Color = ReadColor(),Mix=ReadSectionMix() };

    private async void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        if (postTab == 6) { await ClearComposite(); return; }
        if (postTab == 4)
        {
            if (Selected is { Regions: { } regions } item)
            {
                item.Regions = regions with { Person = default, Background = default, Looks = [] };
                item.PreviousLook.Clear();
                UpdateRegionControls(item);
                MarkLocallyAdjusted(item);
            }
            var localSettings=GetSettings();
            await ShowPreset(localSettings with {Mix=localSettings.Mix with {Local=null}});
            return;
        }
        var current = GetSettings();
        await ShowPreset(postTab switch
        {
            1 => current with { Space = default,Mix=current.Mix with {Space=null,FxFocus=null} },
            2 => current with { Lens = default,Mix=current.Mix with {Lens=null} },
            3 => current with { Portrait = default,Mix=current.Mix with {Portrait=null} },
            5 => current with { Color = default,Mix=current.Mix with {Color=null} },
            _ => WithGlow(current, PresetLibrary.Default)
        });
    }

    private void ResetParameter_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not TextBlock { Tag: string name } || FindName(name + "Slider") is not GlideSlider slider)
            return;
        slider.ResetToDefault();
        e.Handled = true;
    }

    private void ValueEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox input || e.Key is not (Key.Enter or Key.Escape or Key.Up or Key.Down))
            return;
        var binding = input.GetBindingExpression(TextBox.TextProperty);
        if (e.Key == Key.Enter)
            binding?.UpdateSource();
        else if (e.Key == Key.Escape)
            binding?.UpdateTarget();
        else if (FindName(input.Name[..^5] + "Slider") is Slider slider)
        {
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? slider.LargeChange : slider.SmallChange;
            slider.Value += e.Key == Key.Up ? step : -step;
            binding?.UpdateTarget();
        }
        e.Handled = true;
    }

    private void ValueEditor_Focus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();

    private void Fit_Click(object sender, RoutedEventArgs e) => SetZoom(1);
    private void Zoom_Click(object sender, RoutedEventArgs e) => SetZoom(2);
    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCanvasSize();

    private void SetZoom(double value, Point? anchor = null, bool pixelView = false)
    {
        double next = Math.Clamp(value, pixelView ? .001 : 1, MaximumZoom);
        if (original == null || (next == zoom && anchor.HasValue))
            return;

        Point? fraction = null;
        if (anchor is Point cursor && PreviewCanvas.ActualWidth > 0 && PreviewCanvas.ActualHeight > 0)
        {
            var point = ImageViewport.TranslatePoint(cursor, PreviewCanvas);
            fraction = new Point(Math.Clamp(point.X / PreviewCanvas.ActualWidth, 0, 1),
                                 Math.Clamp(point.Y / PreviewCanvas.ActualHeight, 0, 1));
        }

        zoom = next;
        SetPreviewSampling();
        ZoomReadout.Text = $"{zoom:0.##}×";
        UpdateCanvasSize();
        ImageViewport.UpdateLayout();
        if (fraction is Point focus && anchor is Point anchorPoint)
        {
            var point = new Point(focus.X * PreviewCanvas.ActualWidth, focus.Y * PreviewCanvas.ActualHeight);
            var shifted = PreviewCanvas.TranslatePoint(point, ImageViewport) - anchorPoint;
            ImageViewport.ScrollToHorizontalOffset(ImageViewport.HorizontalOffset + shifted.X);
            ImageViewport.ScrollToVerticalOffset(ImageViewport.VerticalOffset + shifted.Y);
        }
        else
        {
            ImageViewport.ScrollToHorizontalOffset(ImageViewport.ScrollableWidth / 2);
            ImageViewport.ScrollToVerticalOffset(ImageViewport.ScrollableHeight / 2);
        }
    }

    private void UpdateCanvasSize()
    {
        if (original == null || ImageViewport.ActualWidth < 1 || ImageViewport.ActualHeight < 1)
            return;
        double fit = Math.Min(ImageViewport.ActualWidth / preview.Width, ImageViewport.ActualHeight / preview.Height);
        PreviewCanvas.Width = Math.Max(1, fit * preview.Width * zoom);
        PreviewCanvas.Height = Math.Max(1, fit * preview.Height * zoom);
        RefreshSpaceGuide();
        UpdateSplit();
    }

    private void Split_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateSplit();

    private void UpdateSplit()
    {
        RefreshLampGuide();
        UpdateProtectionVisibility();
        RefreshSpaceGuide();
        if (SplitSlider == null || SplitControl == null || SplitImage == null)
            return;
        bool visible = original != null && CompareSplit.IsChecked == true && !holdingOriginal
                       && Selected?.State != BatchState.Completed;
        SplitControl.Visibility = SplitImage.Visibility = SplitMarker.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SplitImage.Source = visible ? monitorOriginal ?? original : null;
        if (visible && double.IsFinite(PreviewCanvas.Width) && double.IsFinite(PreviewCanvas.Height))
        {
            double x = PreviewCanvas.Width * SplitSlider.Value;
            SplitClip.Rect = new Rect(0, 0, x, PreviewCanvas.Height);
            SplitMarker.X1 = SplitMarker.X2 = x;
            SplitMarker.Y2 = PreviewCanvas.Height;
        }
    }

    private void Photo_MouseDown(object sender, MouseButtonEventArgs e)
    {
        bool split = SplitHitLine.IsVisible && SplitHitLine.IsMouseOver;
        if (original == null)
            return;
        if (!split && postTab==2 && (lampPick.IsChecked==true || HitLamp(e.GetPosition(PreviewCanvas))) && PreviewCanvas.IsMouseOver &&
            !Busy && !loading && Adjustments.IsEnabled && e.ChangedButton==MouseButton.Left)
        {
            if(!ImageViewport.CaptureMouse())return;
            lampBefore=ReadLens();
            movingLamp=true;
            SettingGesture_Started(this,EventArgs.Empty);
            CompareEffect.IsChecked=true;
            if(lampBefore.Fill==0)Put("lampFill",30);
            MoveLamp(e.GetPosition(PreviewCanvas));
            e.Handled=true;
            return;
        }
        if (!split && StartBackdrop(e.GetPosition(PreviewCanvas))) { e.Handled=true; return; }
        if (!split && (PickRemoval(e.GetPosition(PreviewCanvas)) || BeginFaceDrag(e.GetPosition(PreviewCanvas)) || CorrectRegion(e.GetPosition(PreviewCanvas)) || ClickPart(e.GetPosition(PreviewCanvas))))
        {
            e.Handled = true;
            return;
        }
        if (!split && StartSpaceGesture(e.GetPosition(PreviewCanvas)))
        {
            e.Handled = true;
            return;
        }
        if (StartMaskAt(e.GetPosition(PreviewCanvas)))
        {
            e.Handled = true;
            return;
        }
        if (!split && e.ClickCount == 2 && PreviewCanvas.IsMouseOver)
        {
            SetZoom(zoom > 1 ? 1 : 2, e.GetPosition(ImageViewport));
            e.Handled = true;
            return;
        }
        if ((!split && zoom <= 1) || !ImageViewport.CaptureMouse())
            return;
        draggingSplit = split;
        if (draggingSplit)
        {
            e.Handled = true;
            return;
        }
        panStart = e.GetPosition(ImageViewport);
        panOffset = new Point(ImageViewport.HorizontalOffset, ImageViewport.VerticalOffset);
        e.Handled = true;
    }

    private void Photo_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (faceStart != null) { e.Handled = true; return; }
        FaceHover.Children.Clear();
        if (original == null)
            return;
        if (activeBrush == null)
        {
            SetZoom(zoom * Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(ImageViewport));
            UpdateBrushCursor(e.GetPosition(PreviewCanvas));
        }
        e.Handled = true;
    }

    private void Photo_MouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(PreviewCanvas);
        if(movingLamp){MoveLamp(point);e.Handled=true;return;}
        SampleAt(point);
        if(backdropDrag!=null && e.LeftButton==MouseButtonState.Pressed)
        {
            MoveBackdrop(point);
            e.Handled=true;
            return;
        }
        if (facePick.IsChecked == true) { MoveFaceDrag(point); return; }
        if (e.LeftButton != MouseButtonState.Pressed && postTab == 4) HoverPart(point);
        UpdateBrushCursor(point);
        if (e.LeftButton != MouseButtonState.Pressed)
            return;
        if (spaceStroke != null)
        {
            ExtendSpaceGesture(point);
            e.Handled = true;
            return;
        }
        if (activeBrush != null)
        {
            ExtendMaskStroke(ToMaskPoint(point));
            e.Handled = true;
            return;
        }
        if (draggingSplit)
        {
            MoveSplit(e.GetPosition(PreviewCanvas).X);
            e.Handled = true;
            return;
        }
        if (panStart is not { } start)
            return;
        var delta = e.GetPosition(ImageViewport) - start;
        ImageViewport.ScrollToHorizontalOffset(panOffset.X - delta.X);
        ImageViewport.ScrollToVerticalOffset(panOffset.Y - delta.Y);
    }

    private void MoveSplit(double position)
    {
        if (PreviewCanvas.ActualWidth > 0)
            SplitSlider.Value = Math.Clamp(position / PreviewCanvas.ActualWidth, 0, 1);
    }

    private void Photo_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if(movingLamp){MoveLamp(e.GetPosition(PreviewCanvas));FinishLamp();e.Handled=true;return;}
        if (faceStart != null)
        {
            FinishFaceDrag(e.GetPosition(PreviewCanvas));
            e.Handled = true;
        }
        if (spaceStroke != null)
        {
            ExtendSpaceGesture(e.GetPosition(PreviewCanvas));
            FinishSpaceGesture();
            e.Handled = true;
        }
        if (activeBrush != null)
        {
            ExtendMaskStroke(ToMaskPoint(e.GetPosition(PreviewCanvas)));
            FinishMaskStroke(commit: true);
            e.Handled = true;
        }
        ImageViewport.ReleaseMouseCapture();
    }

    private void Photo_LostCapture(object sender, MouseEventArgs e)
    {
        if(movingLamp)FinishLamp();
        if(backdropDrag!=null)
        {
            backdropDrag=null;
            layerGesture=false;
            SettingGesture_Completed(this,EventArgs.Empty);
        }
        ClearFaceDrag();
        if (spaceStroke != null)
            FinishSpaceGesture();
        if (activeBrush != null)
            FinishMaskStroke(commit: true);
        draggingSplit = false;
        panStart = null;
    }

    private async void Comparison_Changed(object sender, RoutedEventArgs e)
    {
        if (QueueList != null && original != null && !settingPreset && !loading && !Busy)
            await RenderPreview();
    }

    // Retain only the current photo's two resolutions, before the final color pass.
    private sealed record PreviewLayer(BloomSettings Settings, ProtectionMask? Mask, RegionMask? Region,
        bool IncludeTone, ushort[] Pixels, ushort[] Basis);
    private PreviewLayer? fullLayer, draftLayer;

    private async Task RenderPreview(bool draft = false, bool immediate = false)
    {
        if (postTab == 4 && (holdingOriginal || CompareEffect.IsChecked != true)) HidePart();
        long sequence=++previewSequence;
        previewRequest?.Cancel();
        UpdateSplit();
        var item = Selected;
        if (item == null || original == null)
            return;
        var settings = GetSettings();
        if(PartParser.Available && (settings.Space.NeedsPeople || settings.StudioActive) && item.Regions?.Parsed!=true && item.State!=BatchState.Completed){
            if(settings.StudioActive)StatusLabel.Text="正在识别人物与光影…";
            bool ready=await EnsureFxPeople(item);
            if(sequence!=previewSequence || Selected!=item)return;
            if(!ready){
                if(Selected==item)StatusLabel.Text=settings.StudioActive?"人物识别失败，请关闭影棚中的「立体受光」或重试。":fxHint.Text;
                return;
            }
            if(draft && !draggingSetting || Busy || loading || original==null)return;
            settings=GetSettings();
        }
        bool showSources = CompareSources.IsChecked == true;
        bool glowOnly = CompareGlow.IsChecked == true;
        var inspection = CurrentInspection;
        bool reportColor = postTab == 5 && !draft;
        var region = item.Regions;
        bool showRegion = ShowRegionMask && region != null;
        var space = selectedDocument?.WorkingSpace ?? RgbSpace.Srgb;
        bool warn = postTab == 5 && space.Native && gamutWarning.IsChecked == true &&
            inspection == Inspection.None && !showSources && !glowOnly && !showRegion;
        var shownArea = showRegion ? OverlayArea : GlowArea.Whole;
        int shownOwner = facePick.IsChecked == true || regionClickMode != 0 ? 0 : item.Part(shownArea).Owner;
        if (item.State == BatchState.Completed || CompareOriginal.IsChecked == true || holdingOriginal ||
            (!showSources && !glowOnly && !warn && !settings.NeedsRender(region) && inspection == Inspection.None && !showRegion))
        {
            RefreshLiveThumbnail(item, settings);
            if (reportColor) UpdateColorHint(scene.NearWhite, item);
            PreviewImage.Source = monitorOriginal ?? original;
            effectPlot = null;
            UpdateHistogram();
            ShowReady(item);
            return;
        }

        var sample = draft ? draftPreview : preview;
        var mask = item.GetProtectionMask();
        var cachedMask = draft ? null : displayedProtection;
        bool sharedView = !showSources && !glowOnly && !showRegion && !warn && inspection == Inspection.None;
        bool shareDisplayThumbnail = sharedView && filmstripTiles.ContainsValue(item);
        if (shareDisplayThumbnail) CancelFilmstripRequest(item);
        else if (!draft) RefreshLiveThumbnail(item, settings);
        var layer = !preferences.CachePreview?null:draft ? draftLayer : fullLayer;
        bool includeTone = inspection == Inspection.None || inspection == Inspection.Clipping;
        var baseSettings = settings with { Color = default,Mix=settings.Mix with {Color=null} };
        var transform = monitor;
        bool dither = preferences.Dither;
        var request = new CancellationTokenSource();
        previewRequest = request;
        if (!draft)
            StatusLabel.Text = "正在更新预览…";
        try
        {
            if (!draft && !immediate)
                await Task.Delay(28, request.Token);
            var current = await Task.Run(() =>
            {
                byte[]? protection = cachedMask ?? MaskRaster.Render(mask, sample.Width, sample.Height, cancellationToken: request.Token);
                bool blockHand = mask?.BlocksEmission == true;
                ushort[] Basis() => layer!=null && layer.Region==region && layer.Mask==mask ? layer.Basis :
                    PhotoEffects.PrepareBase(sample.Pixels,sample.Width,sample.Height,region,space,
                        protection,request.Token);
                ushort[] pixels;
                if (showSources || glowOnly)
                {
                    var basis = Basis();
                    var (destination, emission) = region?.GlowMasks(sample.Width, sample.Height, protection, blockHand, request.Token)
                        ?? (protection, blockHand ? protection : null);
                    pixels = showSources
                        ? Bloom.RenderSources(basis, sample.Width, sample.Height, settings, request.Token, emission, space)
                        : Bloom.Render(basis, sample.Width, sample.Height, settings, request.Token,
                            destination, glowOnly: true, emissionProtection: emission, space: space);
                }
                else if (showRegion) pixels = sample.Pixels;
                else
                {
                    if (layer == null || layer.Settings != baseSettings || layer.Mask != mask ||
                        layer.Region != region || layer.IncludeTone != includeTone)
                    {
                        var basis=Basis();
                        var buffer = PhotoEffects.AdjustBase(basis, sample.Width, sample.Height, baseSettings, protection,
                            blockHand, request.Token, region, includeTone, space);
                        layer = new PreviewLayer(baseSettings, mask, region, includeTone, buffer,basis);
                    }
                    pixels = settings.Color.Apply(layer.Pixels, sample.Width, sample.Height,
                        SectionMix.Level(settings.Mix.Color), protection, region, request.Token, space);
                }
                var plot = !showSources && !glowOnly && showRegion ? null : PlotData.Measure(pixels, sample.Width,
                    sample.Height, space, showSources ? "发光区" : glowOnly ? "光晕" : draft ? "快速" : "效果", request.Token);
                float nearWhite = reportColor && !showSources && !glowOnly && !showRegion
                    ? SceneStats.Measure(pixels, space).NearWhite : float.NaN;
                if (!showSources && !glowOnly && showRegion)
                    pixels = region!.Overlay(space.ForMonitor(pixels, sample.Width, sample.Height, transform, request.Token),
                        sample.Width, sample.Height, request.Token, shownArea, shownOwner);
                else if (!showSources && !glowOnly && inspection != Inspection.None)
                {
                    if (inspection != Inspection.Clipping)
                        pixels = space.ForDisplay(pixels, sample.Width, sample.Height, token: request.Token);
                    pixels = PhotoEffects.Inspect(pixels, sample.Width, sample.Height, inspection,
                        settings.Portrait.Radius, protection, request.Token);
                    pixels = RgbSpace.Srgb.ForMonitor(pixels, sample.Width, sample.Height, transform, request.Token);
                }
                else pixels = space.ForMonitor(pixels, sample.Width, sample.Height, transform, request.Token, warn);
                var display = MakeBitmap(pixels, sample.Width, sample.Height, dither);
                return (Display: display, Thumbnail: shareDisplayThumbnail ? DownsampleDisplay(display) : null, nearWhite, plot);
            }, request.Token);
            if (!request.IsCancellationRequested && !loading && !Busy && Selected == item && !holdingOriginal && (!draft || draggingSetting))
            {
                if(!preferences.CachePreview) fullLayer=draftLayer=null;
                else if (draft) draftLayer = layer;
                else fullLayer = layer;
                PreviewImage.Source = current.Display;
                effectPlot = current.plot;
                UpdateHistogram();
                if (reportColor) UpdateColorHint(current.nearWhite, item);
                if (current.Thumbnail != null && filmstripTiles.ContainsValue(item))
                {
                    CancelFilmstripRequest(item);
                    liveThumbnail = (item, settings, mask, region);
                    item.Thumbnail = current.Thumbnail;
                }
                if (!draft)
                    ShowReady(item);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
                StatusLabel.Text = $"无法生成预览。{ex.Message}";
        }
        finally
        {
            if (previewRequest == request)
                previewRequest = null;
            request.Dispose();
        }
    }

    private void ShowReady(BatchItem item)
    {
        StatusLabel.Text = item.State switch
        {
            BatchState.Failed => $"处理失败。{item.Error}",
            BatchState.Completed => $"已完成 · {Path.GetFileName(item.OutputPath)}",
            _ => selectedDocument?.CompatibilityNote ?? (item.IsRoundTrip ? "应用后会更新 Capture One 交过来的 TIFF。按 Enter 写回。" : "导出副本。按住空格查看原图。")
        };
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = GetDropEffect(e);
        e.Handled = true;
        PreviewFrame.BorderBrush = e.Effects == DragDropEffects.None ? IdleBorder : DropBorder;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => PreviewFrame.BorderBrush = IdleBorder;

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        e.Effects = GetDropEffect(e);
        e.Handled = true;
        PreviewFrame.BorderBrush = IdleBorder;
        if (e.Effects == DragDropEffects.None)
            return;

        try
        {
            var batch = ImageDrop.ReadBatch(e.Data);
            if (postTab == 6 && referenceDrop.IsVisible && batch.Files.Count > 0 &&
                new Rect(referenceDrop.RenderSize).Contains(e.GetPosition(referenceDrop)))
            {
                try { await ReadReference(batch.Files[0].Path); }
                finally
                {
                    foreach (var file in batch.Files)
                        if (file.IsTemporary) FileSafety.DeleteTemporary(file.Path);
                }
                return;
            }
            AddImages(batch.Files, roundTrip: false, batch.SkippedCount);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = ex.Message;
            if (queue.Count == 0)
                ShowPlaceholder("这次拖入失败", ex.Message);
        }
    }

    private DragDropEffects GetDropEffect(DragEventArgs e)
    {
        if (!ImageDrop.HasImages(e.Data))
            return DragDropEffects.None;
        if ((e.AllowedEffects & DragDropEffects.Copy) != 0)
            return DragDropEffects.Copy;
        return e.AllowedEffects & DragDropEffects.Link;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (nativeJob != null)
            return;
        var picker = new OpenFileDialog
        {
            Title = "添加照片",
            Filter = "支持的图片|*.tif;*.tiff;*.jpg;*.jpeg;*.jpe;*.png;*.webp;*.bmp;*.psd;*.psb;*.heic;*.heif;*.avif;*.jxl;*.gif",
            CheckFileExists = true,
            Multiselect = true
        };
        if (picker.ShowDialog(this) == true)
            AddImages(picker.FileNames.Select(path => new DroppedImage(path, false)), roundTrip: false);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null || loading || Busy || !NeedsProcessing(item) || !item.IsRoundTrip || selectedDocument?.CanApplyInPlace != true)
            return;

        await RunQueue([item], closeOnSuccess: queue.Count == 1);
    }

    private async void Batch_Click(object sender, RoutedEventArgs e) => await ProcessChecked(writeBack: false);

    private async void BatchWrite_Click(object sender, RoutedEventArgs e) => await ProcessChecked(writeBack: true);

    private async Task ProcessChecked(bool writeBack)
    {
        if (Busy || loading)
            return;
        var items = queue.Where(item => item.IsRoundTrip == writeBack && InBatch(item)).ToArray();
        if (items.Length == 0)
            return;
        if (writeBack)
            await RunQueue(items);
        else
            await ShowExport(items, batch: true);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (Busy || loading || Selected is not { } current || original == null)
            return;
        var pending = queue.Where(InBatch).ToArray();
        if (pending.Length > 1)
        {
            var menu = new ContextMenu { PlacementTarget = ExportButton };
            var one = new MenuItem { Header = "导出当前…" };
            one.Click += async (_, _) => await ShowExport([current], batch: false);
            var all = new MenuItem { Header = $"导出勾选的 {pending.Length} 张副本…" };
            all.Click += async (_, _) => await ShowExport(pending, batch: true);
            menu.Items.Add(one);
            menu.Items.Add(all);
            menu.IsOpen = true;
        }
        else
        {
            await ShowExport([current], batch: false);
        }
    }

    private async Task ShowExport(BatchItem[] items, bool batch)
    {
        if (Busy || loading || items.Length == 0)
            return;
        var first = items[0];
        string folder = outputFolder ?? (first.IsTemporary ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            : Path.GetDirectoryName(first.OutputPath ?? first.InputPath)!);
        string name = batch ? "_辉光" : Path.GetFileNameWithoutExtension(first.FileName) + "_辉光";
        var dialog = new ExportDialog(folder, name, batch) { Owner = this };
        bool accepted;
        exportDialogOpen = true;
        try { accepted = dialog.ShowDialog() == true; }
        finally { exportDialogOpen = false; }
        if (!accepted || dialog.Options is not { } options)
            return;
        if (Busy || loading) return;
        outputFolder = options.Folder;
        if (!batch && first.State == BatchState.Completed && first.OutputPath is { } completedFile)
        {
            var result = new BatchItem(completedFile, roundTrip: false);
            await RunQueue([result], options: options, chosenSettings: default(BloomSettings));
        }
        else
        {
            await RunQueue(items, options: options, batchNames: batch);
        }
    }

    private void Connection_Click(object sender, RoutedEventArgs e)
    {
        if (nativeJob != null)
            return;
        var dialog = new ConnectionDialog(connection, GetSettings().WithoutPosition()) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Settings is { } updated)
        {
            connection = updated;
            ConfigureWatcher();
            StatusLabel.Text = updated.AutoProcess ? "Capture One 自动导出已开启。" : "Capture One 快捷送图已就绪。";
        }
    }

    private void ConfigureWatcher()
    {
        inboxWatcher?.Dispose();
        inboxWatcher = null;
        watchTimer.Stop();
        watchCandidates.Clear();
        if (!connection.AutoProcess || connection.InboxFolder == null)
            return;
        try
        {
            var watcher = new FileSystemWatcher(connection.InboxFolder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false
            };
            inboxWatcher = watcher;
            watcher.Created += WatchArrival;
            watcher.Changed += WatchArrival;
            watcher.Renamed += WatchArrival;
            watcher.Error += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (watcher == inboxWatcher)
                    StatusLabel.Text = "收图监视暂时中断。可从 Capture One 配方的「打开方式」直接发送，或重新打开接入设置。";
            });
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            StatusLabel.Text = $"无法监视收图文件夹。{ex.Message}";
        }
    }

    private void WatchArrival(object sender, FileSystemEventArgs e)
    {
        if (!TiffDocument.IsTiffPath(e.FullPath))
            return;
        Dispatcher.BeginInvoke(() =>
        {
            if (sender != inboxWatcher)
                return;
            watchCandidates[e.FullPath] = DateTime.UtcNow;
            watchTimer.Start();
        }, DispatcherPriority.Background);
    }

    private void WatchTimer_Tick(object? sender, EventArgs e)
    {
        if (SettingsBusy || settingsOpen)
            return;
        var now = DateTime.UtcNow;
        var ready = new List<string>();
        foreach (var (path, last) in watchCandidates.ToArray())
        {
            if (now - last < TimeSpan.FromMilliseconds(700))
                continue;
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (file.Length == 0 && now - last < TimeSpan.FromSeconds(30))
                    continue;
                ready.Add(path);
            }
            catch (IOException) when (File.Exists(path) && now - last < TimeSpan.FromSeconds(30)) { continue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            watchCandidates.Remove(path);
        }
        if (watchCandidates.Count == 0)
            watchTimer.Stop();
        var filtered = ready.Where(connection.ShouldAutomaticallyProcess).ToArray();
        if (filtered.Length > 0)
            ReceiveCaptureOneFiles(filtered);
    }

    private async void AutoTimer_Tick(object? sender, EventArgs e)
    {
        if (SettingsBusy || settingsOpen || exportDialogOpen)
            return;
        autoTimer.Stop();
        if (!connection.AutoProcess || connection.OutputFolder == null)
            return;
        var items = queue.Where(item => automaticItems.Contains(item) && item.IsIncluded && item.State == BatchState.Pending).ToArray();
        if (items.Length == 0)
            return;
        automaticItems.ExceptWith(items);
        var options = new ExportOptions(connection.OutputFolder, "_辉光", ExportFormat.Tiff, 90, true, 0, true, true);
        await RunQueue(items, options: options, batchNames: true, chosenSettings: connection.AutoSettings.WithoutPosition());
    }

    private async Task RunQueue(BatchItem[] items, bool closeOnSuccess = false,
        ExportOptions? options = null, bool batchNames = false, BloomSettings? chosenSettings = null)
    {
        if (batchStop != null) return;
        var settings = chosenSettings ?? GetSettings();
        previewRequest?.Cancel();
        using var stop = new CancellationTokenSource();
        batchStop = stop;
        BatchProgress.Maximum = Math.Max(1, items.Length);
        BatchProgress.Value = 0;
        BatchProgress.Visibility = Visibility.Visible;
        UpdateControls();
        int completed = 0;
        int failed = 0;
        try
        {
            if(!await SaveRecovery(items) && items.Any(i=>i.IsRoundTrip) && options==null)
            {
                StatusLabel.Text="无法保存恢复文件，已暂停写回。请检查磁盘空间或在设置中关闭工程恢复。";
                return;
            }
            foreach (var item in items)
            {
                if (stop.IsCancellationRequested)
                    break;
                if (item.State == BatchState.Failed)
                    item.Retry();
                StatusLabel.Text = $"处理第 {completed + failed + 1} / {items.Length} 张 · {item.FileName}";
                var itemSettings = chosenSettings ?? (item.HasLocalEdits && item.Adjustments is { } own ? own.Current :
                    item == Selected ? settings : settings.WithoutPosition());
                if (await BatchQueue.ProcessItemAsync(item, itemSettings, stop.Token, options, batchNames))
                {
                    if (item.State == BatchState.Completed)
                    {
                        completed++;
                        lastSeries.Remove(item);
                    }
                    else if (item.State == BatchState.Failed)
                        failed++;
                }
                BatchProgress.Value = completed + failed;
            }
        }
        finally
        {
            if (ReferenceEquals(batchStop, stop)) batchStop = null;
            BatchProgress.Visibility = Visibility.Collapsed;
            UpdateControls();
        }

        if ((closeOnSuccess && completed == 1 && queue.Count == 1) ||
            (nativeJob != null && completed > 0 && queue.All(item => item.State == BatchState.Completed)))
        {
            Close();
            return;
        }
        if (Selected?.State == BatchState.Completed)
            await LoadPreview(Selected);

        int remaining = items.Length - completed - failed;
        if (items.Length == 1 && failed == 1)
            StatusLabel.Text = $"处理失败。{items[0].Error}";
        else if (items.Length == 1 && completed == 1)
            StatusLabel.Text = $"已保存 {Path.GetFileName(items[0].OutputPath)}";
        else
            StatusLabel.Text = $"本次完成 {completed} 张，失败 {failed} 张，剩余 {remaining} 张。";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        batchStop?.Cancel();
        StopButton.IsEnabled = false;
        StatusLabel.Text = analyzingSeries ? "正在取消分析…" : "当前文件处理完后停止，剩余图片保留在队列中。";
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Busy || loading || Selected is not { } item)
            return;

        if(aiJobs.Any(t=>t.Item==item)){
            if(MessageBox.Show(this,"移出这张照片会一并取消其后台任务并清空未领取的候选，继续吗？","移出照片",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            foreach(var t in aiJobs.Where(t=>t.Item==item).ToArray()){ForgetTicket(t);}
            RefreshJobs();
        }
        int index = QueueList.SelectedIndex;
        queue.Remove(item);
        lastSeries.Remove(item);
        item.PropertyChanged -= QueueItem_Changed;
        inputPaths.Remove(item.InputPath);
        automaticItems.Remove(item);
        DeleteTemporary(item.InputPath, item.IsTemporary);
        if (queue.Count > 0)
            QueueList.SelectedIndex = Math.Min(index, queue.Count - 1);
        UpdateControls();
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.OutputPath is not { } result)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(Path.GetDirectoryName(result)!) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            StatusLabel.Text = $"无法打开结果目录。{ex.Message}";
        }
    }

    private void Pin_Changed(object sender, RoutedEventArgs e) => Topmost = (sender as CheckBox)?.IsChecked == true;
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void WatchNativeCancellation(object? sender, EventArgs e)
    {
        if (nativeJob?.IsCancelled != true)
            return;
        if (Busy)
            batchStop?.Cancel();
        else if (!loading)
            Close();
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if(e.Key==Key.OemComma && Keyboard.Modifiers==ModifierKeys.Control)
        {
            e.Handled=true;
            if(!e.IsRepeat) StudioSettings_Click(this,e);
            return;
        }
        if(postTab==6 && e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control)
        {
            e.Handled=true;
            if(!e.IsRepeat && EditingScene!=null && sceneRun.IsVisible && sceneRun.IsEnabled)
                await GenerateScene(false);
            return;
        }
        if(e.Key==Key.F1 && Keyboard.Modifiers==ModifierKeys.None && !draggingSetting && activeBrush==null){
            e.Handled=true;if(!e.IsRepeat)KeyGuide();return;
        }
        if(Keyboard.Modifiers is ModifierKeys.Control or ModifierKeys.Alt or (ModifierKeys.Control|ModifierKeys.Shift)){
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            var chord=(Keyboard.Modifiers==ModifierKeys.Alt?"Alt+":Keyboard.Modifiers==ModifierKeys.Control?"Ctrl+":"Ctrl+Shift+")+ShortcutKey(key);
            if(chord=="Ctrl+Shift++" && !KeyMap(preferences).Contains(chord))chord="Ctrl++";
            int command=Array.IndexOf(KeyMap(preferences),chord);
            if(command>=0 && (command is 6 or 7 or 8 || Keyboard.FocusedElement is not TextBox && e.OriginalSource is not TextBox)){
                e.Handled=true;
                if(!e.IsRepeat || command is 15 or 16)await DispatchShortcut(command,e);
                return;
            }
            if(e.Key is Key.Z or Key.Y && Keyboard.Modifiers==ModifierKeys.Control)return;
        }
        if (e.Key == Key.Escape && (movingLamp||lampPick.IsChecked==true)){FinishLamp(true);lampPick.IsChecked=false;e.Handled=true;return;}
        if (e.Key == Key.Escape && compositeJob != null)
        {
            compositeJob.Cancel();
            e.Handled = true;
            return;
        }
        if (!fixing && e.Key == Key.Escape && postTab == 4 && facePick.IsChecked != true && autoParts.IsChecked == true)
        {
            autoParts.IsChecked = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && facePick.IsChecked == true)
        {
            facePick.IsChecked = false;
            e.Handled = true;
            return;
        }
        if (Busy || e.OriginalSource is TextBox || Keyboard.FocusedElement is TextBox)
            return;
        if(reviewingHero!=null && fixing && activeBrush==null && e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None)
        {
            e.Handled=true;
            if(!e.IsRepeat) await ConfirmHero();
            return;
        }
        if (HandleMaskKey(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        if (e.Key is Key.PageUp or Key.PageDown && e.OriginalSource is not Slider && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat)
                e.Handled = MoveQueueSelection(e.Key == Key.PageUp ? -1 : 1);
            return;
        }
        if (loading)
            return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if(preferences.EscapeClose) Close();
        }
        else if (e.Key == Key.Space && e.OriginalSource is not ButtonBase && original != null && Selected?.State != BatchState.Completed)
        {
            e.Handled = true;
            if (!holdingOriginal)
            {
                holdingOriginal = true;
                previewRequest?.Cancel();
                PreviewImage.Source = monitorOriginal ?? original;
                UpdateHistogram();
                UpdateSplit();
            }
        }
        else if (e.Key == Key.Enter && e.OriginalSource is not ButtonBase && !e.IsRepeat &&
            !IsEditingControl(e.OriginalSource) && !IsEditingControl(Keyboard.FocusedElement))
        {
            e.Handled = TryWriteFromKeyboard(sender, e);
        }
    }

    // Enter still writes back from the photo surface or a neutral window background,
    // but must not fire while the user is confirming a slider, drop-down or list item.
    private bool IsEditingControl(object? source)
    {
        for (DependencyObject? d = source as DependencyObject; d != null;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, PreviewCanvas) || ReferenceEquals(d, ImageViewport)) return false;
            if (d is System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.Primitives.Selector
                or ListBoxItem or ListViewItem or TreeViewItem or TabItem or Slider or ScrollBar or Thumb
                or ScrollViewer or MenuItem) return true;
            if (ReferenceEquals(d, this)) break;
        }
        return false;
    }

    private bool TryWriteFromKeyboard(object sender, RoutedEventArgs e)
    {
        bool batch = queue.Count > 1;
        var button = batch ? WriteBatchButton : ApplyButton;
        if (!button.IsEnabled || button.Visibility != Visibility.Visible)
            return false;
        if (batch)
            BatchWrite_Click(sender, e);
        else
            Apply_Click(sender, e);
        return true;
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && holdingOriginal)
        {
            e.Handled = true;
            ReleaseOriginal();
        }
    }

    private async void ReleaseOriginal()
    {
        if (!holdingOriginal)
            return;
        holdingOriginal = false;
        if (!loading && !Busy)
            await RenderPreview();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if(!e.Cancel && (recoveringJobs || writingJobs>0)){
            e.Cancel=true;
            if(!waitJobs)_=CloseWhenSaved();
            return;
        }
        if(!e.Cancel && !recoveryDone && aiJobs.Any(t=>t.Dirty) &&
            MessageBox.Show(this,"部分 AI 任务保存失败，退出可能丢失结果。仍要关闭吗？","AI 任务",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
        e.Cancel |= Busy || loading || closingWithRecovery;
        if(!e.Cancel && preferences.AskExit && !recoveryDone && nativeJob==null && queue.Any(HasDraft) &&
            MessageBox.Show(this,"仍有正在编辑的照片，确定退出工作台？","关闭工作台",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)
            e.Cancel=true;
        if(!e.Cancel && !recoveryDone && (recoveryGate.CurrentCount==0 || preferences.AutoRecover && queue.Any(HasDraft)))
        {
            e.Cancel=true;
            _=FinishRecovery();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        CancelComposite();
        regionRequest?.Cancel();
        StopParts();
        foreach(var j in aiJobs.ToArray()){j.Stop.Cancel();j.Lease.Dispose();}
        CloseFilmstrip();
        nativeCancelTimer?.Stop();
        if (nativeJob != null)
        {
            var completed = queue.Where(item => item.State == BatchState.Completed && item.IsRoundTrip &&
                BatchQueue.PathComparer.Equals(item.InputPath, item.OutputPath)).Select(item => item.InputPath);
            try { nativeJob.Submit(completed); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                GlowLog.Write("native.submit.failed", error: ex);
                StatusLabel.Text = "回传结果文件写入失败，请在 Capture One 检查是否收到成品。" + ex.Message;
            }
        }
        recoveryTimer.Stop();
        autoTimer.Stop();
        watchTimer.Stop();
        gestureTimer.Stop();
        inboxWatcher?.Dispose();
        inboxWatcher = null;
        previewRequest?.Cancel();
        foreach (var item in queue)
            DeleteTemporary(item.InputPath, item.IsTemporary);
        SaveLastTool();
        StopQuickPreviews();
        base.OnClosed(e);
    }

    private static void DeleteTemporary(string path, bool isTemporary)
    {
        if (isTemporary)
            FileSafety.DeleteTemporary(path);
    }

    internal static BitmapSource MakeBitmap(ushort[] rgb, int width, int height, bool dither = false)
    {
        var displayPixels = new byte[rgb.Length];
        // Use the same offset on all three channels so neutral gradients stay neutral.
        ReadOnlySpan<byte> bayer = [8,136,40,168,200,72,232,104,56,184,24,152,248,120,216,88];
        for (int y = 0, i = 0; y < height; y++)
        for (int x = 0; x < width; x++, i += 3)
        {
            int offset = dither ? bayer[((y & 3) << 2) + (x & 3)] : 128;
            displayPixels[i] = (byte)((rgb[i] + offset) / 257);
            displayPixels[i+1] = (byte)((rgb[i+1] + offset) / 257);
            displayPixels[i+2] = (byte)((rgb[i+2] + offset) / 257);
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, displayPixels, checked(width * 3));
        bitmap.Freeze();
        return bitmap;
    }
}
