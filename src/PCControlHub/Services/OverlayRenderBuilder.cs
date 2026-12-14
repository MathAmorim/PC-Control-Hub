using System.Globalization;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed record OverlaySectionRenderData(
    OverlaySectionId Id,
    string Header,
    string ColorHex,
    string ValueSummary);

public static class OverlayRenderBuilder
{
    public static IReadOnlyList<OverlaySectionRenderData> Build(
        OverlaySettings settings,
        FrameMetricsSnapshot? frameStats,
        double cpuLoad,
        double cpuPeakLoad,
        double? cpuTemp,
        double? cpuClockGhz,
        double? cpuPeakClockGhz,
        double gpuLoad,
        double? gpuTemp,
        double? gpuVramUsedGb,
        double? gpuVramTotalGb,
        double? gpuVramPercent,
        MemorySnapshot memory,
        bool useZeroFpsPlaceholder = false)
    {
        var sections = new List<OverlaySectionRenderData>();
        var order = settings.SectionOrder is { Count: > 0 }
            ? settings.SectionOrder
            : new List<OverlaySectionId> { OverlaySectionId.Fps, OverlaySectionId.Cpu, OverlaySectionId.Gpu, OverlaySectionId.Ram };

        foreach (var sectionId in order.Distinct())
        {
            switch (sectionId)
            {
                case OverlaySectionId.Fps when settings.ShowFps:
                    sections.Add(BuildFpsSection(settings, frameStats, useZeroFpsPlaceholder));
                    break;
                case OverlaySectionId.Cpu when settings.ShowCpu:
                    sections.Add(BuildCpuSection(settings, cpuLoad, cpuPeakLoad, cpuTemp, cpuClockGhz, cpuPeakClockGhz));
                    break;
                case OverlaySectionId.Gpu when settings.ShowGpu:
                    sections.Add(BuildGpuSection(settings, gpuLoad, gpuTemp, gpuVramUsedGb, gpuVramTotalGb, gpuVramPercent));
                    break;
                case OverlaySectionId.Ram when settings.ShowRam:
                    sections.Add(BuildRamSection(settings, memory));
                    break;
            }
        }

        return sections;
    }

    private static OverlaySectionRenderData BuildFpsSection(OverlaySettings s, FrameMetricsSnapshot? f, bool useZeroFpsPlaceholder)
    {
        var effective = f ?? (useZeroFpsPlaceholder
            ? new FrameMetricsSnapshot(0, Fps: 0, FrameTimeMs: 0, Low1Fps: 0, MinFps: 0, MaxFps: 0)
            : null);

        var parts = new List<string>();
        if (effective == null)
        {
            parts.Add("—");
        }
        else
        {
            parts.Add(effective.Fps.ToString("F0", CultureInfo.InvariantCulture));
            if (s.ShowLow1Fps)
                parts.Add($"1%:{effective.Low1Fps:F0}");
            if (s.ShowMinMaxFps)
                parts.Add($"↓{effective.MinFps:F0} ↑{effective.MaxFps:F0}");
            if (s.ShowFrametime)
                parts.Add($"{effective.FrameTimeMs.ToString("F1", CultureInfo.InvariantCulture)}ms");
        }

        return new OverlaySectionRenderData(OverlaySectionId.Fps, "FPS", s.FpsColorHex, string.Join(" ", parts));
    }

    private static OverlaySectionRenderData BuildCpuSection(
        OverlaySettings s,
        double load,
        double peakLoad,
        double? temp,
        double? clockGhz,
        double? peakClockGhz)
    {
        var parts = new List<string>();
        if (s.ShowCpuLoad)
        {
            parts.Add(s.ShowCpuPeakLoad
                ? $"{load:F0}%/↑{peakLoad:F0}%"
                : $"{load:F0}%");
        }
        if (s.ShowCpuTemp && temp.HasValue)
            parts.Add($"{temp.Value:F0}°C");

        if (s.ShowCpuClock && clockGhz.HasValue)
        {
            string clk = clockGhz.Value.ToString("F2", CultureInfo.InvariantCulture);
            if (s.ShowCpuPeakClock && peakClockGhz.HasValue)
                parts.Add($"{clk}/↑{peakClockGhz.Value.ToString("F2", CultureInfo.InvariantCulture)} GHz");
            else
                parts.Add($"{clk} GHz");
        }

        string text = parts.Count > 0 ? string.Join(" ", parts) : "—";
        return new OverlaySectionRenderData(OverlaySectionId.Cpu, "CPU", s.CpuColorHex, text);
    }

    private static OverlaySectionRenderData BuildGpuSection(
        OverlaySettings s,
        double load,
        double? temp,
        double? vramUsedGb,
        double? vramTotalGb,
        double? vramPercent)
    {
        var parts = new List<string>();
        if (s.ShowGpuLoad)
            parts.Add($"{load:F0}%");
        if (s.ShowGpuTemp && temp.HasValue)
            parts.Add($"{temp.Value:F0}°C");
        if (s.ShowGpuVram)
        {
            if (s.VramDisplayUnit == OverlayMemoryUnit.Percent)
            {
                if (vramPercent.HasValue)
                    parts.Add($"VRAM {vramPercent.Value:F0}%");
            }
            else if (s.VramDisplayUnit == OverlayMemoryUnit.UsedGigabytes)
            {
                if (vramUsedGb.HasValue)
                    parts.Add($"{vramUsedGb.Value.ToString("F1", CultureInfo.InvariantCulture)} GB");
            }
            else if (vramUsedGb.HasValue && vramTotalGb.HasValue && vramTotalGb.Value > 0)
            {
                parts.Add($"{vramUsedGb.Value.ToString("F1", CultureInfo.InvariantCulture)}/{vramTotalGb.Value.ToString("F1", CultureInfo.InvariantCulture)} GB");
            }
            else if (vramUsedGb.HasValue)
            {
                parts.Add($"{vramUsedGb.Value.ToString("F1", CultureInfo.InvariantCulture)} GB");
            }
        }

        string text = parts.Count > 0 ? string.Join(" ", parts) : "—";
        return new OverlaySectionRenderData(OverlaySectionId.Gpu, "GPU", s.GpuColorHex, text);
    }

    private static OverlaySectionRenderData BuildRamSection(OverlaySettings s, MemorySnapshot mem)
    {
        string text;
        if (mem.TotalBytes == 0)
        {
            text = "—";
        }
        else if (s.RamDisplayUnit == OverlayMemoryUnit.Percent)
        {
            text = $"{mem.UsedPercent:F0}%";
        }
        else if (s.RamDisplayUnit == OverlayMemoryUnit.UsedGigabytes)
        {
            text = $"{mem.UsedGb.ToString("F1", CultureInfo.InvariantCulture)} GB";
        }
        else
        {
            text = $"{mem.UsedGb.ToString("F1", CultureInfo.InvariantCulture)}/{mem.TotalGb.ToString("F1", CultureInfo.InvariantCulture)} GB";
        }

        return new OverlaySectionRenderData(OverlaySectionId.Ram, "RAM", s.RamColorHex, text);
    }
}
