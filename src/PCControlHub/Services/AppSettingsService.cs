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
    public bool IsOverlayEnabled { get; set; }
    public OverlaySettings Overlay { get; set; } = new();
}

public sealed class AppSettingsService
{
    private readonly AppDataStore _store;

    public AppSettingsService(AppDataStore store)
    {
        _store = store;
    }

    public AppSettingsService(string? baseDirectory = null)
        : this(new AppDataStore(baseDirectory))
    {
    }

    public AppSettingsData Load() =>
        _store.Read(vault => vault.Settings ?? new AppSettingsData());

    public void Save(AppSettingsData data) =>
        _store.Update(vault => vault.Settings = data);
}
