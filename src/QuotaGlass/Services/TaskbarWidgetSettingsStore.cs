using System.Globalization;
using System.IO;

namespace QuotaGlass.Services;

internal static class TaskbarWidgetSettingsStore
{
    internal const double DefaultResourceRefreshIntervalSeconds = 5;
    internal static readonly IReadOnlyList<double> ResourceRefreshIntervalsSeconds =
        [0.5, 1, 2, 5, 10];

    private static readonly string TimeMarkersPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-time-markers.txt");

    private static readonly string ResourceRefreshIntervalPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-resource-refresh-interval.txt");

    private static readonly string FreeMovementPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-free-movement.txt");

    private static readonly string FreeMovementAlwaysOnTopPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-free-movement-always-on-top.txt");

    private static readonly string VerticalLayoutPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-vertical-layout.txt");

    private static readonly string TransparencyPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-transparency.txt");

    private static readonly string BackgroundEnabledPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-background-enabled.txt");

    private static readonly string AntiAliasingPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-anti-aliasing.txt");

    private static readonly string ResourceMetricsPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-resource-metrics.txt");

    private static readonly string ResourceMetricsCardPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-resource-metrics-card.txt");

    private static readonly string ResourceGraphFillPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-resource-graph-fill.txt");

    private static readonly string ResourceGraphSmoothScrollPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-resource-graph-smooth-scroll.txt");

