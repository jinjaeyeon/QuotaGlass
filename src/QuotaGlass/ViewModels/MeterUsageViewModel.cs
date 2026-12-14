using QuotaGlass.Models;

namespace QuotaGlass.ViewModels;

public sealed class MeterUsageViewModel
{
    private const double WarningTolerance = 0.05;

    public MeterUsageViewModel(UsageMeter meter, DateTimeOffset now)
    {
        Label = meter.Label;
        RemainingRatio = meter.RemainingRatio;
        IsReset = meter.IsReset;
        ResetsAt = meter.ResetsAt;
        ResetPeriod = meter.ResetsAt - meter.WindowStart;
        SafeRemainingRatio = IsReset
            ? 1
            : meter.RemainingTimeRatio(now);
        PaceDelta = IsReset ? 0 : meter.PaceDelta(now);
        IsWarning = !IsReset && PaceDelta < -WarningTolerance;
        IsWatch = !IsReset && !IsWarning && PaceDelta < 0;
        RemainingText = FormatRemaining(meter);
        CompactLabel = FormatCompactLabel(meter.Label);
        ResetCountdownText = IsReset
            ? "초기화 완료 · 새 사용 가능"
            : meter.ResetsAt <= now
                ? "초기화 시각 지남 · 갱신 필요"
                : $"{FormatDuration(meter.ResetsAt - now)} 후 초기화";
        ResetText = $"{Label} · {ResetCountdownText}";
        RemainingWithResetText =
            $"{RemainingText} · {ResetCountdownText}";
        StatusText = IsReset
            ? "✓ 초기화 완료 · 사용 가능"
            : FormatStatus(PaceDelta, IsWarning, IsWatch);
        CompactRemainingText = $"{RemainingRatio:P0}";
    }

    public string Label { get; }
    public double RemainingRatio { get; }
    public double SafeRemainingRatio { get; }
    public double PaceDelta { get; }
    public bool IsWarning { get; }
    public bool IsWatch { get; }
    public bool IsReset { get; }
    public DateTimeOffset ResetsAt { get; }
    public TimeSpan ResetPeriod { get; }
    public int TimeDivisionCount => ResetPeriod == TimeSpan.FromHours(5)
        ? 5
        : ResetPeriod == TimeSpan.FromDays(7) ? 7 : 0;
    public string RemainingText { get; }
    public string CompactRemainingText { get; }
    public string RemainingWithResetText { get; }
    public string CompactLabel { get; }
    public string ResetCountdownText { get; }
    public string ResetText { get; }
    public string StatusText { get; }

    private static string FormatCompactLabel(string label)
    {
        var groupSuffix = label.StartsWith("Gemini Models", StringComparison.OrdinalIgnoreCase)
            ? " G"
            : label.StartsWith("Claude and GPT", StringComparison.OrdinalIgnoreCase) ? " C/G" : "";
        if (groupSuffix.Length > 0 && label.EndsWith("5시간", StringComparison.Ordinal))
        {
            return "5H" + groupSuffix;
        }

        if (label.Contains("월간", StringComparison.Ordinal))
        {
            return "월간";
        }

        if (label.Contains("주간", StringComparison.Ordinal))
        {
            return "주간" + groupSuffix;
        }

        var hourIndex = label.IndexOf("시간", StringComparison.Ordinal);
        if (hourIndex >= 0)
        {
            var prefix = label[..hourIndex].Trim();
            return string.IsNullOrEmpty(prefix) ? "H" : $"{prefix}H";
        }

        var normalized = label
            .Replace("일", "d", StringComparison.Ordinal)
            .Replace("개월", "mo", StringComparison.Ordinal);

        return normalized.Length <= 4
            ? normalized
            : normalized[..4];
    }

    private static string FormatRemaining(UsageMeter meter) =>
        meter.Unit == "credits"
            ? $"{meter.Remaining:0.#} / {meter.Limit:0.#} credits ({meter.RemainingRatio:P0})"
            : $"{meter.RemainingRatio:P0}";

    private static string FormatStatus(double delta, bool warning, bool watch)
    {
        var points = Math.Abs(delta) * 100;

        if (warning)
        {
            return $"⚠ 경고 · {points:0}％p 빠르게 소진";
        }

        if (watch)
        {
            return $"△ 주의 · {points:0}％p 빠름";
        }

        return $"✓ 안정권 · {points:0}％p 여유";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "곧";
        }

        if (duration.TotalDays >= 1)
        {
            return $"{(int)duration.TotalDays}일 {duration.Hours}시간";
        }

        if (duration.TotalHours >= 1)
        {
            return $"{(int)duration.TotalHours}시간 {duration.Minutes}분";
        }

        return $"{Math.Max(1, duration.Minutes)}분";
    }
}
