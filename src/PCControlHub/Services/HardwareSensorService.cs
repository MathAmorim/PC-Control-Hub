using LibreHardwareMonitor.Hardware;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class HardwareSensorService : IDisposable
{
    private readonly Computer _computer;
    private readonly MemoryService _memoryService;
    private readonly DependencyManagerService _dependencyManager;
    private volatile bool _isOpen;

    public HardwareSensorCard CpuCard { get; } = new() { Title = "CPU", Unit = "%" };
    public HardwareSensorCard GpuCard { get; } = new() { Title = "GPU", Unit = "%" };
    public HardwareSensorCard RamCard { get; } = new() { Title = "Memória RAM", Unit = "%" };

    public bool NeedsPawnIODriver { get; private set; }

    // Métricas estendidas reais para o Overlay
    public double CpuPeakLoad { get; private set; }
    public double? CpuClockGhz { get; private set; }
    public double? CpuPeakClockGhz { get; private set; }
    public double? GpuVramUsedGb { get; private set; }
    public double? GpuVramTotalGb { get; private set; }
    public double? GpuVramPercent { get; private set; }

    public HardwareSensorService(MemoryService memoryService, DependencyManagerService dependencyManager)
    {
        _memoryService = memoryService;
        _dependencyManager = dependencyManager;

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = false,
            IsNetworkEnabled = false,
            IsControllerEnabled = false
        };
    }

    public void ResetSessionPeaks()
    {
        CpuPeakLoad = CpuCard.PrimaryValue;
        CpuPeakClockGhz = CpuClockGhz;
    }

    public Task OpenAsync() => Task.Run(() =>
    {
        if (_isOpen) return;

        try
        {
            _computer.Open();
            _isOpen = true;
        }
        catch
        {
            _isOpen = false;
        }
    });

    public void Refresh()
    {
        if (!_isOpen) return;

        double? cpuLoad = null;
        double? cpuTemp = null;
        double? cpuClock = null;
        string? cpuName = null;

        double? gpuLoad = null;
        double? gpuTemp = null;
        double? gpuClock = null;
        double? gpuVramUsedMb = null;
        double? gpuVramTotalMb = null;
        double? gpuVramLoad = null;
        string? gpuName = null;

        foreach (var hw in _computer.Hardware)
        {
            UpdateHardwareRecursive(hw, ref cpuName, ref cpuLoad, ref cpuTemp, ref cpuClock,
                ref gpuName, ref gpuLoad, ref gpuTemp, ref gpuClock,
                ref gpuVramUsedMb, ref gpuVramTotalMb, ref gpuVramLoad);
        }

        if (!string.IsNullOrWhiteSpace(cpuName)) CpuCard.ModelName = cpuName;
        CpuCard.PrimaryValue = Math.Round(cpuLoad ?? 0, 1);
        CpuCard.TemperatureCelsius = cpuTemp;
        CpuCard.DetailText = cpuClock.HasValue ? $"{cpuClock.Value:F0} MHz" : "Clock indisponível";
        CpuCard.PushPoint(CpuCard.PrimaryValue);

        if (CpuCard.PrimaryValue > CpuPeakLoad) CpuPeakLoad = CpuCard.PrimaryValue;
        if (cpuClock.HasValue)
        {
            double ghz = Math.Round(cpuClock.Value / 1000.0, 2);
            CpuClockGhz = ghz;
            if (!CpuPeakClockGhz.HasValue || ghz > CpuPeakClockGhz.Value)
                CpuPeakClockGhz = ghz;
        }

        if (!string.IsNullOrWhiteSpace(gpuName)) GpuCard.ModelName = gpuName;
        GpuCard.IsAvailable = gpuName != null || gpuLoad.HasValue;
        GpuCard.PrimaryValue = Math.Round(gpuLoad ?? 0, 1);
        GpuCard.TemperatureCelsius = gpuTemp;
        GpuCard.DetailText = gpuClock.HasValue ? $"{gpuClock.Value:F0} MHz" : "—";
        GpuCard.PushPoint(GpuCard.PrimaryValue);

        GpuVramUsedGb = gpuVramUsedMb.HasValue ? Math.Round(gpuVramUsedMb.Value / 1024.0, 1) : null;
        GpuVramTotalGb = gpuVramTotalMb.HasValue ? Math.Round(gpuVramTotalMb.Value / 1024.0, 1) : null;
        if (gpuVramLoad.HasValue)
            GpuVramPercent = Math.Round(gpuVramLoad.Value, 0);
        else if (GpuVramUsedGb.HasValue && GpuVramTotalGb.HasValue && GpuVramTotalGb.Value > 0)
            GpuVramPercent = Math.Round(GpuVramUsedGb.Value / GpuVramTotalGb.Value * 100.0, 0);
        else
            GpuVramPercent = null;

        var mem = _memoryService.GetSnapshot();
        RamCard.ModelName = $"{mem.TotalGb:F0} GB Total";
        RamCard.PrimaryValue = Math.Round(mem.UsedPercent, 1);
        RamCard.TemperatureCelsius = null;
        RamCard.DetailText = $"{mem.UsedGb:F1} / {mem.TotalGb:F0} GB";
        RamCard.PushPoint(RamCard.PrimaryValue);

        NeedsPawnIODriver = !cpuTemp.HasValue && !cpuClock.HasValue && !_dependencyManager.IsPawnIOInstalled();
    }

    private static void UpdateHardwareRecursive(
        IHardware hw,
        ref string? cpuName,
        ref double? cpuLoad,
        ref double? cpuTemp,
        ref double? cpuClock,
        ref string? gpuName,
        ref double? gpuLoad,
        ref double? gpuTemp,
        ref double? gpuClock,
        ref double? gpuVramUsedMb,
        ref double? gpuVramTotalMb,
        ref double? gpuVramLoad)
    {
        hw.Update();

        if (hw.HardwareType == HardwareType.Cpu)
        {
            cpuName ??= hw.Name;
            foreach (var s in hw.Sensors)
            {
                if (!s.Value.HasValue) continue;
                if (s.SensorType == SensorType.Load && s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                    cpuLoad = s.Value.Value;
                else if (s.SensorType == SensorType.Temperature && (!cpuTemp.HasValue || s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)))
                    cpuTemp = s.Value.Value;
                else if (s.SensorType == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                    cpuClock = Math.Max(cpuClock ?? 0, s.Value.Value);
            }
        }
        else if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
        {
            bool isDiscrete = hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd;
            if (gpuName == null || isDiscrete)
            {
                double? thisLoad = null;
                double? thisTemp = null;
                double? thisClock = null;
                double? thisVramUsed = null;
                double? thisVramTotal = null;
                double? thisVramLoad = null;

                foreach (var s in hw.Sensors)
                {
                    if (!s.Value.HasValue) continue;
                    if (s.SensorType == SensorType.Load && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        thisLoad = s.Value.Value;
                    else if (s.SensorType == SensorType.Temperature && (!thisTemp.HasValue || s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Edge", StringComparison.OrdinalIgnoreCase)))
                        thisTemp = s.Value.Value;
                    else if (s.SensorType == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        thisClock = s.Value.Value;
                    else if (s.SensorType == SensorType.SmallData && s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase))
                        thisVramUsed = s.Value.Value;
                    else if (s.SensorType == SensorType.SmallData && s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase))
                        thisVramTotal = s.Value.Value;
                    else if (s.SensorType == SensorType.Load && s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                        thisVramLoad = s.Value.Value;
                }

                if (isDiscrete || (gpuName == null && (thisLoad.HasValue || thisTemp.HasValue || thisClock.HasValue)))
                {
                    gpuName = hw.Name;
                    gpuLoad = thisLoad ?? gpuLoad;
                    gpuTemp = thisTemp ?? gpuTemp;
                    gpuClock = thisClock ?? gpuClock;
                    gpuVramUsedMb = thisVramUsed ?? gpuVramUsedMb;
                    gpuVramTotalMb = thisVramTotal ?? gpuVramTotalMb;
                    gpuVramLoad = thisVramLoad ?? gpuVramLoad;
                }
                else if (gpuName == null)
                {
                    gpuName = hw.Name;
                }
            }
        }

        foreach (var sub in hw.SubHardware)
        {
            UpdateHardwareRecursive(sub, ref cpuName, ref cpuLoad, ref cpuTemp, ref cpuClock,
                ref gpuName, ref gpuLoad, ref gpuTemp, ref gpuClock,
                ref gpuVramUsedMb, ref gpuVramTotalMb, ref gpuVramLoad);
        }
    }

    public void Dispose()
    {
        if (_isOpen)
        {
            _computer.Close();
            _isOpen = false;
        }
    }
}
