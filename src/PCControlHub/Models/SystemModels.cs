using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PCControlHub.Models;

public enum RiskLevel
{
    Low,
    Medium,
    Advanced
}

public sealed partial class HardwareSensorCard : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _modelName = "Detectando...";
    [ObservableProperty] private double _primaryValue;
    [ObservableProperty] private string _unit = "%";
    [ObservableProperty] private double? _temperatureCelsius;
    [ObservableProperty] private string _detailText = "—";
    [ObservableProperty] private bool _isAvailable = true;

    public ObservableCollection<double> HistoryPoints { get; } = new();

    public string FormattedTemperature => TemperatureCelsius.HasValue
        ? $"{TemperatureCelsius.Value:F0} °C"
        : "—";

    public void PushPoint(double value, int maxPoints = 24)
    {
        double clamped = Math.Clamp(value, 0, 100);
        HistoryPoints.Add(clamped);
        while (HistoryPoints.Count > maxPoints)
            HistoryPoints.RemoveAt(0);
    }
}

public sealed record SystemSpecItem(string Label, string Value);

public sealed record MemorySnapshot(
    ulong TotalBytes,
    ulong AvailableBytes,
    ulong UsedBytes,
    ulong StandbyBytes)
{
    public double TotalGb => TotalBytes / 1024d / 1024d / 1024d;
    public double UsedGb => UsedBytes / 1024d / 1024d / 1024d;
    public double AvailableGb => AvailableBytes / 1024d / 1024d / 1024d;
    public double StandbyGb => StandbyBytes / 1024d / 1024d / 1024d;
    public double UsedPercent => TotalBytes > 0 ? (double)UsedBytes / TotalBytes * 100d : 0d;
    public double StandbyPercent => TotalBytes > 0 ? (double)StandbyBytes / TotalBytes * 100d : 0d;
}

public sealed record PowerPlanInfo(Guid Guid, string Name, bool IsActive);

public sealed record CleanupSummary(long TempBytes, int FileCount, IReadOnlyList<string> ScannedPaths)
{
    public double TempMegabytes => TempBytes / 1024d / 1024d;
    public double TempGigabytes => TempBytes / 1024d / 1024d / 1024d;
    public string FormattedSize => TempBytes >= 1024L * 1024L * 1024L
        ? $"{TempGigabytes:F2} GB"
        : $"{TempMegabytes:F1} MB";
}

public sealed record HealthRecommendation(
    string Id,
    string Title,
    string Description,
    string ImpactLabel,
    RiskLevel Risk,
    string ConfirmationDetail);

public sealed record HealthScoreReport(
    int Score,
    string StatusBadge,
    string Headline,
    IReadOnlyList<HealthRecommendation> Recommendations);

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    string Message,
    string? InstallerDownloadUrl = null,
    string? ErrorCode = null,
    string? ChecksumDownloadUrl = null,
    string? InstallerFileName = null);

public sealed record CommandExecutionResult(
    int ExitCode,
    bool Success,
    string Summary,
    string? ErrorCode = null);
