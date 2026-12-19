using System.Diagnostics;
using System.IO;
using System.Management;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed record ProcessResourceSnapshot(string Name, int ProcessId, double MemoryMb);

public sealed record SystemHealthIndicators(
    double? SystemDriveFreeGb = null,
    double? SystemDriveFreePercent = null,
    bool? DiskSmartHealthy = null,
    bool? IsOnBattery = null,
    int? BatteryPercent = null,
    double? GpuTemperatureCelsius = null,
    double? GpuLoadPercent = null,
    IReadOnlyList<ProcessResourceSnapshot>? TopMemoryProcesses = null);

public sealed class HealthScoreService
{
    public SystemHealthIndicators CollectIndicators(double? gpuTemp = null, double? gpuLoad = null)
    {
        double? freeGb = null;
        double? freePct = null;
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var drive = new DriveInfo(sysRoot);
            if (drive.IsReady && drive.TotalSize > 0)
            {
                freeGb = Math.Round(drive.AvailableFreeSpace / 1024d / 1024d / 1024d, 1);
                freePct = Math.Round((double)drive.AvailableFreeSpace / drive.TotalSize * 100.0, 1);
            }
        }
        catch { }

        bool? smartHealthy = null;
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Status FROM Win32_DiskDrive");
            bool anyChecked = false;
            bool allOk = true;
            foreach (ManagementObject obj in searcher.Get())
            {
                string? st = obj["Status"]?.ToString();
                if (!string.IsNullOrWhiteSpace(st))
                {
                    anyChecked = true;
                    if (!st.Equals("OK", StringComparison.OrdinalIgnoreCase))
                        allOk = false;
                }
            }
            if (anyChecked) smartHealthy = allOk;
        }
        catch { }

        bool? isOnBattery = null;
        int? batteryPct = null;
        try
        {
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if ((ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0
                && ps.BatteryLifePercent >= 0f && ps.BatteryLifePercent <= 1f)
            {
                isOnBattery = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
                batteryPct = (int)Math.Round(ps.BatteryLifePercent * 100f);
            }
        }
        catch { }

        var topProcesses = new List<ProcessResourceSnapshot>();
        try
        {
            var procs = Process.GetProcesses();
            topProcesses = procs
                .Select(p =>
                {
                    try { return new ProcessResourceSnapshot(p.ProcessName, p.Id, Math.Round(p.WorkingSet64 / 1024d / 1024d, 0)); }
                    catch { return null; }
                    finally { p.Dispose(); }
                })
                .Where(x => x != null)
                .Cast<ProcessResourceSnapshot>()
                .OrderByDescending(x => x.MemoryMb)
                .Take(3)
                .ToList();
        }
        catch { }

        return new SystemHealthIndicators(freeGb, freePct, smartHealthy, isOnBattery, batteryPct, gpuTemp, gpuLoad, topProcesses);
    }

    public HealthScoreReport Evaluate(
        MemorySnapshot memory,
        CleanupSummary cleanup,
        PowerPlanInfo? activePlan,
        double? cpuTemperatureCelsius,
        SystemHealthIndicators? indicators = null)
    {
        int score = 100;
        var recommendations = new List<HealthRecommendation>();
        var scoreNotes = new List<string>();

        // 1. Memória em Standby elevada (>= 1.5 GB ou >= 15% da RAM total)
        if (memory.TotalBytes > 0 && (memory.StandbyGb >= 1.5 || memory.StandbyPercent >= 15.0))
        {
            score -= 8;
            scoreNotes.Add("-8 pts: memória standby elevada");
            recommendations.Add(new HealthRecommendation(
                Id: "purge-standby-ram",
                Title: "Memória em standby",
                Description: "Libere memória reservada em cache sem encerrar seus aplicativos.",
                ImpactLabel: $"{memory.StandbyGb:F1} GB",
                Risk: RiskLevel.Low,
                ConfirmationDetail: $"A memória em standby ({memory.StandbyGb:F2} GB) será liberada. O Windows recompõe o cache automaticamente conforme necessário."));
        }

        // 2. Arquivos temporários acumulados (>= 250 MB)
        if (cleanup.TempMegabytes >= 250)
        {
            int penalty = cleanup.TempMegabytes >= 2048 ? 10 : 6;
            score -= penalty;
            scoreNotes.Add($"-{penalty} pts: arquivos temporários ({cleanup.FormattedSize})");
            recommendations.Add(new HealthRecommendation(
                Id: "clean-temp-files",
                Title: "Arquivos temporários",
                Description: "Remova arquivos temporários que não estão em uso pelo sistema.",
                ImpactLabel: cleanup.FormattedSize,
                Risk: RiskLevel.Low,
                ConfirmationDetail: $"Serão removidos até {cleanup.FileCount} arquivo(s) ({cleanup.FormattedSize}) das pastas temporárias. Documentos e downloads do usuário são preservados."));
        }

        // 3. Plano de energia em Economia de Energia (não sugere alterar se o notebook estiver na bateria!)
        bool runningOnBattery = indicators?.IsOnBattery == true;
        if (!runningOnBattery && activePlan != null && activePlan.Name.Contains("Economia", StringComparison.OrdinalIgnoreCase))
        {
            score -= 6;
            scoreNotes.Add("-6 pts: plano de energia restritivo na tomada");
            recommendations.Add(new HealthRecommendation(
                Id: "power-plan-review",
                Title: "Plano de energia restritivo",
                Description: $"O plano \"{activePlan.Name}\" pode limitar o clock máximo em jogos.",
                ImpactLabel: activePlan.Name,
                Risk: RiskLevel.Low,
                ConfirmationDetail: "Você pode alternar para um plano Equilibrado ou Alto Desempenho na aba Otimizar > Energia, com reversão em 1 clique."));
        }

        // 4. Alerta térmico de CPU (métrica indisponível não penaliza nem é tratada como 0°C)
        if (cpuTemperatureCelsius.HasValue && cpuTemperatureCelsius.Value >= 82.0)
        {
            score -= 12;
            scoreNotes.Add($"-12 pts: CPU a {cpuTemperatureCelsius.Value:F0} °C");
            recommendations.Add(new HealthRecommendation(
                Id: "thermal-warning",
                Title: "Temperatura elevada da CPU",
                Description: $"Leitura atual de {cpuTemperatureCelsius.Value:F0} °C detectada.",
                ImpactLabel: $"{cpuTemperatureCelsius.Value:F0} °C",
                Risk: RiskLevel.Medium,
                ConfirmationDetail: "Verifique curva de ventoinhas, fluxo de ar do gabinete ou processos em segundo plano consumindo CPU no Hardware Monitor."));
        }

        // 5. Alerta térmico de GPU (#6)
        if (indicators?.GpuTemperatureCelsius is double gpuTemp && gpuTemp >= 85.0)
        {
            score -= 10;
            scoreNotes.Add($"-10 pts: GPU a {gpuTemp:F0} °C");
            recommendations.Add(new HealthRecommendation(
                Id: "gpu-thermal-warning",
                Title: "Temperatura elevada da GPU",
                Description: $"A GPU está operando a {gpuTemp:F0} °C.",
                ImpactLabel: $"{gpuTemp:F0} °C",
                Risk: RiskLevel.Medium,
                ConfirmationDetail: "Verifique a ventilação do gabinete e a curva de ventoinhas da placa de vídeo no Hardware Monitor."));
        }

        // 6. Espaço livre crítico no disco do sistema (#6)
        if (indicators?.SystemDriveFreePercent is double freePct && indicators.SystemDriveFreeGb is double freeGb
            && (freePct < 10.0 || freeGb < 15.0))
        {
            score -= 10;
            scoreNotes.Add($"-10 pts: disco do sistema com {freeGb:F1} GB livres ({freePct:F0}%)");
            recommendations.Add(new HealthRecommendation(
                Id: "low-disk-space",
                Title: "Pouco espaço no disco do sistema",
                Description: $"Restam apenas {freeGb:F1} GB ({freePct:F0}%) livres na unidade do Windows.",
                ImpactLabel: $"{freeGb:F1} GB",
                Risk: RiskLevel.Medium,
                ConfirmationDetail: "Libere espaço removendo arquivos temporários, downloads antigos ou aplicativos não utilizados para evitar lentidão no sistema."));
        }

        // 7. Alerta de saúde SMART do disco (#6)
        if (indicators?.DiskSmartHealthy == false)
        {
            score -= 20;
            scoreNotes.Add("-20 pts: alerta de integridade/SMART de disco");
            recommendations.Add(new HealthRecommendation(
                Id: "disk-smart-warning",
                Title: "Alerta de saúde do disco (SMART)",
                Description: "O Windows reportou estado anormal em uma unidade de armazenamento.",
                ImpactLabel: "Crítico",
                Risk: RiskLevel.Advanced,
                ConfirmationDetail: "Faça backup imediato dos seus arquivos importantes e verifique o disco com ferramentas de diagnóstico do fabricante."));
        }

        score = Math.Clamp(score, 0, 100);

        string badge = score >= 85
            ? "Sistema saudável"
            : score >= 65
                ? "Otimizações disponíveis"
                : "Atenção recomendada";

        string headline = recommendations.Count == 0
            ? "Tudo em ordem."
            : "Pronto para otimizar.";

        string explanation = scoreNotes.Count == 0
            ? "Pontuação 100/100: nenhum problema detectado nos sensores disponíveis."
            : $"Base 100 pts ({string.Join(" · ", scoreNotes)}).";

        return new HealthScoreReport(score, badge, headline, recommendations, explanation);
    }
}
