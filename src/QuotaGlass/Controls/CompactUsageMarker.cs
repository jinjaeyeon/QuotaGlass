using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Size = System.Windows.Size;

namespace QuotaGlass.Controls;

public sealed class CompactUsageMarker : FrameworkElement
{
    private static readonly Brush DefaultMarker =
        new SolidColorBrush(Color.FromRgb(247, 248, 250));
    private static readonly Brush DefaultWarning =
        new SolidColorBrush(Color.FromRgb(255, 113, 133));

    public static readonly DependencyProperty RemainingRatioProperty =
        DependencyProperty.Register(
            nameof(RemainingRatio),
            typeof(double),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty =
        RegisterBrush(nameof(FillBrush), Brushes.Transparent);

    public double RemainingRatio
    {
        get => (double)GetValue(RemainingRatioProperty);
        set => SetValue(RemainingRatioProperty, value);
    }

    public Brush FillBrush
    {
        get => (Brush)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public static readonly DependencyProperty TimeDivisionCountProperty =
        DependencyProperty.Register(
            nameof(TimeDivisionCount),
            typeof(int),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowTimeMarkersProperty =
        DependencyProperty.Register(
            nameof(ShowTimeMarkers),
            typeof(bool),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowPositionMarkerProperty =
        DependencyProperty.Register(
            nameof(ShowPositionMarker),
            typeof(bool),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public int TimeDivisionCount
    {
        get => (int)GetValue(TimeDivisionCountProperty);
        set => SetValue(TimeDivisionCountProperty, value);
    }

    public bool ShowTimeMarkers
    {
        get => (bool)GetValue(ShowTimeMarkersProperty);
        set => SetValue(ShowTimeMarkersProperty, value);
    }

    public bool ShowPositionMarker
    {
        get => (bool)GetValue(ShowPositionMarkerProperty);
        set => SetValue(ShowPositionMarkerProperty, value);
    }

    public static readonly DependencyProperty PositionRatioProperty =
        DependencyProperty.Register(
            nameof(PositionRatio),
            typeof(double),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(
                0d,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsWarningProperty =
        DependencyProperty.Register(
            nameof(IsWarning),
            typeof(bool),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(
                false,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MarkerBrushProperty =
        RegisterBrush(nameof(MarkerBrush), DefaultMarker);

    public static readonly DependencyProperty WarningBrushProperty =
        RegisterBrush(nameof(WarningBrush), DefaultWarning);

    public double PositionRatio
    {
        get => (double)GetValue(PositionRatioProperty);
        set => SetValue(PositionRatioProperty, value);
    }

    public bool IsWarning
    {
        get => (bool)GetValue(IsWarningProperty);
        set => SetValue(IsWarningProperty, value);
    }

    public Brush MarkerBrush
    {
        get => (Brush)GetValue(MarkerBrushProperty);
        set => SetValue(MarkerBrushProperty, value);
    }

    public Brush WarningBrush
    {
        get => (Brush)GetValue(WarningBrushProperty);
        set => SetValue(WarningBrushProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(
            double.IsInfinity(availableSize.Width)
                ? 120
                : Math.Max(0, availableSize.Width),
            Math.Clamp(availableSize.Height, 0, 17));

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = Math.Max(0, ActualWidth);
        var height = Math.Max(0, ActualHeight);
        if (width < 2 || height < 2)
        {
            return;
        }

        const double markerWidth = 1;
        const double horizontalInset = 1;
        var drawableWidth = Math.Max(0, width - horizontalInset * 2);
        if (ShowTimeMarkers && TimeDivisionCount is > 1 and <= 7)
        {
            var remaining = Math.Clamp(RemainingRatio, 0, 1);
            var contrastBrush = FillBrush is SolidColorBrush fill &&
                                fill.Color.R * 0.299 + fill.Color.G * 0.587 + fill.Color.B * 0.114 < 128
                ? Brushes.White
                : Brushes.Black;
            var filledTimeMarkerPen = new Pen(contrastBrush, 1);
            filledTimeMarkerPen.Freeze();
            var timeMarkerPen = new Pen(MarkerBrush, 1);
            timeMarkerPen.Freeze();
            var tickHeight = height is >= 10 and <= 12 ? 1 : 2;
            for (var index = 1; index < TimeDivisionCount; index++)
            {
                var timeRatio = (double)index / TimeDivisionCount;
                var x = horizontalInset + drawableWidth * timeRatio;
                var isFilled = timeRatio <= remaining;
                drawingContext.PushOpacity(0.75);
                drawingContext.DrawLine(
                    isFilled ? filledTimeMarkerPen : timeMarkerPen,
                    new Point(x, Math.Max(0, height - 1 - tickHeight)),
                    new Point(x, height - 1));
                drawingContext.Pop();
            }
        }

        if (!ShowPositionMarker)
        {
            return;
        }

        var ratio = Math.Clamp(PositionRatio, 0, 1);
        var markerX = horizontalInset + drawableWidth * ratio;
        var markerHeight = Math.Min(11, Math.Max(4, height - 4));
        var markerY = (height - markerHeight) / 2;

        drawingContext.DrawRoundedRectangle(
            IsWarning ? WarningBrush : MarkerBrush,
            null,
            new Rect(
                markerX - markerWidth / 2,
                markerY,
                markerWidth,
                markerHeight),
            markerWidth / 2,
            markerWidth / 2);
    }

    private static DependencyProperty RegisterBrush(
        string name,
        Brush defaultValue) =>
        DependencyProperty.Register(
            name,
            typeof(Brush),
            typeof(CompactUsageMarker),
            new FrameworkPropertyMetadata(
                defaultValue,
                FrameworkPropertyMetadataOptions.AffectsRender));
}
