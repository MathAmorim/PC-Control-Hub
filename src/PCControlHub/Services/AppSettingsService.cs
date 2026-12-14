using System.IO;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class AppSettingsData
{
    public bool IncludeBetaUpdates { get; set; } = AppInfo.Version.Contains('-', StringComparison.Ordinal);
    public bool WingetSearchDisclaimerAccepted { get; set; }
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartMinimizedToTray { get; set; }
    public bool IsWindowMaximized { get; set; }
    public OverlaySettings Overlay { get; set; } = new();
}

public sealed class AppSettingsService
{
    private readonly string _settingsPath;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppSettingsService(string? baseDirectory = null)
    {
        string root = baseDirectory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(root);
        if (baseDirectory == null)
            AppPaths.MigrateLegacyFileIfNeeded(root, "settings.json");
        _settingsPath = Path.Combine(root, "settings.json");
    }

    public AppSettingsData Load()
    {
        if (!File.Exists(_settingsPath))
            return new AppSettingsData();

        try
        {
            string json = File.ReadAllText(_settingsPath);
            return JsonSerializer.Deserialize<AppSettingsData>(json) ?? new AppSettingsData();
        }
        catch
        {
            return new AppSettingsData();
        }
    }

    public void Save(AppSettingsData data)
    {
        string json = JsonSerializer.Serialize(data, JsonOptions);
        File.WriteAllText(_settingsPath, json);
    }
}
