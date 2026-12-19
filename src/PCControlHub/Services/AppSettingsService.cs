using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class WeeklyScheduleConfig
{
    public string DayOfWeekCode { get; set; } = "SUN"; // SUN, MON, TUE, WED, THU, FRI, SAT
    public string TimeOfDay { get; set; } = "10:00";   // HH:mm
    public bool OnlyWhenUserLoggedOn { get; set; } = true;
}

public sealed class AppSettingsData
{
    public bool IncludeBetaUpdates { get; set; } = AppInfo.Version.Contains('-', StringComparison.Ordinal);
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;
    public bool WingetSearchDisclaimerAccepted { get; set; }
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartMinimizedToTray { get; set; }
    public bool IsWindowMaximized { get; set; }
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.Dark;
    public double UiFontScale { get; set; } = 1.0;
    public WindowPlacementData WindowPlacement { get; set; } = new();
    public WeeklyScheduleConfig WeeklySchedule { get; set; } = new();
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
