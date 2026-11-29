using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class HealthScoreService
{
    public HealthScoreReport Evaluate(
        MemorySnapshot memory,
        CleanupSummary cleanup,
        PowerPlanInfo? activePlan,
        double? cpuTemperatureCelsius)
    {
        int score = 100;
        var recommendations = new List<HealthRecommendation>();

        // 1. Memória em Standby elevada (>= 1.5 GB ou >= 15% da RAM total)
        if (memory.TotalBytes > 0 && (memory.StandbyGb >= 1.5 || memory.StandbyPercent >= 15.0))
        {
            score -= 8;
            recommendations.Add(new HealthRecommendation(
                Id: "purge-standby-ram",
                Title: "Memória em standby",
                Description: "Libere memória reservada em cache sem encerrar seus aplicativos.",
                ImpactLabel: $"{memory.StandbyGb:F1} GB",
                Risk: RiskLevel.Low,
                ConfirmationDetail: $"A lista de memória standby ({memory.StandbyGb:F2} GB) será esvaziada via API nativa do Windows. O sistema recompõe o cache automaticamente conforme necessário."));
        }

        // 2. Arquivos temporários acumulados (>= 250 MB)
        if (cleanup.TempMegabytes >= 250)
        {
            int penalty = cleanup.TempMegabytes >= 2048 ? 10 : 6;
            score -= penalty;
            recommendations.Add(new HealthRecommendation(
                Id: "clean-temp-files",
                Title: "Arquivos temporários",
                Description: "Remova arquivos temporários que não estão em uso pelo sistema.",
                ImpactLabel: cleanup.FormattedSize,
                Risk: RiskLevel.Low,
                ConfirmationDetail: $"Serão removidos até {cleanup.FileCount} arquivo(s) ({cleanup.FormattedSize}) das pastas temporárias. Documentos e downloads do usuário são preservados."));
        }

        // 3. Plano de energia em Economia de Energia
        if (activePlan != null && activePlan.Name.Contains("Economia", StringComparison.OrdinalIgnoreCase))
        {
            score -= 6;
            recommendations.Add(new HealthRecommendation(
                Id: "power-plan-review",
                Title: "Plano de energia restritivo",
                Description: $"O plano \"{activePlan.Name}\" pode limitar o clock máximo em jogos.",
                ImpactLabel: activePlan.Name,
                Risk: RiskLevel.Low,
                ConfirmationDetail: "Você pode alternar para um plano Equilibrado ou Alto Desempenho na aba Otimizar > Manutenção Windows, com reversão em 1 clique."));
        }

        // 4. Alerta térmico de CPU
        if (cpuTemperatureCelsius.HasValue && cpuTemperatureCelsius.Value >= 82.0)
        {
            score -= 12;
            recommendations.Add(new HealthRecommendation(
                Id: "thermal-warning",
                Title: "Temperatura elevada da CPU",
                Description: $"Leitura atual de {cpuTemperatureCelsius.Value:F0} °C detectada.",
                ImpactLabel: $"{cpuTemperatureCelsius.Value:F0} °C",
                Risk: RiskLevel.Medium,
                ConfirmationDetail: "Verifique curva de ventoinhas, fluxo de ar do gabinete ou processos em segundo plano consumindo CPU no Hardware Monitor."));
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

        return new HealthScoreReport(score, badge, headline, recommendations);
    }
}
