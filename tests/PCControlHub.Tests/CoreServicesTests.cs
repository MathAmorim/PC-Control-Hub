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
        Assert.Equal("2.1.0-beta2", AppInfo.Version);
    }

    [Fact]
    public void AppErrorCatalog_CoversEveryErrorCodeWithUniqueFormattedIds()
    {
        var allEnumValues = Enum.GetValues<AppErrorCode>();
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var code in allEnumValues)
        {
            var desc = AppErrorCatalog.Get(code);
            Assert.Matches(@"^PCH-\d{4}$", desc.Code);
            Assert.True(seenCodes.Add(desc.Code), $"Código duplicado: {desc.Code}");

            string formatted = AppErrorCatalog.FormatMessage(code, "detalhe");
            Assert.StartsWith($"[{desc.Code}]", formatted);
            Assert.Contains("detalhe", formatted);
        }
    }

    [Fact]
    public void AutoStartService_BuildsQuotedRunCommandWithOptionalMinimizedFlag()
    {
        Assert.Equal(
            "\"C:\\Program Files\\PCControlHub\\PCControlHub.exe\"",
            AutoStartService.BuildRunCommand(@"C:\Program Files\PCControlHub\PCControlHub.exe", startMinimized: false));
        Assert.Equal(
            "\"C:\\Program Files\\PCControlHub\\PCControlHub.exe\" --minimized",
            AutoStartService.BuildRunCommand(@"C:\Program Files\PCControlHub\PCControlHub.exe", startMinimized: true));
    }

    [Fact]
    public void MaintenanceService_SelectsUnicodeForSfcAndOemForOtherConsoleTools()
    {
        Assert.Equal(System.Text.Encoding.Unicode, MaintenanceService.GetConsoleOutputEncoding("sfc.exe"));
        Assert.NotEqual(System.Text.Encoding.UTF8, MaintenanceService.GetConsoleOutputEncoding("ipconfig.exe"));
    }

    [Fact]
    public void GlobalHotkeyService_ParsesCustomHotkeys()
    {
        var (m1, k1) = GlobalHotkeyService.ParseHotkey("F10");
        var (m2, k2) = GlobalHotkeyService.ParseHotkey("Ctrl+Shift+O");

        Assert.Equal(0u, m1);
        Assert.Equal(0x79u, k1);
        Assert.Equal(0x0006u, m2);
        Assert.Equal(0x4Fu, k2);
    }

    [Fact]
    public void OverlayRenderBuilder_RespectsSubMetricsAndMemoryUnitsWithoutPlaceholders()
    {
        var settings = new OverlaySettings
        {
            ShowFps = true,
            ShowLow1Fps = true,
            ShowMinMaxFps = true,
            ShowFrametime = false,
            ShowGpuVram = true,
            VramDisplayUnit = OverlayMemoryUnit.Percent,
            RamDisplayUnit = OverlayMemoryUnit.Gigabytes
        };

        var frame = new FrameMetricsSnapshot(1, Fps: 80, FrameTimeMs: 12.5, Low1Fps: 50, MinFps: 45, MaxFps: 166);
        var mem = new MemorySnapshot(
            TotalBytes: 16UL * 1024 * 1024 * 1024,
            AvailableBytes: 4UL * 1024 * 1024 * 1024,
            UsedBytes: 12UL * 1024 * 1024 * 1024,
            StandbyBytes: 0);

        var sections = OverlayRenderBuilder.Build(
            settings, frame, 35, 44, 88, 3.45, 3.46, 71, 69, 1.0, 4.0, 25, mem);

        Assert.Equal(4, sections.Count);
        Assert.Contains("1%:50", sections[0].ValueSummary);
        Assert.Contains("↓45 ↑166", sections[0].ValueSummary);
        Assert.DoesNotContain("ms", sections[0].ValueSummary);
        Assert.Contains("VRAM 25%", sections[2].ValueSummary);
        Assert.Contains("12.0/16.0 GB", sections[3].ValueSummary);
    }

    [Fact]
    public void OverlayRenderBuilder_UsesZeroFpsPlaceholderOnlyWhenRequested()
    {
        var settings = new OverlaySettings
        {
            ShowFps = true,
            ShowLow1Fps = true,
            ShowMinMaxFps = true,
            ShowFrametime = true,
            ShowCpu = false,
            ShowGpu = false,
            ShowRam = false
        };
        var mem = new MemorySnapshot(0, 0, 0, 0);

        var live = OverlayRenderBuilder.Build(settings, null, 0, 0, null, null, null, 0, null, null, null, null, mem, useZeroFpsPlaceholder: false);
        var preview = OverlayRenderBuilder.Build(settings, null, 0, 0, null, null, null, 0, null, null, null, null, mem, useZeroFpsPlaceholder: true);

        Assert.Equal("—", live[0].ValueSummary);
        Assert.Equal("0 1%:0 ↓0 ↑0 0.0ms", preview[0].ValueSummary);
    }

    [Fact]
    public void OverlayRenderBuilder_SupportsUsedGigabytesUnitWithoutTotal()
    {
        var settings = new OverlaySettings
        {
            ShowFps = false,
            ShowCpu = false,
            ShowGpu = true,
            ShowGpuLoad = false,
            ShowGpuTemp = true,
            ShowGpuVram = true,
            VramDisplayUnit = OverlayMemoryUnit.UsedGigabytes,
            ShowRam = true,
            RamDisplayUnit = OverlayMemoryUnit.UsedGigabytes
        };
        var mem = new MemorySnapshot(
            TotalBytes: 16UL * 1024 * 1024 * 1024,
            AvailableBytes: 4UL * 1024 * 1024 * 1024,
            UsedBytes: 12UL * 1024 * 1024 * 1024,
            StandbyBytes: 0);

        var sections = OverlayRenderBuilder.Build(settings, null, 0, 0, null, null, null, 0, 67, 1.8, 4.0, 45, mem);

        Assert.Equal(2, sections.Count);
        Assert.Equal("67°C 1.8 GB", sections[0].ValueSummary);
        Assert.Equal("12.0 GB", sections[1].ValueSummary);
    }

    [Fact]
    public void AppSettingsService_PersistsOverlayAndTrayPreferences()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var svc = new AppSettingsService(tempDir);
            var data = new AppSettingsData
            {
                MinimizeToTrayOnClose = false,
                StartMinimizedToTray = true,
                Overlay = new OverlaySettings
                {
                    IsEnabled = true,
                    LayoutMode = OverlayLayoutMode.VerticalList,
                    HotkeyName = "F10",
                    RamDisplayUnit = OverlayMemoryUnit.Percent
                }
            };

            svc.Save(data);
            var loaded = svc.Load();

            Assert.False(loaded.MinimizeToTrayOnClose);
            Assert.True(loaded.StartMinimizedToTray);
            Assert.True(loaded.Overlay.IsEnabled);
            Assert.True(loaded.Overlay.Clone().IsEnabled);
            Assert.Equal(OverlayLayoutMode.VerticalList, loaded.Overlay.LayoutMode);
            Assert.Equal("F10", loaded.Overlay.HotkeyName);
            Assert.Equal(OverlayMemoryUnit.Percent, loaded.Overlay.RamDisplayUnit);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PackageCatalogService_ParsesWingetSearchResults()
    {
        const string sampleSearch = """
            Nome               Id                         Versão   Origem
            ---------------------------------------------------------------
            Notepad++          Notepad++.Notepad++        8.7.5    winget
            OBS Studio         OBSProject.OBSStudio       31.0.0   winget
            """;

        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OBSProject.OBSStudio" };
        var results = PackageCatalogService.ParseWingetSearchResults(sampleSearch, installed);

        Assert.Equal(2, results.Count);
        Assert.Equal("Notepad++.Notepad++", results[0].Id);
        Assert.False(results[0].IsInstalled);
        Assert.Equal("OBSProject.OBSStudio", results[1].Id);
        Assert.True(results[1].IsInstalled);
    }

    [Fact]
    public void FrameMonitorService_ComputesFpsFrametimeAndLow1()
    {
        var timestamps = new double[] { 0, 16.6, 33.3, 50.0, 66.6, 100.0, 116.6, 133.3 };
        var stats = FrameMonitorService.ComputeFrameStats(1234, timestamps);

        Assert.NotNull(stats);
        Assert.True(stats!.Fps > 40);
        Assert.True(stats.FrameTimeMs > 0);
        Assert.True(stats.Low1Fps <= stats.Fps);
    }

    [Fact]
    public void SpeedTestService_CalculatesMbpsCorrectly()
    {
        // 12.5 MB em 1 segundo = 100 Mbps
        double mbps = SpeedTestService.CalculateMbps(12_500_000, 1.0);
        Assert.Equal(100.0, mbps);
    }

    [Fact]
    public void ProfileExportService_RoundTripsPchBinaryAndRejectsPlainJson()
    {
        var settings = new AppSettingsData { IncludeBetaUpdates = true };
        var profiles = new[] { new GameProfile { Name = "Valorant", ExecutableName = "VALORANT.exe" } };
        var installed = new[] { new InstalledAppRecord { Id = "Notepad++.Notepad++", Name = "Notepad++" } };
        var ignored = new[] { "Discord.Discord" };

        byte[] encoded = ProfileExportService.EncodeBundle(settings, profiles, installed, ignored);
        Assert.True(PchFileCodec.HasValidHeader(encoded));

        var restored = ProfileExportService.DecodeBundle(encoded);
        Assert.NotNull(restored);
        Assert.True(restored!.Settings.IncludeBetaUpdates);
        Assert.Single(restored.GameProfiles);
        Assert.Equal("Valorant", restored.GameProfiles[0].Name);
        Assert.Single(restored.InstalledApps);
        Assert.Contains("Discord.Discord", restored.IgnoredUpdateAppIds);

        // JSON puro deve ser rejeitado (sem compatibilidade legada)
        byte[] plainJson = System.Text.Encoding.UTF8.GetBytes("{\"AppVersion\":\"1.1.1\"}");
        Assert.Null(ProfileExportService.DecodeBundle(plainJson));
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

    [Fact]
    public void PackageCatalogService_PersistsInstalledHistoryIncludingNonDefaultApps()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-apps-history-" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new AuditLoggerService(tempDir);
            var service = new PackageCatalogService(logger, tempDir);

            service.RecordInstalledPackage(new CatalogPackageItem
            {
                Id = "Google.Chrome",
                Name = "Google Chrome",
                Category = "Navegadores"
            });
            service.RecordInstalledPackage(new CatalogPackageItem
            {
                Id = "Notepad++.Notepad++",
                Name = "Notepad++",
                Category = "winget"
            });

            // Reinstalar mesmo pacote não deve duplicar
            service.RecordInstalledPackage(new CatalogPackageItem
            {
                Id = "Notepad++.Notepad++",
                Name = "Notepad++",
                Category = "winget"
            }, installedVersion: "8.7.5");

            var reloaded = new PackageCatalogService(logger, tempDir).GetHistoryItems();

            Assert.Equal(2, reloaded.Count);
            var notepad = Assert.Single(reloaded, r => r.Id == "Notepad++.Notepad++");
            Assert.False(notepad.IsFromDefaultCatalog);
            Assert.Equal("Busca", notepad.OriginLabel);
            Assert.Equal("8.7.5", notepad.InstalledVersion);

            var chrome = Assert.Single(reloaded, r => r.Id == "Google.Chrome");
            Assert.True(chrome.IsFromDefaultCatalog);
            Assert.Equal("Catálogo", chrome.OriginLabel);

            Assert.True(service.RemoveFromHistory("Notepad++.Notepad++"));
            Assert.Single(service.GetHistoryItems());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PackageCatalogService_SeedsHistoryFromAuditLogWhenHistoryFileMissing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-apps-seed-" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new AuditLoggerService(tempDir);
            logger.RecordAction("Apps (winget)", "Instalado Notepad++", newValue: "Notepad++.Notepad++");
            logger.RecordAction("Apps (winget)", "Instalado Git", newValue: "Git.Git");

            var service = new PackageCatalogService(logger, tempDir);
            var items = service.GetHistoryItems();

            Assert.Equal(2, items.Count);
            Assert.Contains(items, i => i.Id == "Notepad++.Notepad++" && !i.IsFromDefaultCatalog);
            Assert.Contains(items, i => i.Id == "Git.Git" && i.IsFromDefaultCatalog);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PackageCatalogService_ParsesWingetUpgradeResultsWithAlignedColumnsAndSpinner()
    {
        const string sampleUpgrade =
            "-\r\\\rNome                    ID                          Versão          Disponível    Origem\r\n" +
            "----------------------------------------------------------------------------------------\r\n" +
            "Epic Games Launcher     EpicGames.EpicGamesLauncher 0.134.0         1.3.210.0     winget\r\n" +
            "Rockstar Games Launcher RockstarGames.Launcher      1.0.110.3150    1.0.111.3202  winget\r\n" +
            "Ubisoft Connect         Ubisoft.Connect             < 175.4.0.13459 175.4.0.13459 winget\r\n" +
            "3 atualizações disponíveis.\r\n";

        var upgrades = PackageCatalogService.ParseWingetUpgradeResults(sampleUpgrade);

        Assert.Equal(3, upgrades.Count);
        Assert.Equal("EpicGames.EpicGamesLauncher", upgrades[0].Id);
        Assert.Equal("0.134.0", upgrades[0].InstalledVersion);
        Assert.Equal("1.3.210.0", upgrades[0].AvailableVersion);

        Assert.Equal("RockstarGames.Launcher", upgrades[1].Id);
        Assert.Equal("1.0.111.3202", upgrades[1].AvailableVersion);

        Assert.Equal("Ubisoft.Connect", upgrades[2].Id);
        Assert.Equal("< 175.4.0.13459", upgrades[2].InstalledVersion);
        Assert.Equal("175.4.0.13459", upgrades[2].AvailableVersion);
    }

    [Fact]
    public void PackageCatalogService_MatchesExactAndTruncatedUpgradeIds()
    {
        var upgrades = new[]
        {
            new WingetUpgradeEntry("OBS Studio", "OBSProject.OBSStudio", "33.0.1", "33.0.3"),
            new WingetUpgradeEntry("K-Lite", "CodecGuide.K-LiteCodecPack…", "18.0", "18.5")
        };

        var exact = PackageCatalogService.MatchUpgradeForPackage("obsproject.obsstudio", upgrades);
        var truncated = PackageCatalogService.MatchUpgradeForPackage("CodecGuide.K-LiteCodecPack.Standard", upgrades);
        var none = PackageCatalogService.MatchUpgradeForPackage("Git.Git", upgrades);

        Assert.NotNull(exact);
        Assert.Equal("33.0.3", exact!.AvailableVersion);
        Assert.NotNull(truncated);
        Assert.Equal("18.5", truncated!.AvailableVersion);
        Assert.Null(none);
    }

    [Fact]
    public void PackageCatalogService_ParsesWingetInstalledVersions()
    {
        const string sampleList =
            "Nome               Id                         Versão   Origem\n" +
            "---------------------------------------------------------------\n" +
            "Google Chrome      Google.Chrome              131.0    winget\n" +
            "Notepad++          Notepad++.Notepad++        8.7.5    winget\n";

        var versions = PackageCatalogService.ParseWingetInstalledVersions(sampleList);

        Assert.Equal("131.0", versions["Google.Chrome"]);
        Assert.Equal("8.7.5", versions["Notepad++.Notepad++"]);
    }

    [Fact]
    public void PchFileCodec_RejectsTamperedPayloadAndPlainJson()
    {
        var original = new AppDataVault
        {
            Settings = new AppSettingsData { MinimizeToTrayOnClose = false },
            IgnoredUpdateAppIds = new List<string> { "Git.Git" }
        };

        byte[] encoded = PchFileCodec.Encode(original);
        Assert.True(PchFileCodec.HasValidHeader(encoded));

        var decoded = PchFileCodec.Decode<AppDataVault>(encoded);
        Assert.NotNull(decoded);
        Assert.False(decoded!.Settings.MinimizeToTrayOnClose);
        Assert.Contains("Git.Git", decoded.IgnoredUpdateAppIds);

        // Adulterar 1 byte deve falhar na autenticação AES-GCM
        encoded[^1] ^= 0xFF;
        Assert.Null(PchFileCodec.Decode<AppDataVault>(encoded));
    }

    [Fact]
    public void AppDataStore_PersistsUnifiedPchVaultAndIgnoresLegacyJsonFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-vault-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            // Arquivos JSON legados não devem ser carregados
            File.WriteAllText(Path.Combine(tempDir, "settings.json"), "{\"MinimizeToTrayOnClose\":false}");

            var store = new AppDataStore(tempDir);
            Assert.True(store.Read(v => v.Settings.MinimizeToTrayOnClose));

            store.Update(v =>
            {
                v.Settings.MinimizeToTrayOnClose = false;
                v.GameProfiles.Add(new GameProfile { Name = "CS2", ExecutableName = "cs2.exe" });
                v.InstalledApps.Add(new InstalledAppRecord { Id = "Git.Git", Name = "Git", IsFromDefaultCatalog = true });
                v.IgnoredUpdateAppIds.Add("Discord.Discord");
            });

            string vaultPath = Path.Combine(tempDir, AppDataStore.VaultFileName);
            Assert.True(File.Exists(vaultPath));
            Assert.True(PchFileCodec.HasValidHeader(File.ReadAllBytes(vaultPath)));

            var reloaded = new AppDataStore(tempDir);
            Assert.False(reloaded.Read(v => v.Settings.MinimizeToTrayOnClose));
            Assert.Single(reloaded.Read(v => v.GameProfiles));
            Assert.Single(reloaded.Read(v => v.InstalledApps));
            Assert.Contains("Discord.Discord", reloaded.Read(v => v.IgnoredUpdateAppIds));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void PackageCatalogService_MergesExternalSystemAppsAndRespectsIgnoredList()
    {
        var history = new[]
        {
            new InstalledAppRecord { Id = "Google.Chrome", Name = "Google Chrome", IsFromDefaultCatalog = true }
        };
        var systemApps = new[]
        {
            new WingetInstalledAppEntry("Google Chrome", "Google.Chrome", "131.0"),
            new WingetInstalledAppEntry("Spotify", "Spotify.Spotify", "1.2.50")
        };
        var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Spotify.Spotify" };

        var merged = PackageCatalogService.MergeInstalledApps(history, systemApps, ignored);

        Assert.Equal(2, merged.Count);
        var chrome = Assert.Single(merged, m => m.Id == "Google.Chrome");
        Assert.Equal(AppInstallOrigin.Catalog, chrome.Origin);
        Assert.True(chrome.IsInstalledByApp);
        Assert.False(chrome.IsUpdateIgnored);

        var spotify = Assert.Single(merged, m => m.Id == "Spotify.Spotify");
        Assert.Equal(AppInstallOrigin.External, spotify.Origin);
        Assert.False(spotify.IsInstalledByApp);
        Assert.True(spotify.IsUpdateIgnored);
        Assert.Equal("No sistema", spotify.OriginLabel);
    }

    [Fact]
    public void PackageCatalogService_FilterIgnoredUpgradesExcludesIgnoredFromCheckup()
    {
        var upgrades = new[]
        {
            new WingetUpgradeEntry("Git", "Git.Git", "2.56.0", "2.56.1"),
            new WingetUpgradeEntry("OBS Studio", "OBSProject.OBSStudio", "33.0.1", "33.0.3")
        };
        var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Git.Git" };

        var filtered = PackageCatalogService.FilterIgnoredUpgrades(upgrades, ignored);

        var remaining = Assert.Single(filtered);
        Assert.Equal("OBSProject.OBSStudio", remaining.Id);
    }

    [Fact]
    public void InstallerVerificationService_AcceptsValidSha256AndRejectsTamperedOrUnsignedWhenRequired()
    {
        string sourcePe = Path.Combine(AppContext.BaseDirectory, "PCControlHub.exe");
        Assert.True(File.Exists(sourcePe), $"Executável PE de referência não encontrado: {sourcePe}");

        string tempFile = Path.Combine(Path.GetTempPath(), $"PCControlHub-Setup-v1.2.1-test-{Guid.NewGuid():N}.exe");
        try
        {
            byte[] payload = File.ReadAllBytes(sourcePe);
            File.WriteAllBytes(tempFile, payload);
            string fileName = Path.GetFileName(tempFile);
            string validHash = InstallerVerificationService.ComputeFileSha256(tempFile);
            string checksums = $"{validHash}  {fileName}\n";

            // 1. Executável PE íntegro com SHA-256 válido
            var ok = InstallerVerificationService.VerifyInstaller(tempFile, fileName, checksums, requireSignature: false);
            Assert.True(ok.IsValid, ok.Message);
            Assert.Equal(validHash, ok.ComputedSha256);

            // 2. Exigindo assinatura Authenticode em binário não assinado deve falhar
            var noSig = InstallerVerificationService.VerifyInstaller(tempFile, fileName, checksums, requireSignature: true);
            Assert.False(noSig.IsValid);

            // 3. Manifesto sem entrada para o arquivo deve falhar
            var missingEntry = InstallerVerificationService.VerifyInstaller(tempFile, fileName, $"{validHash}  outro-arquivo.exe");
            Assert.False(missingEntry.IsValid);

            // 4. Artefato adulterado (1 byte modificado) deve falhar na verificação SHA-256
            payload[^1] ^= 0xFF;
            File.WriteAllBytes(tempFile, payload);
            var tampered = InstallerVerificationService.VerifyInstaller(tempFile, fileName, checksums, requireSignature: false);
            Assert.False(tampered.IsValid);
            Assert.Contains("SHA-256", tampered.Message);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void UpdateService_ExtractsSetupAndChecksumAssetUrlsFromReleaseJson()
    {
        const string sampleReleases = """
            [
              {
                "tag_name": "v1.3.0",
                "prerelease": false,
                "draft": false,
                "html_url": "https://github.com/example/v1.3.0",
                "assets": [
                  { "name": "PCControlHub-Setup-v1.3.0-win-x64.exe", "browser_download_url": "https://github.com/example/setup.exe" },
                  { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/example/SHA256SUMS.txt" }
                ]
              }
            ]
            """;

        var result = UpdateService.EvaluateReleasesJson(sampleReleases, "1.2.1", includePrereleases: false);

        Assert.True(result.UpdateAvailable);
        Assert.Equal("https://github.com/example/setup.exe", result.InstallerDownloadUrl);
        Assert.Equal("PCControlHub-Setup-v1.3.0-win-x64.exe", result.InstallerFileName);
        Assert.Equal("https://github.com/example/SHA256SUMS.txt", result.ChecksumDownloadUrl);
    }

    [Fact]
    public void VaultSchemaMigrator_MigratesV1FixtureAndRejectsFutureSchemaVersion()
    {
        var v1Fixture = new AppDataVault
        {
            SchemaVersion = 1,
            Settings = new AppSettingsData
            {
                Overlay = new OverlaySettings
                {
                    CornerIndex = 99,
                    FontSize = 100,
                    SectionOrder = new List<OverlaySectionId> { OverlaySectionId.Fps }
                }
            },
            IgnoredUpdateAppIds = new List<string> { "Git.Git", "git.git", "  " }
        };

        var migrated = VaultSchemaMigrator.ValidateAndMigrate(v1Fixture);
        Assert.True(migrated.Success);
        Assert.Equal(AppDataVault.CurrentSchemaVersion, migrated.Vault!.SchemaVersion);
        Assert.Equal(3, migrated.Vault.Settings.Overlay.CornerIndex);
        Assert.Equal(28.0, migrated.Vault.Settings.Overlay.FontSize);
        Assert.Equal(4, migrated.Vault.Settings.Overlay.SectionOrder.Count);
        Assert.Single(migrated.Vault.IgnoredUpdateAppIds);

        var futureVault = new AppDataVault { SchemaVersion = AppDataVault.CurrentSchemaVersion + 10 };
        var rejected = VaultSchemaMigrator.ValidateAndMigrate(futureVault);
        Assert.False(rejected.Success);
        Assert.Contains("não suportada", rejected.ErrorMessage);
    }

    [Fact]
    public void ProfileExportService_ValidatesRejectsCorruptedAndRollsBackFailedTransaction()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-tx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AppDataStore(tempDir);
            store.Update(v =>
            {
                v.Settings.MinimizeToTrayOnClose = false;
                v.GameProfiles.Add(new GameProfile { Name = "OriginalGame", ExecutableName = "orig.exe" });
            });

            // 1. Backup truncado/corrompido é rejeitado com mensagem clara
            byte[] validBytes = ProfileExportService.EncodeBundle(
                new AppSettingsData { MinimizeToTrayOnClose = true },
                new[] { new GameProfile { Name = "ImportedGame", ExecutableName = "imp.exe" } });
            byte[] truncated = validBytes[..20];
            var badInspection = ProfileExportService.InspectBytes(truncated);
            Assert.False(badInspection.IsValid);
            Assert.False(string.IsNullOrWhiteSpace(badInspection.ErrorMessage));

            // 2. Backup com esquema futuro é rejeitado
            var futureBundle = new ExportedConfigBundle { SchemaVersion = AppDataVault.CurrentSchemaVersion + 5 };
            var futureInspection = ProfileExportService.InspectBytes(PchFileCodec.Encode(futureBundle));
            Assert.False(futureInspection.IsValid);
            Assert.Contains("não suportado", futureInspection.ErrorMessage);

            // 3. Falha na transação preserva os dados anteriores intactos
            var failedTx = store.ReplaceVaultTransactionally(_ => new AppDataVault { SchemaVersion = 999 });
            Assert.False(failedTx.Success);
            Assert.Equal("OriginalGame", store.Read(v => v.GameProfiles[0].Name));
            Assert.False(store.Read(v => v.Settings.MinimizeToTrayOnClose));

            // 4. Backup válido inspeciona resumo e aplica transacionalmente
            var okInspection = ProfileExportService.InspectBytes(validBytes);
            Assert.True(okInspection.IsValid);
            Assert.Contains("1 perfil(is)", okInspection.ConfirmationSummary);
            var applied = ProfileExportService.ApplyBundleTransactionally(store, okInspection.Bundle!);
            Assert.True(applied.Success);
            Assert.Equal("ImportedGame", store.Read(v => v.GameProfiles[0].Name));
            Assert.True(store.Read(v => v.Settings.MinimizeToTrayOnClose));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void HardwareSensorService_SelectsDiscreteGpuAndFormatsUnavailableSensorsWithoutZero()
    {
        var igpu = new GpuAdapterSnapshot(
            "Intel UHD Graphics 770", "Intel", IsDiscrete: false, IsPrimary: false,
            LoadPercent: 12, TemperatureCelsius: 42, CoreClockMhz: 900,
            VramUsedMb: 256, VramTotalMb: 512, VramLoadPercent: 50);

        var dgpu = new GpuAdapterSnapshot(
            "NVIDIA GeForce RTX 4070", "NVIDIA", IsDiscrete: true, IsPrimary: false,
            LoadPercent: 64, TemperatureCelsius: null, CoreClockMhz: 2450,
            VramUsedMb: 4096, VramTotalMb: 8192, VramLoadPercent: null);

        var selected = HardwareSensorService.SelectPrimaryGpuAdapter(new[] { igpu, dgpu });

        Assert.NotNull(selected);
        Assert.Equal("NVIDIA GeForce RTX 4070", selected!.Name);
        Assert.Null(selected.TemperatureCelsius);
        Assert.Equal("Indisponível", selected.FormattedTemperature);
        Assert.Contains("GB", selected.FormattedVram);
        Assert.Contains("50%", selected.FormattedVram);

        Assert.False(HardwareSensorService.IsDiscreteGpu(LibreHardwareMonitor.Hardware.HardwareType.GpuIntel, "Intel UHD Graphics 770", 512));
        Assert.True(HardwareSensorService.IsDiscreteGpu(LibreHardwareMonitor.Hardware.HardwareType.GpuIntel, "Intel Arc A770", 16384));
        Assert.False(HardwareSensorService.IsDiscreteGpu(LibreHardwareMonitor.Hardware.HardwareType.GpuAmd, "AMD Radeon(TM) Graphics", 512));
        Assert.True(HardwareSensorService.IsDiscreteGpu(LibreHardwareMonitor.Hardware.HardwareType.GpuAmd, "AMD Radeon RX 7800 XT", 16384));
    }

    [Fact]
    public void UpdateService_ExtractsReleaseNotesAndChannelConsistently()
    {
        const string sampleReleases = """
            [
              {
                "tag_name": "v1.4.0-beta.1",
                "prerelease": true,
                "draft": false,
                "html_url": "https://github.com/example/v1.4.0-beta.1",
                "body": "## Novidades\n- Monitoramento de GPU expandido",
                "assets": []
              }
            ]
            """;

        var result = UpdateService.EvaluateReleasesJson(sampleReleases, "1.3.0", includePrereleases: true);

        Assert.True(result.UpdateAvailable);
        Assert.True(result.IsPrerelease);
        Assert.Contains("Monitoramento de GPU expandido", result.ReleaseNotes);
    }

    [Fact]
    public void PackageCatalogService_ExtractsVersionSourceAndClassifiesSourceErrors()
    {
        const string sampleSearch =
            "Nome               Id                         Versão   Origem\r\n" +
            "---------------------------------------------------------------\r\n" +
            "Notepad++          Notepad++.Notepad++        8.7.5    winget\r\n";

        var results = PackageCatalogService.ParseWingetSearchResults(sampleSearch, new HashSet<string>());
        var pkg = Assert.Single(results);
        Assert.Equal("8.7.5", pkg.Version);
        Assert.Equal("winget", pkg.Source);
        Assert.Contains("8.7.5", pkg.DetailMeta);

        Assert.Equal(
            WingetOperationStatus.SourceError,
            PackageCatalogService.ClassifyWingetFailure(unchecked((int)0x8A15000F), "Failed when searching source"));
        Assert.Equal(
            WingetOperationStatus.Failed,
            PackageCatalogService.ClassifyWingetFailure(1, "generic failure"));
    }

    [Fact]
    public void ScheduledMaintenanceService_BuildsCustomWeeklyScheduleWithInteractiveFlag()
    {
        var cfgInteractive = new WeeklyScheduleConfig
        {
            DayOfWeekCode = "WED",
            TimeOfDay = "21:30",
            OnlyWhenUserLoggedOn = true
        };
        string args1 = ScheduledMaintenanceService.BuildSchtasksCreateArgs(@"C:\App\PCControlHub.exe", cfgInteractive);
        Assert.Contains("/D WED", args1);
        Assert.Contains("/ST 21:30", args1);
        Assert.Contains(" /IT ", args1);

        var cfgAny = new WeeklyScheduleConfig
        {
            DayOfWeekCode = "FRI",
            TimeOfDay = "08:05",
            OnlyWhenUserLoggedOn = false
        };
        string args2 = ScheduledMaintenanceService.BuildSchtasksCreateArgs(@"C:\App\PCControlHub.exe", cfgAny);
        Assert.Contains("/D FRI", args2);
        Assert.Contains("/ST 08:05", args2);
        Assert.DoesNotContain("/IT", args2);

        Assert.True(ScheduledMaintenanceService.TryNormalizeTimeOfDay("9:5", out _) == false);
        Assert.True(ScheduledMaintenanceService.TryNormalizeTimeOfDay("9:05", out string norm) && norm == "09:05");
        Assert.False(ScheduledMaintenanceService.TryNormalizeTimeOfDay("25:00", out _));
    }

    [Fact]
    public void FrameMonitorService_ValidatesSampleFreshnessAndForegroundEligibility()
    {
        Assert.True(FrameMonitorService.IsSampleFresh(0.5));
        Assert.True(FrameMonitorService.IsSampleFresh(2.0));
        Assert.False(FrameMonitorService.IsSampleFresh(2.5));
        Assert.False(FrameMonitorService.IsSampleFresh(-0.1));

        Assert.False(FrameMonitorService.IsEligibleForegroundProcess(0, 500));
        Assert.False(FrameMonitorService.IsEligibleForegroundProcess(4, 500));
        Assert.False(FrameMonitorService.IsEligibleForegroundProcess(500, 500));
        Assert.True(FrameMonitorService.IsEligibleForegroundProcess(1234, 500));
    }

    [Fact]
    public void HealthScoreService_UsesExtendedIndicatorsAndRespectsBatteryContext()
    {
        var service = new HealthScoreService();
        var mem = new MemorySnapshot(16UL * 1024 * 1024 * 1024, 12UL * 1024 * 1024 * 1024, 4UL * 1024 * 1024 * 1024, 0);
        var cleanup = new CleanupSummary(10L * 1024 * 1024, 5, Array.Empty<string>());
        var ecoPlan = new PowerPlanInfo(Guid.NewGuid(), "Economia de energia", true);

        // Na bateria, plano de economia NÃO deve gerar penalidade/recomendação inadequada
        var onBattery = new SystemHealthIndicators(
            SystemDriveFreeGb: 8.5,
            SystemDriveFreePercent: 5.0,
            DiskSmartHealthy: false,
            IsOnBattery: true,
            BatteryPercent: 60,
            GpuTemperatureCelsius: 88.0);

        var report = service.Evaluate(mem, cleanup, ecoPlan, cpuTemperatureCelsius: null, onBattery);

        Assert.DoesNotContain(report.Recommendations, r => r.Id == "power-plan-review");
        Assert.Contains(report.Recommendations, r => r.Id == "low-disk-space");
        Assert.Contains(report.Recommendations, r => r.Id == "disk-smart-warning");
        Assert.Contains(report.Recommendations, r => r.Id == "gpu-thermal-warning");
        Assert.False(string.IsNullOrWhiteSpace(report.ScoreExplanation));
    }

    [Fact]
    public void StartupManagerService_ParsesUserScheduledTasksAndSkipsMicrosoftSystemTasks()
    {
        const string sampleCsv =
            "\"\\MyCustomSync\",\"20/12/2026 09:00:00\",\"Ready\"\r\n" +
            "\"\\DisabledTool\",\"N/A\",\"Disabled\"\r\n" +
            "\"\\Microsoft\\Windows\\Defrag\\ScheduledDefrag\",\"N/A\",\"Ready\"\r\n" +
            "\"\\PCControlHub_WeeklyReview\",\"20/12/2026 10:00:00\",\"Ready\"\r\n";

        var tasks = StartupManagerService.ParseScheduledTasksCsv(sampleCsv);

        Assert.Equal(2, tasks.Count);
        Assert.Contains(tasks, t => t.Name == "MyCustomSync" && t.IsEnabled && t.Source == StartupEntrySource.ScheduledTask);
        Assert.Contains(tasks, t => t.Name == "DisabledTool" && !t.IsEnabled && t.Source == StartupEntrySource.ScheduledTask);
    }

    [Fact]
    public void NetworkDiagnosticsService_DifferentiatesDnsIcmpAndTcpFailures()
    {
        Assert.Contains("DNS", NetworkDiagnosticsService.BuildConclusion(dnsOk: false, icmpOk: false, tcpOk: false));
        Assert.Contains("ICMP", NetworkDiagnosticsService.BuildConclusion(dnsOk: true, icmpOk: false, tcpOk: true));
        Assert.Contains("443", NetworkDiagnosticsService.BuildConclusion(dnsOk: true, icmpOk: true, tcpOk: false));
        Assert.Contains("saudável", NetworkDiagnosticsService.BuildConclusion(dnsOk: true, icmpOk: true, tcpOk: true));
    }

    [Fact]
    public void ThemeAndWindowService_RepositionsOffScreenWindowOntoConnectedMonitor()
    {
        var screens = new[] { new ScreenRect(0, 0, 1920, 1080) };

        // Janela salva em monitor secundário desconectado (X = 2500) deve voltar para área visível
        var offScreen = new WindowPlacementData { Left = 2500, Top = 100, Width = 1280, Height = 800, IsMaximized = false };
        var fixedPlacement = ThemeAndWindowService.EnsureVisibleOnScreens(offScreen, screens);
        Assert.NotNull(fixedPlacement.Left);
        Assert.NotNull(fixedPlacement.Top);
        Assert.InRange(fixedPlacement.Left!.Value, 0, 1920 - fixedPlacement.Width);
        Assert.InRange(fixedPlacement.Top!.Value, 0, 1080 - fixedPlacement.Height);

        // Janela em posição válida é preservada
        var validPlacement = new WindowPlacementData { Left = 120, Top = 80, Width = 1100, Height = 700, IsMaximized = true };
        var kept = ThemeAndWindowService.EnsureVisibleOnScreens(validPlacement, screens);
        Assert.Equal(120, kept.Left);
        Assert.Equal(80, kept.Top);
        Assert.True(kept.IsMaximized);
    }

    [Fact]
    public void ElevationHelperService_EnforcesStrictAllowlistAndArgumentValidation()
    {
        Assert.True(ElevationHelperService.TryParseAction("PurgeStandbyRam", out var kind) && kind == PrivilegedActionKind.PurgeStandbyRam);
        Assert.False(ElevationHelperService.TryParseAction("RunArbitraryShellCommand", out _));

        Assert.True(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.SetPowerPlan, Guid.NewGuid().ToString(), out _));
        Assert.False(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.SetPowerPlan, "not-a-guid; whoami", out _));

        Assert.True(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.ConfigureWeeklyReview, "SUN|10:00|1", out _));
        Assert.False(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.ConfigureWeeklyReview, "SUN|99:99|1", out _));

        Assert.True(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.CreateRestorePoint, "Antes da otimizacao", out _));
        Assert.False(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.CreateRestorePoint, "bad & cmd", out _));
    }

    [Fact]
    public void UpdateService_FormatsMarkdownReleaseNotesCleanlyForUi()
    {
        const string markdown = """
            ## Novidades da v1.5.0 (Estável)

            ### Monitor de FPS e Overlay
            - Suporte a `DxgKrnl` para **DX12** e **Vulkan** (`#4`).
            - Estado *Captura ativa* no Overlay.

            **Full Changelog**: https://github.com/MathAmorim/PC-Control-Hub/compare/v1.4.0...v1.5.0
            """;

        string formatted = UpdateService.FormatReleaseNotesForDisplay(markdown);

        Assert.DoesNotContain("##", formatted);
        Assert.DoesNotContain("###", formatted);
        Assert.DoesNotContain("**", formatted);
        Assert.DoesNotContain("`", formatted);
        Assert.DoesNotContain("Full Changelog", formatted);
        Assert.Contains("Monitor de FPS e Overlay", formatted);
        Assert.Contains("• Suporte a DxgKrnl para DX12 e Vulkan (#4).", formatted);
        Assert.Contains("• Estado Captura ativa no Overlay.", formatted);
    }

    [Fact]
    public void AutoStartService_ParsesCommandStateAndResolvesElevationArgs()
    {
        var disabled = AutoStartService.ParseRunCommandState(null);
        Assert.False(disabled.IsEnabled);
        Assert.False(disabled.StartMinimized);

        var enabledNormal = AutoStartService.ParseRunCommandState("\"C:\\Program Files\\PCControlHub\\PCControlHub.exe\"");
        Assert.True(enabledNormal.IsEnabled);
        Assert.False(enabledNormal.StartMinimized);

        var enabledMin = AutoStartService.ParseRunCommandState("\"C:\\Program Files\\PCControlHub\\PCControlHub.exe\" --minimized");
        Assert.True(enabledMin.IsEnabled);
        Assert.True(enabledMin.StartMinimized);

        Assert.Equal("disable", AutoStartService.ResolveElevationArgument(false, true));
        Assert.Equal("enable", AutoStartService.ResolveElevationArgument(true, false));
        Assert.Equal("enable-minimized", AutoStartService.ResolveElevationArgument(true, true));
        Assert.Equal(string.Empty, AutoStartService.BuildShortcutArguments(false));
        Assert.Equal("--minimized", AutoStartService.BuildShortcutArguments(true));
    }

    [Fact]
    public async Task AutoStartService_CreatesUpdatesAndRemovesUserStartupShortcutWithoutRegistry()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pch-startup-lnk-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            var logger = new AuditLoggerService(tempDir);
            var service = new AutoStartService(logger, startupFolderOverride: tempDir);
            string fakeExe = Path.Combine(tempDir, "PCControlHub.exe");

            // 1. Estado inicial: desativado
            var initial = await service.GetAutoStartStateAsync();
            Assert.False(initial.IsEnabled);
            Assert.False(File.Exists(service.ShortcutPath));

            // 2. Ativar sem minimizado
            var enableRes = await service.SetAutoStartEnabledAsync(true, startMinimized: false, executablePathOverride: fakeExe);
            Assert.True(enableRes.Success, enableRes.Summary);
            Assert.True(File.Exists(service.ShortcutPath));

            var enabledState = await service.GetAutoStartStateAsync();
            Assert.True(enabledState.IsEnabled);
            Assert.False(enabledState.StartMinimized);

            // 3. Atualizar para iniciar minimizado (--minimized)
            var minRes = await service.SetAutoStartEnabledAsync(true, startMinimized: true, executablePathOverride: fakeExe);
            Assert.True(minRes.Success, minRes.Summary);

            var minState = await service.GetAutoStartStateAsync();
            Assert.True(minState.IsEnabled);
            Assert.True(minState.StartMinimized);

            // 4. Desativar remove o atalho .lnk
            var disableRes = await service.SetAutoStartEnabledAsync(false, startMinimized: true, executablePathOverride: fakeExe);
            Assert.True(disableRes.Success, disableRes.Summary);
            Assert.False(File.Exists(service.ShortcutPath));

            var finalState = await service.GetAutoStartStateAsync();
            Assert.False(finalState.IsEnabled);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ThemeAndWindowService_ProvidesCompleteDistinctPalettesForDarkAndLight()
    {
        var dark = ThemeAndWindowService.GetPalette(AppThemeMode.Dark);
        var light = ThemeAndWindowService.GetPalette(AppThemeMode.Light);

        Assert.Equal(dark.Keys.OrderBy(k => k), light.Keys.OrderBy(k => k));

        string[] criticalKeys =
        {
            "BaseBgBrush", "SidebarBgBrush", "PanelBgBrush", "RaisedBgBrush",
            "LineBrush", "InkBrush", "MutedBrush", "AccentBrush", "OnAccentBrush",
            "ToastInfoBgBrush", "ToastErrorBgBrush", "ModalBackdropBrush", "SparklineFillBrush"
        };

        foreach (string key in criticalKeys)
        {
            Assert.True(dark.ContainsKey(key), $"Chave ausente no tema escuro: {key}");
            Assert.True(light.ContainsKey(key), $"Chave ausente no tema claro: {key}");
            Assert.NotEqual(dark[key], light[key]);
        }

        // Garante contraste claro/escuro entre fundo de cartão e texto principal no modo claro
        Assert.Equal("#FFFFFF", light["PanelBgBrush"]);
        Assert.Equal("#0F172A", light["InkBrush"]);
    }

    [Fact]
    public void ThemeAndWindowService_ApplyThemeUpdatesCurrentThemeAndNotifiesSubscribers()
    {
        AppThemeMode? notified = null;
        void Handler(AppThemeMode mode) => notified = mode;

        ThemeAndWindowService.ThemeChanged += Handler;
        try
        {
            ThemeAndWindowService.ApplyTheme(AppThemeMode.Light);
            Assert.Equal(AppThemeMode.Light, ThemeAndWindowService.CurrentTheme);
            Assert.Equal(AppThemeMode.Light, notified);

            ThemeAndWindowService.ApplyTheme(AppThemeMode.Dark);
            Assert.Equal(AppThemeMode.Dark, ThemeAndWindowService.CurrentTheme);
            Assert.Equal(AppThemeMode.Dark, notified);
        }
        finally
        {
            ThemeAndWindowService.ThemeChanged -= Handler;
        }
    }

    [Fact]
    public void OverlayWindow_ComputeBackgroundPaddingStaysConstantAcrossOpacities()
    {
        var zeroPadding = OverlayWindow.ComputeBackgroundPadding(0.0);
        var partialPadding = OverlayWindow.ComputeBackgroundPadding(0.5);
        var fullPadding = OverlayWindow.ComputeBackgroundPadding(1.0);

        Assert.Equal(1, zeroPadding.Left);
        Assert.Equal(1, zeroPadding.Top);
        Assert.Equal(1, zeroPadding.Right);
        Assert.Equal(1, zeroPadding.Bottom);
        Assert.Equal(zeroPadding, partialPadding);
        Assert.Equal(zeroPadding, fullPadding);

        Assert.Equal(1.0, OverlayWindow.ClampOverallOpacity(0.0));
        Assert.Equal(0.2, OverlayWindow.ClampOverallOpacity(0.05));
        Assert.Equal(0.65, OverlayWindow.ClampOverallOpacity(0.65));
        Assert.Equal(1.0, OverlayWindow.ClampOverallOpacity(1.5));

        var settings = new OverlaySettings { OverallOpacity = 0.75 };
        Assert.Equal(0.75, settings.Clone().OverallOpacity);
    }

    [Fact]
    public void OverlaySectionDisplayConverter_FormatsAllSectionNamesInUppercase()
    {
        Assert.Equal("FPS", PCControlHub.Converters.OverlaySectionDisplayConverter.FormatSectionName(OverlaySectionId.Fps));
        Assert.Equal("CPU", PCControlHub.Converters.OverlaySectionDisplayConverter.FormatSectionName(OverlaySectionId.Cpu));
        Assert.Equal("GPU", PCControlHub.Converters.OverlaySectionDisplayConverter.FormatSectionName(OverlaySectionId.Gpu));
        Assert.Equal("RAM", PCControlHub.Converters.OverlaySectionDisplayConverter.FormatSectionName(OverlaySectionId.Ram));
    }

    [Fact]
    public void TelemetryPipeProtocol_ValidatesCommandsAndRoundTripsSnapshot()
    {
        Assert.True(TelemetryPipeProtocol.TryParseRequest("PING", out var pingCmd, out _));
        Assert.Equal(TelemetryPipeCommand.Ping, pingCmd);

        Assert.True(TelemetryPipeProtocol.TryParseRequest("RESET", out var resetCmd, out _));
        Assert.Equal(TelemetryPipeCommand.Reset, resetCmd);

        Assert.True(TelemetryPipeProtocol.TryParseRequest("QUERY 4321", out var queryCmd, out int pid));
        Assert.Equal(TelemetryPipeCommand.Query, queryCmd);
        Assert.Equal(4321, pid);

        Assert.False(TelemetryPipeProtocol.TryParseRequest("QUERY 4", out _, out _));
        Assert.False(TelemetryPipeProtocol.TryParseRequest("QUERY -10", out _, out _));
        Assert.False(TelemetryPipeProtocol.TryParseRequest("EXEC whoami", out _, out _));
        Assert.False(TelemetryPipeProtocol.TryParseRequest(new string('A', TelemetryPipeProtocol.MaxRequestLength + 1), out _, out _));

        var sample = new FrameMetricsSnapshot(4321, 144, 6.9, 120, 110, 165, null, "DXGI/DX12");
        string json = TelemetryPipeProtocol.SerializeSnapshot(sample);
        var restored = TelemetryPipeProtocol.DeserializeSnapshot(json);
        Assert.NotNull(restored);
        Assert.Equal(4321, restored!.ProcessId);
        Assert.Equal(144, restored.Fps);
        Assert.Equal(6.9, restored.FrameTimeMs);
        Assert.Equal("DXGI/DX12", restored.CaptureApi);

        Assert.Equal("NONE", TelemetryPipeProtocol.SerializeSnapshot(null));
        Assert.Null(TelemetryPipeProtocol.DeserializeSnapshot("NONE"));
    }

    [Fact]
    public void ElevationHelperService_AllowsInstallTelemetryServiceAction()
    {
        Assert.True(ElevationHelperService.TryParseAction("InstallTelemetryService", out var kind));
        Assert.Equal(PrivilegedActionKind.InstallTelemetryService, kind);
        Assert.True(ElevationHelperService.ValidateActionArgument(kind, null, out _));
    }

    [Fact]
    public void TelemetryPipeServer_HandlesPingQueryResetAndRejectsUnknownCommands()
    {
        string pipeName = "PCControlHub.Telemetry.Test." + Guid.NewGuid().ToString("N");
        bool resetCalled = false;
        var expected = new FrameMetricsSnapshot(9876, 120, 8.3, 98, 90, 144, null, "WDDM/Vulkan");

        using var server = new TelemetryPipeServer(pipeName, (cmd, pid) =>
        {
            switch (cmd)
            {
                case TelemetryPipeCommand.Ping:
                    return "PONG";
                case TelemetryPipeCommand.Reset:
                    resetCalled = true;
                    return "OK";
                case TelemetryPipeCommand.Query:
                    return pid == 9876
                        ? TelemetryPipeProtocol.SerializeSnapshot(expected)
                        : "NONE";
                default:
                    return "ERR";
            }
        }, applyServiceAcl: false);

        server.Start();
        Thread.Sleep(80);

        Assert.Equal("PONG", TelemetryPipeProtocol.SendRequest("PING", pipeName, 1000));

        string? queryResp = TelemetryPipeProtocol.SendRequest("QUERY 9876", pipeName, 1000);
        var parsed = TelemetryPipeProtocol.DeserializeSnapshot(queryResp);
        Assert.NotNull(parsed);
        Assert.Equal(120, parsed!.Fps);
        Assert.Equal("WDDM/Vulkan", parsed.CaptureApi);

        Assert.Equal("NONE", TelemetryPipeProtocol.SendRequest("QUERY 5555", pipeName, 1000));
        Assert.Equal("OK", TelemetryPipeProtocol.SendRequest("RESET", pipeName, 1000));
        Assert.True(resetCalled);
        Assert.Equal("ERR", TelemetryPipeProtocol.SendRequest("INVALID_CMD", pipeName, 1000));
    }

    [Fact]
    public void TelemetryPipeProtocol_ParsesSensorsCommandAndRoundTripsHardwareSnapshot()
    {
        Assert.True(TelemetryPipeProtocol.TryParseRequest("SENSORS", out var cmd, out _));
        Assert.Equal(TelemetryPipeCommand.Sensors, cmd);

        var gpu = new GpuAdapterSnapshot("RTX 4070", "NVIDIA", true, true, 42.5, 58.0, 2400, 4096, 12288, 33.3);
        var snapshot = new HardwareTelemetrySnapshot("AMD Ryzen 7 7800X3D", 23.4, 61.5, 4850.0, new List<GpuAdapterSnapshot> { gpu });

        string json = TelemetryPipeProtocol.SerializeHardwareSnapshot(snapshot);
        var restored = TelemetryPipeProtocol.DeserializeHardwareSnapshot(json);

        Assert.NotNull(restored);
        Assert.Equal("AMD Ryzen 7 7800X3D", restored!.CpuName);
        Assert.Equal(61.5, restored.CpuTemperatureCelsius);
        Assert.Equal(4850.0, restored.CpuClockMhz);
        Assert.Single(restored.GpuAdapters);
        Assert.Equal("RTX 4070", restored.GpuAdapters[0].Name);

        Assert.Equal("NONE", TelemetryPipeProtocol.SerializeHardwareSnapshot(null));
        Assert.Null(TelemetryPipeProtocol.DeserializeHardwareSnapshot("NONE"));
    }

    [Fact]
    public void TelemetryPipeServer_ServesHardwareSensorsSnapshotOverNamedPipe()
    {
        string pipeName = "PCControlHub.Telemetry.SensorsTest." + Guid.NewGuid().ToString("N");
        var sample = new HardwareTelemetrySnapshot("Intel Core i7", 35.0, 54.0, 4600.0, new List<GpuAdapterSnapshot>());

        using var server = new TelemetryPipeServer(pipeName, (cmd, _) =>
            cmd == TelemetryPipeCommand.Sensors
                ? TelemetryPipeProtocol.SerializeHardwareSnapshot(sample)
                : "ERR",
            applyServiceAcl: false);

        server.Start();
        Thread.Sleep(80);

        string? resp = TelemetryPipeProtocol.SendRequest("SENSORS", pipeName, 1000);
        var parsed = TelemetryPipeProtocol.DeserializeHardwareSnapshot(resp);
        Assert.NotNull(parsed);
        Assert.Equal(54.0, parsed!.CpuTemperatureCelsius);
        Assert.Equal(4600.0, parsed.CpuClockMhz);
    }

    [Fact]
    public void PrivilegeClassification_AccuratelySeparatesHklmAndUserOperations()
    {
        // Debloat: HKLM precisa de UAC, HKCU (mouse) não precisa
        Assert.True(DebloatAndTweakService.RequiresElevation("disable-copilot"));
        Assert.True(DebloatAndTweakService.RequiresElevation("enable-hags"));
        Assert.False(DebloatAndTweakService.RequiresElevation("disable-mouse-accel"));

        // Startup: HKLM e Pasta Comum precisam de UAC; HKCU não precisa
        Assert.True(StartupManagerService.RequiresElevation(new StartupEntryItem { Source = StartupEntrySource.RegistryRun, RegistryHive = "HKLM", Name = "AppA" }));
        Assert.False(StartupManagerService.RequiresElevation(new StartupEntryItem { Source = StartupEntrySource.RegistryRun, RegistryHive = "HKCU", Name = "AppB" }));
        Assert.True(StartupManagerService.RequiresElevation(new StartupEntryItem { Source = StartupEntrySource.StartupFolder, Location = "Pasta Inicializar (Todos)", Name = "AppC" }));
        Assert.False(StartupManagerService.RequiresElevation(new StartupEntryItem { Source = StartupEntrySource.StartupFolder, Location = "Pasta Inicializar (Usuário)", Name = "AppD" }));

        // Reversão: PowerPlan e HKCU não precisam de UAC; HKLM precisa
        Assert.False(MaintenanceService.RequiresElevationToRevert(new AuditLogEntry { RevertType = AuditRevertType.PowerPlan, PreviousValue = "guid|Balanced" }));
        Assert.False(MaintenanceService.RequiresElevationToRevert(new AuditLogEntry { RevertType = AuditRevertType.RegistryValue, PreviousValue = "HKCU|Control Panel\\Mouse|MouseSpeed|1|String" }));
        Assert.True(MaintenanceService.RequiresElevationToRevert(new AuditLogEntry { RevertType = AuditRevertType.RegistryValue, PreviousValue = "HKLM|SOFTWARE\\Policies\\...|Value|0|DWord" }));
        Assert.True(MaintenanceService.RequiresElevationToRevert(new AuditLogEntry { RevertType = AuditRevertType.StartupEntry, PreviousValue = "HKLM|AppA|cmd" }));

        // Allowlist de elevação sob demanda
        Assert.True(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.ApplyTweak, "disable-copilot", out _));
        Assert.False(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.ApplyTweak, "unknown-tweak", out _));
        Assert.True(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.ToggleStartupEntry, "0|HKLM|MyApp", out _));
        Assert.False(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.ToggleStartupEntry, "0|HKLM|bad;cmd", out _));
        Assert.True(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.RevertAuditEntry, Guid.NewGuid().ToString("N"), out _));
        Assert.False(ElevationHelperService.ValidateActionArgument(PrivilegedActionKind.RevertAuditEntry, "bad id!", out _));
    }
}
