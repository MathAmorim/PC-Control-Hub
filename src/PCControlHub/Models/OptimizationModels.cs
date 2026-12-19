using CommunityToolkit.Mvvm.ComponentModel;

namespace PCControlHub.Models;

public enum StartupEntrySource
{
    RegistryRun,
    StartupFolder,
    ScheduledTask
}

public sealed partial class StartupEntryItem : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;
    public string RegistryHive { get; init; } = string.Empty;
    public string RegistrySubKey { get; init; } = string.Empty;
    public StartupEntrySource Source { get; init; } = StartupEntrySource.RegistryRun;
    public bool CanToggle { get; init; } = true;

    public string SourceLabel => Source switch
    {
        StartupEntrySource.RegistryRun => "Registro (Run)",
        StartupEntrySource.StartupFolder => "Pasta Inicializar",
        StartupEntrySource.ScheduledTask => "Tarefa Agendada",
        _ => "Outro"
    };

    [ObservableProperty] private bool _isEnabled = true;
}

public sealed partial class SystemTweakItem : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public RiskLevel Risk { get; init; } = RiskLevel.Low;

    [ObservableProperty] private bool _isApplied;

    public string RiskLabel => Risk switch
    {
        RiskLevel.Low => "Baixo",
        RiskLevel.Medium => "Médio",
        RiskLevel.Advanced => "Avançado",
        _ => "Baixo"
    };
}

public sealed partial class BloatwareAppItem : ObservableObject
{
    public string PackageName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInstalled = true;
}
