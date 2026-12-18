using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CaptureOneGlow;

public partial class MainWindow
{
    private sealed record PlotData(ushort[] Pixels, int Width, int Height, int[][] Bins, int[] Clipping, string Label)
    {
        internal int Count => Width * Height;

        internal static PlotData Measure(ushort[] data, int w, int h, RgbSpace space, string label, CancellationToken token = default)
        {
            int[][] bins = [new int[256], new int[256], new int[256], new int[256]];
            int[] ends = new int[5];
            for (int i = 0; i < data.Length; i += 3)
            {
                if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
                int r = data[i], g = data[i+1], b = data[i+2];
                bins[1][r >> 8]++;
                bins[2][g >> 8]++;
                bins[3][b >> 8]++;
                int level = space.Native ? (int)space.Brightness(data, i) :
                    Bloom.Encode(space.Luminance(Bloom.Decode(data[i]), Bloom.Decode(data[i+1]), Bloom.Decode(data[i+2])));
                bins[0][Math.Clamp(level, 0, 65535) >> 8]++;
                if ((r | g | b) == 0) ends[0]++;
                if (r == 65535) ends[1]++;
                if (g == 65535) ends[2]++;
                if (b == 65535) ends[3]++;
                if (r == 65535 || g == 65535 || b == 65535) ends[4]++;
            }
            return new(data, w, h, bins, ends, label);
        }
    }

    private PlotData? inputPlot, effectPlot;
    private PlotData? CurrentPlot => HistogramSource.IsChecked == true || holdingOriginal || CompareOriginal.IsChecked == true
        ? inputPlot : effectPlot ?? inputPlot;

    private void PlotMode_Changed(object sender, RoutedEventArgs e) => UpdateHistogram();

    private void UpdateHistogram()
    {
        if (PlotInfo == null || CurrentPlot is not { } plot) return;
        int mode = Math.Max(0, HistogramMode.SelectedIndex);
        PlotLabel.Text = plot.Label + "直方图";
        double Scale(int value) => preferences.PlotScale switch
        {
            0 => value,
            2 => Math.Log(1d + value),
            _ => Math.Sqrt(value)
        };
        var bins = plot.Bins;
        double peak = Scale(Math.Max(1, mode == 0 ? Math.Max(bins[1].Max(), Math.Max(bins[2].Max(), bins[3].Max()))
            : bins[mode - 1].Max()));
        Geometry? Draw(int channel)
        {
            if (mode == 0 ? channel == 0 : mode != channel + 1) return null;
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(new Point(0, 50), true, true);
                for (int i = 0; i < 256; i++)
                    path.LineTo(new Point(i + .5, 50 - 49 * Scale(bins[channel][i]) / peak), true, false);
                path.LineTo(new Point(256, 50), true, false);
            }
            geometry.Freeze();
            return geometry;
        }
        HistogramPath.Data = Draw(0);
        PlotRed.Data = Draw(1);
        PlotGreen.Data = Draw(2);
        PlotBlue.Data = Draw(3);
        UpdateThresholdLine();
        ResetPlotText();
        string End(int channel) => $"{(double)plot.Clipping[channel]/plot.Count:0.000%}";
        PlotInfo.ToolTip = $"预览采样 {plot.Width} × {plot.Height}，显示变换前统计。\n全黑 {End(0)}，任一通道到顶 {End(4)}。\n红 {End(1)}   绿 {End(2)}   蓝 {End(3)}\n移动到照片上可查看工作空间 RGB。";
    }

    private void UpdateThresholdLine()
    {
        if (ThresholdLine == null || ThresholdSlider == null) return;
        ThresholdLine.X1 = ThresholdLine.X2 = Math.Clamp(ThresholdSlider.Value * 2.56, .6, 255.4);
        ThresholdLine.Visibility = postTab == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResetPlotText()
    {
        if(!preferences.ClipAlert){PlotInfo.Text="移动到图表查看色阶";return;}
        if (CurrentPlot is not { } p) return;
        int channel = HistogramMode.SelectedIndex - 1;
        string end = channel is >=1 and <=3 ? $"{PlotModes[channel+1]}到顶 {(double)p.Clipping[channel]/p.Count:0.00%}"
            : $"亮端 {(double)p.Clipping[4]/p.Count:0.00%}";
        PlotInfo.Text = $"全黑 {(double)p.Clipping[0]/p.Count:0.00%}    ·    {end}";
    }

    private void Plot_MouseMove(object sender, MouseEventArgs e)
    {
        if (CurrentPlot is not { } plot) return;
        int v = Math.Clamp((int)e.GetPosition(PlotPointer.Parent as IInputElement).X, 0, 255);
        PlotPointer.X1 = PlotPointer.X2 = v + .5;
        PlotPointer.Visibility = Visibility.Visible;
        string P(int channel) => $"{(double)plot.Bins[channel][v]/plot.Count:0.00%}";
        PlotInfo.Text = HistogramMode.SelectedIndex <= 0
            ? $"{v}    R {P(1)}   G {P(2)}   B {P(3)}"
            : $"色阶 {v}    ·    {P(HistogramMode.SelectedIndex-1)}    ·    阈值 {v*100.0/255:0}%";
    }

    private void Plot_MouseLeave(object sender, MouseEventArgs e)
    {
        PlotPointer.Visibility = Visibility.Collapsed;
        ResetPlotText();
    }

    private void Plot_Click(object sender, MouseButtonEventArgs e)
    {
        if (postTab != 0 || !Adjustments.IsEnabled || Busy || loading || original == null) return;
        ThresholdSlider.Value = Math.Round(Math.Clamp(e.GetPosition(PlotPointer.Parent as IInputElement).X/255, 0, 1)*100);
        e.Handled = true;
    }

    private void SampleAt(Point point)
    {
        double w = PreviewCanvas.ActualWidth, h = PreviewCanvas.ActualHeight;
        if (point.X < 0 || point.Y < 0 || point.X >= w || point.Y >= h) { ResetPlotText(); return; }
        bool input = holdingOriginal || CompareOriginal.IsChecked == true ||
            (CompareSplit.IsChecked == true && point.X < w * SplitSlider.Value);
        var p = input ? inputPlot : effectPlot ?? inputPlot;
        if (p == null) return;
        int x = Math.Min(p.Width-1, (int)(point.X*p.Width/w)), y = Math.Min(p.Height-1, (int)(point.Y*p.Height/h));
        int i = (y*p.Width+x)*3;
        bool high = selectedDocument?.BitDepth > 8;
        int Value(int c) => high ? p.Pixels[i+c] : (p.Pixels[i+c]+128)/257;
        PlotInfo.Text = $"{p.Label} {(high ? 16 : 8)} 位    R {Value(0)}    G {Value(1)}    B {Value(2)}";
    }

    private void Photo_MouseLeave(object sender, MouseEventArgs e) => ResetPlotText();

    private void OneToOne_Click(object sender, RoutedEventArgs e)
    {
        if (original == null) return;
        double fit = Math.Min(ImageViewport.ActualWidth/preview.Width, ImageViewport.ActualHeight/preview.Height);
        if (fit > 0) SetZoom(1 / (fit*(preferences.ZoomUI/100d)*VisualTreeHelper.GetDpi(PreviewCanvas).DpiScaleX), pixelView: true);
    }
}
