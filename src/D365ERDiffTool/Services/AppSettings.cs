using System.IO;
using System.Text.Json;

namespace D365ERDiffTool.Services;

/// <summary>User preferences persisted between sessions.</summary>
public sealed class AppSettings
{
    /// <summary>
    /// UI scale multiplier. Starts above 1 because these configurations are read at length on
    /// screens where the drawn size is too small.
    /// </summary>
    public double FontScale { get; set; } = DefaultFontScale;

    public const double DefaultFontScale = 1.2;
    public const double MinFontScale = 0.5;
    public const double MaxFontScale = 3.0;

    public static double ClampFontScale(double value) =>
        double.IsNaN(value) ? DefaultFontScale : Math.Clamp(value, MinFontScale, MaxFontScale);
}

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON under the user's AppData.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "D365ERDiffTool", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (settings is not null)
                {
                    settings.FontScale = AppSettings.ClampFontScale(settings.FontScale);
                    return settings;
                }
            }
        }
        catch
        {
            // A corrupt or unreadable settings file must never block startup: fall back to defaults.
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Persisting preferences is best-effort: a failure here should not surface as an error.
        }
    }
}