    private static readonly string ProviderCardWidthPath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "QuotaGlass",
        "taskbar-widget-card-width.txt");

    public static double? LoadProviderCardWidth()
    {
        try
        {
            return File.Exists(ProviderCardWidthPath) &&
                   double.TryParse(
                       File.ReadAllText(ProviderCardWidthPath),
                       NumberStyles.Float,
                       CultureInfo.InvariantCulture,
                       out var width) &&
                   double.IsFinite(width)
                ? width
                : null;
        }
        catch
        {
            return null;
        }
    }

    public static void SaveProviderCardWidth(double width)
    {
        try
        {
            var directory = Path.GetDirectoryName(ProviderCardWidthPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                ProviderCardWidthPath,
                width.ToString("0.##", CultureInfo.InvariantCulture));
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadFreeMovementEnabled()
    {
        try
        {
            if (!File.Exists(FreeMovementPath))
            {
                return false;
            }

            return bool.TryParse(
                       File.ReadAllText(FreeMovementPath),
                       out var enabled) &&
                   enabled;
        }
        catch
        {
            return false;
        }
    }

    public static void SaveFreeMovementEnabled(bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(FreeMovementPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(FreeMovementPath, enabled.ToString());
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadFreeMovementAlwaysOnTopEnabled()
    {
        try
        {
            if (!File.Exists(FreeMovementAlwaysOnTopPath))
            {
                return true;
            }

            return !bool.TryParse(
                       File.ReadAllText(FreeMovementAlwaysOnTopPath),
                       out var enabled) ||
                   enabled;
        }
        catch
        {
            return true;
        }
    }

    public static void SaveFreeMovementAlwaysOnTopEnabled(bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(
                FreeMovementAlwaysOnTopPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                FreeMovementAlwaysOnTopPath,
                enabled.ToString());
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadVerticalLayoutEnabled()
    {
        try
        {
            if (!File.Exists(VerticalLayoutPath))
            {
                return false;
            }

            return bool.TryParse(
                       File.ReadAllText(VerticalLayoutPath),
                       out var enabled) &&
                   enabled;
        }
        catch
        {
            return false;
        }
    }

    public static void SaveVerticalLayoutEnabled(bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(VerticalLayoutPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(VerticalLayoutPath, enabled.ToString());
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static int LoadTransparencyPercent() =>
        LoadTransparencyPercent(TransparencyPath);

    internal static int LoadTransparencyPercent(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath) ||
                !int.TryParse(
                    File.ReadAllText(settingsPath).Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var transparencyPercent))
            {
                return 0;
            }

            return Math.Clamp(transparencyPercent, 0, 100);
        }
        catch
        {
            return 0;
        }
    }

    public static void SaveTransparencyPercent(int transparencyPercent) =>
        SaveTransparencyPercent(TransparencyPath, transparencyPercent);

    internal static void SaveTransparencyPercent(
        string settingsPath,
        int transparencyPercent)
    {
        try
        {
            var directory = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                settingsPath,
                Math.Clamp(transparencyPercent, 0, 100).ToString(
                    CultureInfo.InvariantCulture));
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadBackgroundEnabled() =>
        LoadBackgroundEnabled(BackgroundEnabledPath);

    internal static bool LoadBackgroundEnabled(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath))
            {
                return true;
            }

            return !bool.TryParse(
                       File.ReadAllText(settingsPath),
                       out var enabled) ||
                   enabled;
        }
        catch
        {
            return true;
        }
    }

    public static void SaveBackgroundEnabled(bool enabled) =>
        SaveBackgroundEnabled(BackgroundEnabledPath, enabled);

    internal static void SaveBackgroundEnabled(
        string settingsPath,
        bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(settingsPath, enabled.ToString());
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadAntiAliasingEnabled()
    {
        try
        {
            if (!File.Exists(AntiAliasingPath))
            {
                return true;
            }

            return !bool.TryParse(
                       File.ReadAllText(AntiAliasingPath),
                       out var enabled) ||
                   enabled;
        }
        catch
        {
            return true;
        }
    }

    public static void SaveAntiAliasingEnabled(bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(AntiAliasingPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(AntiAliasingPath, enabled.ToString());
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadResourceMetricsEnabled() =>
        LoadResourceMetricsEnabled(ResourceMetricsPath);

    public static bool LoadResourceGraphFillEnabled() =>
        LoadResourceMetricsEnabled(ResourceGraphFillPath);

    public static void SaveResourceGraphFillEnabled(bool enabled) =>
        SaveResourceMetricsEnabled(ResourceGraphFillPath, enabled);

    public static bool LoadResourceGraphSmoothScrollEnabled() =>
        LoadResourceMetricsEnabled(ResourceGraphSmoothScrollPath);

    public static void SaveResourceGraphSmoothScrollEnabled(bool enabled) =>
        SaveResourceMetricsEnabled(ResourceGraphSmoothScrollPath, enabled);

    public static bool LoadResourceMetricsCardEnabled() =>
        LoadResourceMetricsCardEnabled(ResourceMetricsCardPath);

    internal static bool LoadResourceMetricsCardEnabled(string settingsPath) =>
        LoadBackgroundEnabled(settingsPath);

    public static void SaveResourceMetricsCardEnabled(bool enabled) =>
        SaveResourceMetricsCardEnabled(ResourceMetricsCardPath, enabled);

    internal static void SaveResourceMetricsCardEnabled(string settingsPath, bool enabled) =>
        SaveResourceMetricsEnabled(settingsPath, enabled);

    internal static bool LoadResourceMetricsEnabled(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath))
            {
                return false;
            }

            return bool.TryParse(
                       File.ReadAllText(settingsPath),
                       out var enabled) &&
                   enabled;
        }
        catch
        {
            return false;
        }
    }

    public static void SaveResourceMetricsEnabled(bool enabled) =>
        SaveResourceMetricsEnabled(ResourceMetricsPath, enabled);

    internal static void SaveResourceMetricsEnabled(
        string settingsPath,
        bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(settingsPath, enabled.ToString());
        }
        catch
        {
            // A read-only profile must not prevent the widget from working.
        }
    }

    public static bool LoadTimeMarkersEnabled() =>
        LoadTimeMarkersEnabled(TimeMarkersPath);

    internal static bool LoadTimeMarkersEnabled(string settingsPath)
    {
        try
        {
            return !File.Exists(settingsPath) ||
                   !bool.TryParse(File.ReadAllText(settingsPath), out var enabled) ||
                   enabled;
        }
        catch
        {
            return true;
        }
    }

    public static void SaveTimeMarkersEnabled(bool enabled) =>
        SaveTimeMarkersEnabled(TimeMarkersPath, enabled);

    internal static void SaveTimeMarkersEnabled(string settingsPath, bool enabled)
    {
        try
        {
            var directory = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(settingsPath, enabled.ToString());
        }
        catch
        {
        }
    }

    public static double LoadResourceRefreshIntervalSeconds() =>
        LoadResourceRefreshIntervalSeconds(ResourceRefreshIntervalPath);

    internal static double LoadResourceRefreshIntervalSeconds(string settingsPath)
    {
        try
        {
            return File.Exists(settingsPath) &&
                   double.TryParse(
                       File.ReadAllText(settingsPath),
                       NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowDecimalPoint,
                       CultureInfo.InvariantCulture,
                       out var seconds) &&
                   ResourceRefreshIntervalsSeconds.Contains(seconds)
                ? seconds
                : DefaultResourceRefreshIntervalSeconds;
        }
        catch
        {
            return DefaultResourceRefreshIntervalSeconds;
        }
    }

    public static void SaveResourceRefreshIntervalSeconds(double seconds) =>
        SaveResourceRefreshIntervalSeconds(ResourceRefreshIntervalPath, seconds);

    internal static void SaveResourceRefreshIntervalSeconds(
        string settingsPath,
        double seconds)
    {
        try
        {
            var directory = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var interval = ResourceRefreshIntervalsSeconds.Contains(seconds)
                ? seconds
                : DefaultResourceRefreshIntervalSeconds;
            File.WriteAllText(
                settingsPath,
                interval.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
        }
    }
}
