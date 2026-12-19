namespace PCControlHub.Models;

public enum OverlayLayoutMode
{
    HorizontalStrip,
    VerticalList
}

public enum OverlayMemoryUnit
{
    Gigabytes = 0,
    Percent = 1,
    UsedGigabytes = 2
}

public enum OverlaySectionId
{
    Fps,
    Cpu,
    Gpu,
    Ram
}

public sealed class OverlaySettings
{
    public bool IsEnabled { get; set; }
    public OverlayLayoutMode LayoutMode { get; set; } = OverlayLayoutMode.HorizontalStrip;
    public int CornerIndex { get; set; } = 0; // 0=TL, 1=TR, 2=BL, 3=BR
    public double MarginX { get; set; } = 8;
    public double MarginY { get; set; } = 8;
    public double FontSize { get; set; } = 12.5;
    public double BackgroundOpacity { get; set; } = 0.78; // 0.0 a 1.0
    public double OverallOpacity { get; set; } = 1.0; // 0.2 a 1.0
    public int RefreshIntervalMs { get; set; } = 1000;
    public string HotkeyName { get; set; } = "Alt+O";

    public List<OverlaySectionId> SectionOrder { get; set; } = new()
    {
        OverlaySectionId.Fps,
        OverlaySectionId.Cpu,
        OverlaySectionId.Gpu,
        OverlaySectionId.Ram
    };

    // FPS sub-métricas
    public bool ShowFps { get; set; } = true;
    public bool ShowLow1Fps { get; set; } = true;
    public bool ShowMinMaxFps { get; set; } = true;
    public bool ShowFrametime { get; set; } = false;

    // CPU sub-métricas
    public bool ShowCpu { get; set; } = true;
    public bool ShowCpuLoad { get; set; } = true;
    public bool ShowCpuPeakLoad { get; set; } = true;
    public bool ShowCpuTemp { get; set; } = true;
    public bool ShowCpuClock { get; set; } = true;
    public bool ShowCpuPeakClock { get; set; } = true;

    // GPU sub-métricas
    public bool ShowGpu { get; set; } = true;
    public bool ShowGpuLoad { get; set; } = true;
    public bool ShowGpuTemp { get; set; } = true;
    public bool ShowGpuVram { get; set; } = true;
    public OverlayMemoryUnit VramDisplayUnit { get; set; } = OverlayMemoryUnit.Gigabytes;

    // RAM sub-métricas
    public bool ShowRam { get; set; } = true;
    public OverlayMemoryUnit RamDisplayUnit { get; set; } = OverlayMemoryUnit.Gigabytes;

    // Cores hex por grupo
    public string FpsColorHex { get; set; } = "#E38B8B";
    public string CpuColorHex { get; set; } = "#E4BD76";
    public string GpuColorHex { get; set; } = "#82C99B";
    public string RamColorHex { get; set; } = "#C084FC";

    public OverlaySettings Clone() => new()
    {
        IsEnabled = IsEnabled,
        LayoutMode = LayoutMode,
        CornerIndex = CornerIndex,
        MarginX = MarginX,
        MarginY = MarginY,
        FontSize = FontSize,
        BackgroundOpacity = BackgroundOpacity,
        OverallOpacity = OverallOpacity,
        RefreshIntervalMs = RefreshIntervalMs,
        HotkeyName = HotkeyName,
        SectionOrder = new List<OverlaySectionId>(SectionOrder),
        ShowFps = ShowFps,
        ShowLow1Fps = ShowLow1Fps,
        ShowMinMaxFps = ShowMinMaxFps,
        ShowFrametime = ShowFrametime,
        ShowCpu = ShowCpu,
        ShowCpuLoad = ShowCpuLoad,
        ShowCpuPeakLoad = ShowCpuPeakLoad,
        ShowCpuTemp = ShowCpuTemp,
        ShowCpuClock = ShowCpuClock,
        ShowCpuPeakClock = ShowCpuPeakClock,
        ShowGpu = ShowGpu,
        ShowGpuLoad = ShowGpuLoad,
        ShowGpuTemp = ShowGpuTemp,
        ShowGpuVram = ShowGpuVram,
        VramDisplayUnit = VramDisplayUnit,
        ShowRam = ShowRam,
        RamDisplayUnit = RamDisplayUnit,
        FpsColorHex = FpsColorHex,
        CpuColorHex = CpuColorHex,
        GpuColorHex = GpuColorHex,
        RamColorHex = RamColorHex
    };
}
