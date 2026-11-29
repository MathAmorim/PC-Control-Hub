using PCControlHub.Models;
using PCControlHub.Services;
using Xunit;

namespace PCControlHub.Tests;

public sealed class CoreServicesTests
{
    [Fact]
    public void ParsePowerPlans_ExtractsDynamicPlansAndActiveFlag()
    {
        const string sampleOutput = """
            Existing Power Schemes (* Active)
            -----------------------------------
            Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Equilibrado) *
            Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Alto desempenho)
            Power Scheme GUID: a1841308-3541-4fab-bc81-f71556f20b4a  (Economia de energia)
            """;

        var plans = MaintenanceService.ParsePowerPlans(sampleOutput);

        Assert.Equal(3, plans.Count);
        Assert.True(plans[0].IsActive);
        Assert.Equal("Equilibrado", plans[0].Name);
        Assert.False(plans[1].IsActive);
        Assert.Equal("Alto desempenho", plans[1].Name);
    }

    [Fact]
    public void HealthScoreService_ReducesScoreWhenStandbyAndTempAreHigh()
    {
        var service = new HealthScoreService();
        var mem = new MemorySnapshot(
            TotalBytes: 16UL * 1024 * 1024 * 1024,
            AvailableBytes: 8UL * 1024 * 1024 * 1024,
            UsedBytes: 8UL * 1024 * 1024 * 1024,
            StandbyBytes: 3UL * 1024 * 1024 * 1024);

        var cleanup = new CleanupSummary(500L * 1024 * 1024, 120, new[] { "C:\\Temp" });
        var plan = new PowerPlanInfo(Guid.NewGuid(), "Economia de energia", true);

        var report = service.Evaluate(mem, cleanup, plan, cpuTemperatureCelsius: 85.0);

        Assert.True(report.Score < 80);
        Assert.Equal(4, report.Recommendations.Count);
    }

    [Fact]
    public void AuditLoggerService_PersistsAndMarksReverted()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new AuditLoggerService(tempDir);
            var entry = logger.RecordAction("Energia", "Alterar plano", "guid-1|Equilibrado", "guid-2|Alto", AuditRevertType.PowerPlan);

            Assert.True(entry.IsReversible);
            Assert.False(entry.IsReverted);

            logger.MarkReverted(entry.Id);
            var loaded = logger.GetEntries();

            Assert.Single(loaded);
            Assert.True(loaded[0].IsReverted);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Theory]
    [InlineData("0.1.0-beta.1", "0.1.0", true)]
    [InlineData("0.1.0-beta.1", "0.1.0-beta.2", true)]
    [InlineData("0.1.0", "0.2.0", true)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("1.2.0", "1.1.9", false)]
    public void UpdateService_ComparesSemanticVersionsCorrectly(string current, string latest, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsNewerVersion(current, latest));
    }

    [Fact]
    public void AppInfo_ExposesSemanticVersionFromCsproj()
    {
        Assert.Equal("0.2.0-beta.2", AppInfo.Version);
    }

    [Fact]
    public void UpdateService_DetectsNewerPrereleaseWhenCurrentIsBeta()
    {
        const string sampleReleases = """
            [
              { "tag_name": "v0.1.0-beta.2", "prerelease": true, "draft": false, "html_url": "https://github.com/example/r1" },
              { "tag_name": "v0.2.0-beta.1", "prerelease": true, "draft": false, "html_url": "https://github.com/example/r2" }
            ]
            """;

        var result = UpdateService.EvaluateReleasesJson(sampleReleases, "0.1.0-beta.2", includePrereleases: true);

        Assert.True(result.UpdateAvailable);
        Assert.Equal("0.2.0-beta.1", result.LatestVersion);
        Assert.Equal("https://github.com/example/r2", result.ReleaseUrl);
    }

    [Fact]
    public void UpdateService_IgnoresPrereleaseWhenOnlyStableSelected()
    {
        const string sampleReleases = """
            [
              { "tag_name": "v0.2.0-beta.1", "prerelease": true, "draft": false, "html_url": "https://github.com/example/r2" }
            ]
            """;

        var result = UpdateService.EvaluateReleasesJson(sampleReleases, "0.1.0", includePrereleases: false);

        Assert.False(result.UpdateAvailable);
        Assert.Null(result.LatestVersion);
    }

    [Fact]
    public void GameProfileService_BuildsAndExtractsAffinityMaskDynamically()
    {
        long mask = GameProfileService.BuildAffinityMask(new[] { 1, 2, 3, 99 }, totalLogicalCores: 8);
        var extracted = GameProfileService.ExtractSelectedCores(mask, totalLogicalCores: 8);

        Assert.Equal(0b0000_1110, mask);
        Assert.Equal(new[] { 1, 2, 3 }, extracted);
    }

    [Fact]
    public void NetworkDiagnosticsService_ComputesPingJitterAndPacketLoss()
    {
        var stats = NetworkDiagnosticsService.ComputeStats(new long?[] { 10, 14, null, 12 });

        Assert.Equal(4, stats.SentCount);
        Assert.Equal(3, stats.ReceivedCount);
        Assert.Equal(12.0, stats.AveragePingMs);
        Assert.Equal(3.0, stats.JitterMs);
        Assert.Equal(25.0, stats.PacketLossPercent);
    }

    [Fact]
    public void PackageCatalogService_ParsesInstalledWingetIds()
    {
        const string sample = """
            Nome               Id                         Versão   Origem
            ---------------------------------------------------------------
            Google Chrome      Google.Chrome              131.0    winget
            Discord            Discord.Discord            1.0.9    winget
            """;

        var ids = PackageCatalogService.ParseWingetInstalledIds(sample);

        Assert.Contains("Google.Chrome", ids);
        Assert.Contains("Discord.Discord", ids);
    }
}
