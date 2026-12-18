using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CaptureOneGlow;

public sealed class GlideSlider : Slider
{
    private const double FineScale = 0.2;
    private const double ThumbGrabPadding = 8;
    private FrameworkElement? rail;
    private double rawValue;
    private double lastPosition;
    private double pressPosition;
    private double dragUnitsPerPixel;
    private bool tracking;
    private bool previousPressOnThumb;

    internal event EventHandler? GestureStarted;
    internal event EventHandler? GestureCompleted;
    internal double? DefaultValue { get; set; }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        rail = GetTemplateChild("PART_Track") as FrameworkElement;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var surface = rail ?? this;
        double length = AxisLength(surface);
        double thumb = rail is Track { Thumb: { } handle } ? AxisLength(handle) : 0;
        if (!IsEnabled || length - thumb <= 1 || Maximum <= Minimum)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            return;
        }

        Focus();
        double position = AxisPosition(e.GetPosition(surface));
        if (TryResetOnPress(e.ClickCount, position, length, thumb))
        {
            e.Handled = true;
            return;
        }

        if (!CaptureMouse())
        {
            base.OnPreviewMouseLeftButtonDown(e);
            return;
        }

        e.Handled = true;
        BeginGesture(position, length, thumb, FineAdjustment);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (!tracking)
        {
            base.OnPreviewMouseMove(e);
            return;
        }

        if (e.LeftButton == MouseButtonState.Released)
        {
            ReleaseMouseCapture();
            return;
        }

        ContinueGesture(AxisPosition(e.GetPosition(rail ?? this)), FineAdjustment);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!tracking)
        {
            base.OnPreviewMouseLeftButtonUp(e);
            return;
        }

        ContinueGesture(AxisPosition(e.GetPosition(rail ?? this)), FineAdjustment);
        EndGesture();
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        EndGesture();
        base.OnLostMouseCapture(e);
    }

    internal bool TryResetOnPress(int clickCount, double position, double length, double thumbLength)
    {
        double start = IsDirectionReversed ? Maximum : Minimum;
        double center = ThumbCenter(start, length, thumbLength);
        bool onThumb = Math.Abs(position - center) <= thumbLength / 2 + ThumbGrabPadding;
        bool reset = clickCount == 2 && previousPressOnThumb && onThumb && DefaultValue.HasValue;
        previousPressOnThumb = onThumb && !reset;
        if (reset)
            ResetToDefault();
        return reset;
    }

    internal void ResetToDefault()
    {
        if (DefaultValue is double baseline)
            UpdateValue(baseline);
    }

    internal void BeginGesture(double position, double length, double thumbLength, bool fine)
    {
        if (tracking)
            EndGesture();
        double span = Math.Max(1, length - thumbLength);
        double direction = IsDirectionReversed ? -1 : 1;
        dragUnitsPerPixel = direction * (Maximum - Minimum) / span;
        rawValue = Value;
        lastPosition = position;
        pressPosition = position;
        tracking = true;
        GestureStarted?.Invoke(this, EventArgs.Empty);

        double start = IsDirectionReversed ? Maximum : Minimum;
        double currentCenter = ThumbCenter(start, length, thumbLength);
        if (!fine && Math.Abs(position - currentCenter) > thumbLength / 2 + ThumbGrabPadding)
            UpdateValue(start + (position - thumbLength / 2) * dragUnitsPerPixel);
    }

    internal void ContinueGesture(double position, bool fine)
    {
        if (!tracking)
            return;
        double scale = fine ? FineScale : 1;
        double distance = position - lastPosition;
        lastPosition = position;
        double dragThreshold = Orientation == Orientation.Horizontal
            ? SystemParameters.MinimumHorizontalDragDistance : SystemParameters.MinimumVerticalDragDistance;
        if (Math.Abs(position - pressPosition) > dragThreshold)
            previousPressOnThumb = false;
        UpdateValue(rawValue + distance * dragUnitsPerPixel * scale);
    }

    internal void EndGesture()
    {
        if (!tracking)
            return;
        tracking = false;
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateValue(double next)
    {
        rawValue = Math.Clamp(next, Minimum, Maximum);
        double displayed = rawValue;
        if (IsSnapToTickEnabled && TickFrequency > 0 && rawValue > Minimum && rawValue < Maximum)
        {
            double steps = Math.Round((rawValue - Minimum) / TickFrequency, MidpointRounding.AwayFromZero);
            displayed = Math.Clamp(Math.Round(Minimum + steps * TickFrequency, 10), Minimum, Maximum);
        }
        SetCurrentValue(ValueProperty, displayed);
    }

    private double ThumbCenter(double start, double length, double thumbLength) =>
        Math.Abs(Value - start) / (Maximum - Minimum) * Math.Max(1, length - thumbLength) + thumbLength / 2;

    private double AxisLength(FrameworkElement element) =>
        Orientation == Orientation.Horizontal ? element.ActualWidth : element.ActualHeight;

    private double AxisPosition(Point point) =>
        Orientation == Orientation.Horizontal ? point.X : AxisLength(rail ?? this) - point.Y;

    private static bool FineAdjustment => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
}
