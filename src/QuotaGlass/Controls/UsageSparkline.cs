using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    private static readonly DependencyProperty SecondaryTransitionProgressProperty =
        DependencyProperty.Register("SecondaryTransitionProgress", typeof(double), typeof(UsageSparkline),
            new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    private IReadOnlyList<double> _previousValues = [];
    private IReadOnlyList<double> _previousSecondaryValues = [];

    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(
            nameof(Values),
            typeof(IReadOnlyList<double>),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                Array.Empty<double>(),
                FrameworkPropertyMetadataOptions.AffectsRender,
                OnSeriesChanged));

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

    public static readonly DependencyProperty SecondaryValuesProperty =
        DependencyProperty.Register(
            nameof(SecondaryValues),
            typeof(IReadOnlyList<double>),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                Array.Empty<double>(),
                FrameworkPropertyMetadataOptions.AffectsRender,
                OnSeriesChanged));

    public static readonly DependencyProperty SecondaryStrokeProperty =
        DependencyProperty.Register(
            nameof(SecondaryStroke),
            typeof(Brush),
            typeof(UsageSparkline),
            new FrameworkPropertyMetadata(
                Brushes.White,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double> Values
    {
        get => (IReadOnlyList<double>)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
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

    public IReadOnlyList<double> SecondaryValues
    {
        get => (IReadOnlyList<double>)GetValue(SecondaryValuesProperty);
        set => SetValue(SecondaryValuesProperty, value);
    }

    public Brush SecondaryStroke
    {
        get => (Brush)GetValue(SecondaryStrokeProperty);
        set => SetValue(SecondaryStrokeProperty, value);
    }

    private static void OnSeriesChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var graph = (UsageSparkline)sender;
        var previous = (IReadOnlyList<double>)e.OldValue;
        var current = (IReadOnlyList<double>)e.NewValue;
        var isPrimary = e.Property == ValuesProperty;
        var progressProperty = isPrimary ? TransitionProgressProperty : SecondaryTransitionProgressProperty;
        if (!graph.IsVisible || !SystemParameters.ClientAreaAnimation ||
            previous.Count < 2 ||
            (current.Count != previous.Count && current.Count != previous.Count + 1) ||
            previous.SequenceEqual(current))
        {
            graph.BeginAnimation(progressProperty, null);
            return;
        }

        if (isPrimary)
        {
            graph._previousValues = previous;
        }
        else
        {
            graph._previousSecondaryValues = previous;
        }

        var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        graph.BeginAnimation(progressProperty, animation);
    }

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

        DrawSeries(
            drawingContext, Values, Stroke, width, height,
            (double)GetValue(TransitionProgressProperty), _previousValues);
        DrawSeries(
            drawingContext,
            SecondaryValues,
            SecondaryStroke,
            width,
            height,
            (double)GetValue(SecondaryTransitionProgressProperty),
            _previousSecondaryValues);
    }

    private void DrawSeries(
        DrawingContext drawingContext,
        IReadOnlyList<double> values,
        Brush stroke,
        double width,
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
            var point = ToPoint(values[0], width / 2, height);
            drawingContext.DrawEllipse(
                stroke,
                null,
                point,
                Math.Max(1, StrokeThickness),
                Math.Max(1, StrokeThickness));
            return;
        }

        var spacing = Math.Max(0, width - 1) / (values.Count - 1);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var index = 0; index < values.Count; index++)
            {
                var value = values[index];
                if (progress < 1)
                {
                    var previousIndex = (double)index * (previous.Count - 1) / (values.Count - 1);
                    var left = (int)previousIndex;
                    var right = Math.Min(left + 1, previous.Count - 1);
                    var previousValue = previous[left] +
                        (previous[right] - previous[left]) * (previousIndex - left);
                    value = previousValue + (value - previousValue) * progress;
                }

                var point = ToPoint(value, index * spacing, height);
                if (index == 0)
                {
                    context.BeginFigure(point, true, false);
                }
                else
                {
                    context.LineTo(point, true, false);
                }
            }

            context.LineTo(new WpfPoint(Math.Max(0, width - 1), height - 1), false, false);
            context.LineTo(new WpfPoint(0, height - 1), false, false);
        }
        geometry.Freeze();
        var fill = stroke.CloneCurrentValue();
        fill.Opacity *= 0.18;
        fill.Freeze();
        drawingContext.DrawGeometry(fill, pen, geometry);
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
