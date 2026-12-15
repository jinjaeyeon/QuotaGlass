using System.Windows;
using System.Windows.Media.Animation;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace QuotaGlass.Controls;

public sealed class AnimatedUsageBar : ProgressBar
{
    public static readonly DependencyProperty UsagePercentProperty =
        DependencyProperty.Register(nameof(UsagePercent), typeof(double?), typeof(AnimatedUsageBar),
            new PropertyMetadata(null, OnUsagePercentChanged));

    public static readonly DependencyProperty SampleIntervalSecondsProperty =
        DependencyProperty.Register(nameof(SampleIntervalSeconds), typeof(double), typeof(AnimatedUsageBar),
            new PropertyMetadata(5d), value => value is double seconds &&
                double.IsFinite(seconds) && seconds > 0 && seconds <= 60);

    public AnimatedUsageBar()
    {
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                BeginAnimation(ValueProperty, null);
            }
        };
    }

    public double? UsagePercent
    {
        get => (double?)GetValue(UsagePercentProperty);
        set => SetValue(UsagePercentProperty, value);
    }

    public double SampleIntervalSeconds
    {
        get => (double)GetValue(SampleIntervalSecondsProperty);
        set => SetValue(SampleIntervalSecondsProperty, value);
    }

    private static void OnUsagePercentChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var bar = (AnimatedUsageBar)sender;
        var from = bar.Value;
        var target = (double?)e.NewValue ?? 0;
        bar.BeginAnimation(ValueProperty, null);
        bar.Value = target;
        if (e.OldValue is not double || e.NewValue is not double || from == target ||
            !bar.IsLoaded || !bar.IsVisible || !SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        var duration = TimeSpan.FromSeconds(bar.SampleIntervalSeconds);
        var animation = new DoubleAnimation(from, target, duration)
        {
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        bar.BeginAnimation(ValueProperty, animation);
    }
}
