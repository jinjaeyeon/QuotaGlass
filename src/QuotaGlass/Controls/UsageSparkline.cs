using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QuotaGlass.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Pen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace QuotaGlass.Controls;

public sealed class UsageSparkline : FrameworkElement
{
    private static readonly DependencyProperty TransitionProgressProperty =
        DependencyProperty.Register("TransitionProgress", typeof(double), typeof(UsageSparkline),
            new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly SystemResourceHistory EmptyHistory = new([], []);
    private SystemResourceHistory _previousHistory = EmptyHistory;

    public static readonly DependencyProperty SampleIntervalSecondsProperty =
        DependencyProperty.Register(nameof(SampleIntervalSeconds), typeof(double), typeof(UsageSparkline),
            new PropertyMetadata(5d), value => value is double seconds &&
                double.IsFinite(seconds) && seconds > 0 && seconds <= 60);

    public static readonly DependencyProperty ShowAreaFillProperty =
        DependencyProperty.Register(nameof(ShowAreaFill), typeof(bool), typeof(UsageSparkline),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SmoothScrollEnabledProperty =
        DependencyProperty.Register(nameof(SmoothScrollEnabled), typeof(bool), typeof(UsageSparkline),
            new PropertyMetadata(false, OnSmoothScrollChanged));

    public bool SmoothScrollEnabled
    {
        get => (bool)GetValue(SmoothScrollEnabledProperty);
        set => SetValue(SmoothScrollEnabledProperty, value);
    }

    public double SampleIntervalSeconds
    {
        get => (double)GetValue(SampleIntervalSecondsProperty);
        set => SetValue(SampleIntervalSecondsProperty, value);
    }

    public bool ShowAreaFill
    {
        get => (bool)GetValue(ShowAreaFillProperty);
        set => SetValue(ShowAreaFillProperty, value);
    }

    public static readonly DependencyProperty HistoryProperty =
        DependencyProperty.Register(
            nameof(History),
            typeof(SystemResourceHistory),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                EmptyHistory,
                FrameworkPropertyMetadataOptions.AffectsRender,
                OnHistoryChanged));

    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(
            nameof(Stroke),
            typeof(Brush),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                Brushes.White,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BaselineBrushProperty =
        DependencyProperty.Register(
            nameof(BaselineBrush),
            typeof(Brush),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                Brushes.Transparent,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty =
        DependencyProperty.Register(
            nameof(StrokeThickness),
            typeof(double),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                1.4,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryStrokeProperty =
        DependencyProperty.Register(
            nameof(SecondaryStroke),
            typeof(Brush),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                Brushes.White,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public SystemResourceHistory History
    {
        get => (SystemResourceHistory)GetValue(HistoryProperty);
        set => SetValue(HistoryProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush BaselineBrush
    {
        get => (Brush)GetValue(BaselineBrushProperty);
        set => SetValue(BaselineBrushProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public Brush SecondaryStroke
    {
        get => (Brush)GetValue(SecondaryStrokeProperty);
        set => SetValue(SecondaryStrokeProperty, value);
    }

    private static void OnSmoothScrollChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            var graph = (UsageSparkline)sender;
            graph.BeginAnimation(TransitionProgressProperty, null);
        }
    }

    private static void OnHistoryChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var graph = (UsageSparkline)sender;
        var previous = (SystemResourceHistory)e.OldValue;
        var current = (SystemResourceHistory)e.NewValue;
        var scrollCpu = CanScroll(previous.Cpu, current.Cpu);
        var scrollMemory = CanScroll(previous.Memory, current.Memory);
        if (!graph.SmoothScrollEnabled || !graph.IsVisible || !SystemParameters.ClientAreaAnimation ||
            (!scrollCpu && !scrollMemory))
        {
            graph.BeginAnimation(TransitionProgressProperty, null);
            return;
        }

        graph._previousHistory = new SystemResourceHistory(
            scrollCpu ? previous.Cpu : [],
            scrollMemory ? previous.Memory : []);
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(graph.SampleIntervalSeconds))
        {
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        graph.BeginAnimation(TransitionProgressProperty, animation);
    }

    private static bool CanScroll(IReadOnlyList<double> previous, IReadOnlyList<double> current) =>
        !ReferenceEquals(previous, current) && previous.Count > 0 && current.Count >= 2 &&
        (current.Count == previous.Count || current.Count == previous.Count + 1);

    protected override WpfSize MeasureOverride(WpfSize availableSize) =>
        new(
            double.IsInfinity(availableSize.Width)
                ? 80
                : Math.Max(0, availableSize.Width),
            14);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var baselinePen = new Pen(BaselineBrush, 1);
        drawingContext.DrawLine(
            baselinePen,
            new WpfPoint(0, height - 1),
            new WpfPoint(width, height - 1));

        var right = Math.Max(0, width - 1);
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, ShowAreaFill ? right : width, height)));
        var outlines = ShowAreaFill ? new DrawingGroup() : null;
        var progress = (double)GetValue(TransitionProgressProperty);
        using (var outlineContext = outlines?.Open())
        {
            DrawSeries(
                drawingContext, outlineContext ?? drawingContext, History.Cpu, Stroke, right, height,
                progress, _previousHistory.Cpu);
            DrawSeries(
                drawingContext, outlineContext ?? drawingContext, History.Memory, SecondaryStroke,
                right, height, progress, _previousHistory.Memory);
        }
        if (outlines is not null)
        {
            drawingContext.DrawDrawing(outlines);
        }
        drawingContext.Pop();
    }

    private void DrawSeries(
        DrawingContext drawingContext,
        DrawingContext outlineContext,
        IReadOnlyList<double> values,
        Brush stroke,
        double right,
        double height,
        double progress,
        IReadOnlyList<double> previous)
    {
        if (values.Count == 0)
        {
            return;
        }

        var pen = new Pen(stroke, StrokeThickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        pen.Freeze();

        if (values.Count == 1)
        {
            var point = ToPoint(values[0], right, height);
            outlineContext.DrawEllipse(
                stroke,
                null,
                point,
                Math.Max(1, StrokeThickness),
                Math.Max(1, StrokeThickness));
            return;
        }

        if (previous.Count == 0)
        {
            progress = 1;
        }
        var spacing = right / (ViewModels.SystemResourceUsageViewModel.MaxHistorySamples - 1);
        var firstX = right - (values.Count - 1) * spacing + (1 - progress) * spacing;
        var prependPrevious = progress < 1 && previous.Count == values.Count;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var areaStart = firstX;
            var first = ToPoint(values[0], firstX, height);
            if (prependPrevious)
            {
                areaStart -= spacing;
                context.BeginFigure(ToPoint(previous[0], areaStart, height), ShowAreaFill, false);
                context.LineTo(first, true, false);
            }
            else
            {
                context.BeginFigure(first, ShowAreaFill, false);
            }

            for (var index = 1; index < values.Count - 1; index++)
            {
                context.LineTo(ToPoint(values[index], firstX + index * spacing, height), true, false);
            }

            var newest = values[^2] + (values[^1] - values[^2]) * progress;
            context.LineTo(ToPoint(newest, right, height), true, false);

            if (ShowAreaFill)
            {
                context.LineTo(new WpfPoint(right, height - 1), false, false);
                context.LineTo(new WpfPoint(areaStart, height - 1), false, false);
            }
        }
        geometry.Freeze();
        if (ShowAreaFill)
        {
            var fill = stroke.CloneCurrentValue();
            fill.Opacity *= 0.18;
            fill.Freeze();
            drawingContext.DrawGeometry(fill, null, geometry);
        }
        outlineContext.DrawGeometry(null, pen, geometry);
    }

    private static WpfPoint ToPoint(
        double value,
        double x,
        double height)
    {
        var usableHeight = Math.Max(1, height - 2);
        var normalized = Math.Clamp(value, 0, 100) / 100d;
        return new WpfPoint(
            x,
            height - 1 - normalized * usableHeight);
    }
}
