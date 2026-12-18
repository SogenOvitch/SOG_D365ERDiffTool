using WpfKit.Settings;
using WpfKit.Windows;

namespace D365ERDiffTool.Services;

/// <summary>
/// User preferences persisted between sessions, in %APPDATA%\D365ERDiffTool\settings.json through WpfKit: a corrupt
/// or unreadable file gives the defaults, a failed save is ignored. A new preference is a new property.
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// UI scale multiplier. Starts above 1 because these configurations are read at length on
    /// screens where the drawn size is too small.
    /// </summary>
    public double FontScale { get; set; } = DefaultFontScale;

    /// <summary>The main window's size and position; null until the tool was closed once.</summary>
    public WindowPlacement? Window { get; set; }

    public const double DefaultFontScale = 1.2;
    public const double MinFontScale = 0.5;
    public const double MaxFontScale = 3.0;

    public static double ClampFontScale(double value) =>
        double.IsNaN(value) ? DefaultFontScale : Math.Clamp(value, MinFontScale, MaxFontScale);

    /// <summary>The settings file, its font scale brought back into range.</summary>
    public static JsonSettingsStore<AppSettings> Open()
    {
        var store = JsonSettingsStore<AppSettings>.ForApp("D365ERDiffTool");
        store.Settings.FontScale = ClampFontScale(store.Settings.FontScale);
        return store;
    }
}
