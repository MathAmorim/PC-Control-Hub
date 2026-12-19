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
    public string PawnIOStatusSummary { get; private set; } = "Verificando sensores...";
    public IReadOnlyList<GpuAdapterSnapshot> GpuAdapters { get; private set; } = Array.Empty<GpuAdapterSnapshot>();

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

    public static Computer CreateConfiguredComputer() => new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
        IsMotherboardEnabled = true,
        IsStorageEnabled = false,
        IsNetworkEnabled = false,
        IsControllerEnabled = false
    };

    public static HardwareTelemetrySnapshot CollectSnapshot(Computer computer)
    {
        double? cpuLoad = null;
        double? cpuTemp = null;
        double? cpuClock = null;
        string? cpuName = null;
        var rawGpuAdapters = new List<GpuAdapterSnapshot>();

        foreach (var hw in computer.Hardware)
        {
            UpdateHardwareRecursive(hw, ref cpuName, ref cpuLoad, ref cpuTemp, ref cpuClock, rawGpuAdapters);
        }

        return new HardwareTelemetrySnapshot(cpuName, cpuLoad, cpuTemp, cpuClock, rawGpuAdapters);
    }

    public void Refresh()
    {
        HardwareTelemetrySnapshot? snapshot = null;
        bool fromTelemetryService = false;

        if (!ElevationHelperService.IsCurrentProcessElevated())
        {
            string? pipeResponse = TelemetryPipeProtocol.SendRequest("SENSORS", connectTimeoutMs: 180);
            snapshot = TelemetryPipeProtocol.DeserializeHardwareSnapshot(pipeResponse);
            fromTelemetryService = snapshot != null;
        }

        if (snapshot == null)
        {
            if (!_isOpen) return;
            snapshot = CollectSnapshot(_computer);
        }

        double? cpuLoad = snapshot.CpuLoadPercent;
        double? cpuTemp = snapshot.CpuTemperatureCelsius;
        double? cpuClock = snapshot.CpuClockMhz;
        string? cpuName = snapshot.CpuName;
        var rawGpuAdapters = snapshot.GpuAdapters ?? new List<GpuAdapterSnapshot>();

        // Seleciona GPU principal sem misturar sensores de adaptadores diferentes
        var primaryGpu = SelectPrimaryGpuAdapter(rawGpuAdapters);
        GpuAdapters = rawGpuAdapters
            .Select(g => g with { IsPrimary = primaryGpu != null && ReferenceEquals(g, primaryGpu) })
            .OrderByDescending(g => g.IsPrimary)
            .ThenByDescending(g => g.IsDiscrete)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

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

        if (primaryGpu != null)
        {
            GpuCard.ModelName = primaryGpu.Name;
            GpuCard.IsAvailable = primaryGpu.HasAnyReading || !string.IsNullOrWhiteSpace(primaryGpu.Name);
            GpuCard.PrimaryValue = Math.Round(primaryGpu.LoadPercent ?? 0, 1);
            GpuCard.TemperatureCelsius = primaryGpu.TemperatureCelsius;
            GpuCard.DetailText = primaryGpu.CoreClockMhz.HasValue
                ? $"{primaryGpu.CoreClockMhz.Value:F0} MHz"
                : "Clock indisponível";
            GpuCard.SecondaryDetailText = $"VRAM: {primaryGpu.FormattedVram}";
            GpuCard.PushPoint(GpuCard.PrimaryValue);

            GpuVramUsedGb = primaryGpu.VramUsedMb.HasValue ? Math.Round(primaryGpu.VramUsedMb.Value / 1024.0, 1) : null;
            GpuVramTotalGb = primaryGpu.VramTotalMb.HasValue ? Math.Round(primaryGpu.VramTotalMb.Value / 1024.0, 1) : null;
            if (primaryGpu.VramLoadPercent.HasValue)
                GpuVramPercent = Math.Round(primaryGpu.VramLoadPercent.Value, 0);
            else if (GpuVramUsedGb.HasValue && GpuVramTotalGb.HasValue && GpuVramTotalGb.Value > 0)
                GpuVramPercent = Math.Round(GpuVramUsedGb.Value / GpuVramTotalGb.Value * 100.0, 0);
            else
                GpuVramPercent = null;
        }
        else
        {
            GpuCard.ModelName = "GPU não detectada";
            GpuCard.IsAvailable = false;
            GpuCard.PrimaryValue = 0;
            GpuCard.TemperatureCelsius = null;
            GpuCard.DetailText = "Indisponível";
            GpuCard.SecondaryDetailText = "VRAM: Indisponível";
            GpuVramUsedGb = null;
            GpuVramTotalGb = null;
            GpuVramPercent = null;
        }

        var mem = _memoryService.GetSnapshot();
        RamCard.ModelName = $"{mem.TotalGb:F0} GB Total";
        RamCard.PrimaryValue = Math.Round(mem.UsedPercent, 1);
        RamCard.TemperatureCelsius = null;
        RamCard.DetailText = $"{mem.UsedGb:F1} / {mem.TotalGb:F0} GB";
        RamCard.PushPoint(RamCard.PrimaryValue);

        bool pawnInstalled = _dependencyManager.IsPawnIOInstalled();
        bool missingProtectedCpuSensors = !cpuTemp.HasValue && !cpuClock.HasValue;
        NeedsPawnIODriver = missingProtectedCpuSensors && !pawnInstalled;

        if (pawnInstalled && missingProtectedCpuSensors && !fromTelemetryService && !ElevationHelperService.IsCurrentProcessElevated())
        {
            PawnIOStatusSummary = "Driver PawnIO instalado — ative o serviço de telemetria para ler temperatura e clock da CPU sem privilégios de administrador.";
        }
        else if (pawnInstalled)
        {
            PawnIOStatusSummary = "Driver PawnIO instalado e disponível para leitura de sensores protegidos.";
        }
        else if (NeedsPawnIODriver)
        {
            PawnIOStatusSummary = "Temperatura e clock da CPU indisponíveis sem o driver PawnIO. A instalação é opcional e habilita essas leituras.";
        }
        else
        {
            PawnIOStatusSummary = "Leitura de sensores ativa — o driver PawnIO não é necessário neste sistema.";
        }
    }

    public static bool IsDiscreteGpu(HardwareType hardwareType, string? name, double? vramTotalMb)
    {
        string n = name ?? string.Empty;
        if (hardwareType == HardwareType.GpuNvidia)
            return true;

        if (hardwareType == HardwareType.GpuIntel)
            return n.Contains("Arc", StringComparison.OrdinalIgnoreCase);

        if (hardwareType == HardwareType.GpuAmd)
        {
            bool looksIntegrated =
                n.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Integrated", StringComparison.OrdinalIgnoreCase)
                || (n.Contains("Vega", StringComparison.OrdinalIgnoreCase) && !n.Contains("RX", StringComparison.OrdinalIgnoreCase) && !n.Contains("Pro", StringComparison.OrdinalIgnoreCase))
                || (vramTotalMb.HasValue && vramTotalMb.Value > 0 && vramTotalMb.Value <= 1024.0 && !n.Contains("RX", StringComparison.OrdinalIgnoreCase));
            return !looksIntegrated;
        }

        return false;
    }

    public static GpuAdapterSnapshot? SelectPrimaryGpuAdapter(IReadOnlyList<GpuAdapterSnapshot> adapters)
    {
        if (adapters == null || adapters.Count == 0)
            return null;

        return adapters
            .OrderByDescending(a => a.IsDiscrete)
            .ThenByDescending(a => a.HasAnyReading)
            .ThenByDescending(a => a.VramTotalMb ?? 0)
            .ThenByDescending(a => a.LoadPercent.HasValue ? 1 : 0)
            .First();
    }

    private static void UpdateHardwareRecursive(
        IHardware hw,
        ref string? cpuName,
        ref double? cpuLoad,
        ref double? cpuTemp,
        ref double? cpuClock,
        List<GpuAdapterSnapshot> gpuAdapters)
    {
        try
        {
            hw.Update();
        }
        catch
        {
            // Falha isolada em um hardware/sensor não interrompe a leitura dos demais
            return;
        }

        if (hw.HardwareType == HardwareType.Cpu)
        {
            cpuName ??= hw.Name;
            foreach (var s in hw.Sensors)
            {
                try
                {
                    if (!s.Value.HasValue) continue;
                    if (s.SensorType == SensorType.Load && s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                        cpuLoad = s.Value.Value;
                    else if (s.SensorType == SensorType.Temperature && (!cpuTemp.HasValue || s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)))
                        cpuTemp = s.Value.Value;
                    else if (s.SensorType == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        cpuClock = Math.Max(cpuClock ?? 0, s.Value.Value);
                }
                catch { }
            }
        }
        else if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
        {
            double? thisLoad = null;
            double? thisTemp = null;
            double? thisClock = null;
            double? thisVramUsed = null;
            double? thisVramTotal = null;
            double? thisVramLoad = null;

            foreach (var s in hw.Sensors)
            {
                try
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
                catch { }
            }

            string vendor = hw.HardwareType switch
            {
                HardwareType.GpuNvidia => "NVIDIA",
                HardwareType.GpuAmd => "AMD",
                HardwareType.GpuIntel => "Intel",
                _ => "GPU"
            };

            bool isDiscrete = IsDiscreteGpu(hw.HardwareType, hw.Name, thisVramTotal);
            gpuAdapters.Add(new GpuAdapterSnapshot(
                hw.Name,
                vendor,
                isDiscrete,
                IsPrimary: false,
                thisLoad,
                thisTemp,
                thisClock,
                thisVramUsed,
                thisVramTotal,
                thisVramLoad));
        }

        foreach (var sub in hw.SubHardware)
        {
            UpdateHardwareRecursive(sub, ref cpuName, ref cpuLoad, ref cpuTemp, ref cpuClock, gpuAdapters);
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
