using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PCControlHub.Models;

public sealed partial class CoreToggleItem : ObservableObject
{
    public int Index { get; init; }
    public string Label => $"C{Index}";
    [ObservableProperty] private bool _isSelected = true;
}

public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string ExecutableName { get; set; } = string.Empty;
    public ProcessPriorityClass Priority { get; set; } = ProcessPriorityClass.High;
    public long AffinityMask { get; set; }
    public Guid? TargetPowerPlanGuid { get; set; }
    public bool PurgeStandbyOnLaunch { get; set; }
    public bool AutoEnableOverlay { get; set; }
    public bool UseCustomOverlay { get; set; }
    public OverlaySettings? CustomOverlaySettings { get; set; }
    public bool IsEnabled { get; set; } = true;

    public string PriorityDisplay => Priority switch
    {
        ProcessPriorityClass.High => "Alta",
        ProcessPriorityClass.AboveNormal => "Acima do Normal",
        ProcessPriorityClass.Normal => "Normal",
        _ => Priority.ToString()
    };
}
