using System.IO;
using System.Text.Json;

namespace CaptureOneGlow;

internal sealed record StudioSettings
{
    internal static readonly string FileName=Path.Combine(PresetLibrary.Home,"studio-settings.json");
    public string MonitorProfile { get; init; }="";
    public bool FitGamut { get; init; }=true;
    public bool Dither { get; init; }=true;
    public bool PixelEdges { get; init; }
    public int Backdrop { get; init; }
    public int Draft { get; init; }=1;
    public int Histogram { get; init; }
    public int PlotScale { get; init; }=1;
    public bool OriginalPlot { get; init; }
    public int Resolution { get; init; }=6;
    public bool MultiSize {get;init;}
    public int PreviewPercent {get;init;}=50;
    public bool DynamicPreview {get;init;}=true;
    public int Engine {get;init;}
    public int CustomEdge {get;init;}=3072;
    public int FluxSteps {get;init;}=50;
    public int FluxCfg {get;init;}=40;
    public int QwenSteps {get;init;}=25;
    public bool Auto4K {get;init;}
    public bool FaceSafe {get;init;}=true;
    public int Sharpen {get;init;}=10;
    public bool ReviewAi {get;init;}=true;
    public bool LowMemory {get;init;}=true;
    public int Threads {get;init;}=4;
    public int Context {get;init;}=25;
    public string ComfyHome {get;init;}="";
    public string RecoveryHome {get;init;}="";
    public int Interval {get;init;}=30;
    public int RecoveryGB {get;init;}=12;
    public int ExportKind {get;init;}
    public int Quality {get;init;}=95;
    public bool Deep {get;init;}=true;
    public bool Embed {get;init;}=true;
    public string Output {get;init;}="";
    public int BrushHard {get;init;}=60;
    public int BrushOpacity {get;init;}=100;
    public int Overlay {get;init;}
    public int ZoomUI {get;init;}=100;
    public int StartupPage {get;init;}
    public int PanelWidth {get;init;}=310;
    public int RailWidth {get;init;}=200;
    public bool Maximize {get;init;}
    public bool AskExit {get;init;}
    public bool EscapeClose {get;init;}
    public bool ClipAlert {get;init;}=true;
    public int Feather {get;init;}
    public int Grow {get;init;}
    public bool CachePreview {get;init;}=true;
    public int MemoryGB {get;init;}=8;
    public bool RestorePost {get;init;}
    public bool Proof {get;init;}
    public bool Gamut {get;init;}
    public int UiFont {get;init;}=13;
    public int PromptLanguage {get;init;}
    public string[]? Shortcuts {get;init;}
    public bool Motion {get;init;}=true;
    public string Scratch {get;init;}="";
    
    internal int Edge(TiffDocument doc)
    {
        double budget=Math.Sqrt(MemoryGB*1073741824d/(128d*doc.Width*doc.Height));
        return Math.Max(1,(int)Math.Round(Math.Max(doc.Width,doc.Height)*Math.Min(budget,PreviewPercent/100d)));
    }
    public bool HasUhdOption { get; init; }
    public bool AutoRecover { get; init; }=true;
    public bool ProtectTexture { get; init; }=true;
    public bool Fast { get; init; }
    public int UpscaleModel { get; init; }
    public int UpscaleScale { get; init; }=3;
    public bool LockColor { get; init; }=true;
    public bool RememberPrompts { get; init; }
    internal int DraftEdge => !DynamicPreview ? int.MaxValue : Draft switch {0=>600,2=>1200,_=>880};

    internal static StudioSettings Load()
    {
        try
        {
            if(!File.Exists(FileName)) return new();
            var s=JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(FileName)) ?? new();
            return Normalize(s);
        }
        catch(Exception e) when(e is JsonException or IOException or UnauthorizedAccessException)
        { GlowLog.Write("settings.load",error:e); return new(); }
    }
    internal static StudioSettings Normalize(StudioSettings s) => s with {
                MonitorProfile=s.MonitorProfile??"",Backdrop=Math.Clamp(s.Backdrop,0,3),Draft=Math.Clamp(s.Draft,0,2),
                Histogram=Math.Clamp(s.Histogram,0,4),PlotScale=Math.Clamp(s.PlotScale,0,2),
                HasUhdOption=true,MultiSize=true,Resolution=s.MultiSize?Math.Clamp(s.Resolution,0,8):6,UpscaleModel=Math.Clamp(s.UpscaleModel,0,2),
                UpscaleScale=Math.Clamp(s.UpscaleScale,0,5),Engine=Math.Clamp(s.Engine,0,2),
                PreviewPercent=Math.Clamp(s.PreviewPercent,10,100),CustomEdge=Math.Clamp(s.CustomEdge,512,4096),
                FluxSteps=Math.Clamp(s.FluxSteps,10,80),FluxCfg=Math.Clamp(s.FluxCfg,10,80),QwenSteps=Math.Clamp(s.QwenSteps,10,60),
                Interval=Math.Clamp(s.Interval,10,300),RecoveryGB=Math.Clamp(s.RecoveryGB,1,200),Threads=Math.Clamp(s.Threads,1,32),
                ExportKind=Math.Clamp(s.ExportKind,0,3),Overlay=Math.Clamp(s.Overlay,0,2),MemoryGB=Math.Clamp(s.MemoryGB,2,64),
                StartupPage=Math.Clamp(s.StartupPage,0,8),Context=Math.Clamp(s.Context,5,80),ZoomUI=Math.Clamp(s.ZoomUI,80,140),PanelWidth=Math.Clamp(s.PanelWidth,310,490),
                RailWidth=Math.Clamp(s.RailWidth,160,300),Sharpen=Math.Clamp(s.Sharpen,0,100),Quality=Math.Clamp(s.Quality,1,100),
                BrushHard=Math.Clamp(s.BrushHard,0,100),BrushOpacity=Math.Clamp(s.BrushOpacity,1,100),
                Feather=Math.Clamp(s.Feather,0,20),Grow=Math.Clamp(s.Grow,-20,20),
                Scratch=s.Scratch??"",UiFont=Math.Clamp(s.UiFont,11,18),PromptLanguage=Math.Clamp(s.PromptLanguage,0,2),Output=s.Output??"",ComfyHome=s.ComfyHome??"",RecoveryHome=s.RecoveryHome??""
            };

    internal DisplayTransform Resolve()
    {
        var space=RgbSpace.Srgb;
        if(!string.IsNullOrWhiteSpace(MonitorProfile))
        {
            var file=new FileInfo(MonitorProfile);
            if(!file.Exists || file.Length>16*1024*1024 || file.Length<132)
                throw new InvalidDataException("找不到显示器 ICC 或文件大小不合适。请重新选择。");
            var data=File.ReadAllBytes(file.FullName);
            if(!data.AsSpan(12,4).SequenceEqual("mntr"u8))
                throw new InvalidDataException("请选择显示器配置文件，不要使用打印机或相机配置。");
            space=RgbSpace.FromIcc(data) ?? throw new InvalidDataException("仅支持 RGB 矩阵和曲线型显示器 ICC。请改用 sRGB 或选择其他文件。");
        }
        return new(space,FitGamut,Proof);
    }

    internal void Save()
    {
        Directory.CreateDirectory(PresetLibrary.Home);
        string temp=FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
            File.Move(temp,FileName,true);
        }
        finally { FileSafety.DeleteTemporary(temp); }
    }
}
