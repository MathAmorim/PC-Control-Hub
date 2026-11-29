using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCControlHub.Models;
using PCControlHub.Services;

namespace PCControlHub.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly AuditLoggerService _auditLogger;
    private readonly SystemInfoService _systemInfoService;
    private readonly DependencyManagerService _dependencyManager;
    private readonly MemoryService _memoryService;
    private readonly HardwareSensorService _sensorService;
    private readonly RestorePointService _restorePointService;
    private readonly CleanupService _cleanupService;
    private readonly HealthScoreService _healthScoreService;
    private readonly MaintenanceService _maintenanceService;
    private readonly UpdateService _updateService;
    private readonly AppSettingsService _settingsService;
    private readonly AppSettingsData _settings;
    private readonly GameProfileService _gameProfileService;
    private readonly StartupManagerService _startupManagerService;
    private readonly DebloatAndTweakService _debloatService;
    private readonly PackageCatalogService _packageCatalogService;
    private readonly MouseTestService _mouseTestService;
    private readonly NetworkDiagnosticsService _networkService;
    private readonly FrameMonitorService _frameMonitorService;
    private readonly SpeedTestService _speedTestService;
    private readonly ScheduledMaintenanceService _scheduledService;
    private OverlayWindow? _overlayWindow;
    private readonly DispatcherTimer _sensorTimer;
    private readonly DispatcherTimer _gameTimer;
    private CancellationTokenSource? _pingCts;
    private CancellationTokenSource? _speedCts;

    private Func<Task>? _pendingModalAction;
    private bool _pawnIODismissed;
    private List<CatalogPackageItem> _allPackages = new();

    public string AppVersionText => $"v{AppInfo.Version}";
    public string ProductTitle => AppInfo.ProductName;

    public HardwareSensorCard CpuCard => _sensorService.CpuCard;
    public HardwareSensorCard GpuCard => _sensorService.GpuCard;
    public HardwareSensorCard RamCard => _sensorService.RamCard;

    public ObservableCollection<SystemSpecItem> SystemSpecs { get; } = new();
    public ObservableCollection<HealthRecommendation> Recommendations { get; } = new();
    public ObservableCollection<PowerPlanInfo> PowerPlans { get; } = new();
    public ObservableCollection<AuditLogEntry> AuditLogs { get; } = new();
    public ObservableCollection<string> MaintenanceOutputLines { get; } = new();

    // Fase 2 Collections
    public ObservableCollection<GameProfile> GameProfiles { get; } = new();
    public ObservableCollection<CoreToggleItem> CoreToggles { get; } = new();
    public ObservableCollection<StartupEntryItem> StartupEntries { get; } = new();
    public ObservableCollection<SystemTweakItem> SystemTweaks { get; } = new();
    public ObservableCollection<BloatwareAppItem> BloatwareApps { get; } = new();
    public ObservableCollection<CatalogPackageItem> FilteredPackages { get; } = new();

    [ObservableProperty] private int _selectedPageIndex;
    [ObservableProperty] private int _selectedOptimizeTabIndex;
    [ObservableProperty] private string _currentPageTitle = "Painel";
    [ObservableProperty] private string _currentPageSubtitle = "Visão geral do sistema";

    [ObservableProperty] private int _healthScore = 100;
    [ObservableProperty] private string _healthBadge = "Analisando...";
    [ObservableProperty] private string _healthHeadline = "Verificando sistema";
    [ObservableProperty] private string _lastCheckupText = "Aguardando check-up";
    [ObservableProperty] private string _activePowerPlanName = "Detectando...";
    [ObservableProperty] private PowerPlanInfo? _activePowerPlan;

    [ObservableProperty] private MemorySnapshot _memorySnapshot = new(0, 0, 0, 0);
    [ObservableProperty] private CleanupSummary _cleanupSummary = new(0, 0, Array.Empty<string>());

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty] private string _busyMessage = string.Empty;
    [ObservableProperty] private string _noticeMessage = string.Empty;
    [ObservableProperty] private bool _hasNotice;

    [ObservableProperty] private bool _showPawnIOBanner;
    [ObservableProperty] private bool _isModalOpen;
    [ObservableProperty] private string _modalTitle = string.Empty;
    [ObservableProperty] private string _modalDescription = string.Empty;
    [ObservableProperty] private string _modalRiskLabel = "Risco Baixo";
    [ObservableProperty] private bool _modalIsHighRisk;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModalShowCancelButton))]
    private bool _modalIsInfoOnly;

    public bool ModalShowCancelButton => !ModalIsInfoOnly;
    [ObservableProperty] private string _modalConfirmText = "Confirmar";
    [ObservableProperty] private bool _modalShowRiskBadge = true;

    // Fase 2: Novo Perfil de Jogo
    [ObservableProperty] private string _newGameName = string.Empty;
    [ObservableProperty] private string _newGameExecutable = string.Empty;
    [ObservableProperty] private int _newGamePriorityIndex = 2; // 0=Normal, 1=AboveNormal, 2=High
    [ObservableProperty] private bool _newGamePurgeStandby = true;

    // Fase 2: Catálogo Winget
    [ObservableProperty] private string _packageSearchQuery = string.Empty;
    [ObservableProperty] private string _wingetProgressText = string.Empty;
    [ObservableProperty] private bool _isWingetSearchActive;

    // Fase 2: Testes Integrados
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonitorTestButtonText))]
    private bool _isMonitorTestRunning;

    public string MonitorTestButtonText => IsMonitorTestRunning ? "Parar teste" : "Iniciar teste";

    [ObservableProperty] private int _mouseCurrentHz;
    [ObservableProperty] private int _mousePeakHz;
    [ObservableProperty] private int _mouseTotalClicks;
    [ObservableProperty] private int _mouseDoubleClickFaults;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MouseLockButtonText))]
    private bool _isMouseLocked;

    public string MouseLockButtonText => IsMouseLocked ? "Soltar mouse (ESC)" : "Travar mouse (ESC solta)";

    [ObservableProperty] private string _pingHost = "1.1.1.1";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PingButtonText))]
    private bool _isPingRunning;

    public string PingButtonText => IsPingRunning ? "Parar" : "Iniciar";

    [ObservableProperty] private string _netPingSummary = "Pronto para testar";
    [ObservableProperty] private bool _includeBetaUpdates;

    // Fase 3: Overlay, SpeedTest, Revisão Semanal
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlayButtonText))]
    private bool _isOverlayEnabled;

    public string OverlayButtonText => IsOverlayEnabled ? "Desligar Overlay" : "Ligar Overlay";
    [ObservableProperty] private int _overlayCornerIndex = 0;
    [ObservableProperty] private bool _overlayShowFps = true;
    [ObservableProperty] private bool _overlayShowFrametime = true;
    [ObservableProperty] private bool _overlayShowCpu = true;
    [ObservableProperty] private bool _overlayShowGpu = true;
    [ObservableProperty] private bool _overlayShowRam;
    [ObservableProperty] private bool _isSpeedTestRunning;
    [ObservableProperty] private string _speedTestSummary = "Pronto para medir Download e Upload";
    [ObservableProperty] private bool _isWeeklyReviewEnabled;

    public double ScoreStrokeDashOffset => 383.27 * (1.0 - Math.Clamp(HealthScore, 0, 100) / 100.0);

    public MainViewModel()
    {
        _auditLogger = new AuditLoggerService();
        _systemInfoService = new SystemInfoService();
        _dependencyManager = new DependencyManagerService(_auditLogger);
        _memoryService = new MemoryService(_auditLogger);
        _sensorService = new HardwareSensorService(_memoryService, _dependencyManager);
        _restorePointService = new RestorePointService(_auditLogger);
        _cleanupService = new CleanupService(_auditLogger);
        _healthScoreService = new HealthScoreService();
        _maintenanceService = new MaintenanceService(_auditLogger);
        _updateService = new UpdateService();
        _settingsService = new AppSettingsService();
        _settings = _settingsService.Load();
        _includeBetaUpdates = _settings.IncludeBetaUpdates;
        _gameProfileService = new GameProfileService(_auditLogger, _memoryService, _maintenanceService);
        _startupManagerService = new StartupManagerService(_auditLogger);
        _debloatService = new DebloatAndTweakService(_auditLogger);
        _packageCatalogService = new PackageCatalogService(_auditLogger);
        _mouseTestService = new MouseTestService();
        _networkService = new NetworkDiagnosticsService();
        _frameMonitorService = new FrameMonitorService();
        _speedTestService = new SpeedTestService();
        _scheduledService = new ScheduledMaintenanceService(_auditLogger);

        _auditLogger.LogsChanged += () => App.Current?.Dispatcher.Invoke(ReloadAuditLogs);

        for (int i = 0; i < Environment.ProcessorCount; i++)
            CoreToggles.Add(new CoreToggleItem { Index = i, IsSelected = true });

        _sensorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _sensorTimer.Tick += (_, _) => TickSensors();

        _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.0) };
        _gameTimer.Tick += async (_, _) => await EvaluateGamesTickAsync();
    }

    public async Task InitializeAsync()
    {
        ReloadAuditLogs();
        ReloadGameProfiles();
        ReloadTweaks();

        await _sensorService.OpenAsync();
        TickSensors();
        _sensorTimer.Start();
        _gameTimer.Start();

        await RefreshSystemSnapshotAsync();
        await RefreshPhase2DataAsync();
        IsWeeklyReviewEnabled = await _scheduledService.IsWeeklyReviewEnabledAsync();
    }

    partial void OnSelectedPageIndexChanged(int value)
    {
        (CurrentPageTitle, CurrentPageSubtitle) = value switch
        {
            0 => ("Painel", "Visão geral da saúde e desempenho do sistema"),
            1 => ("Hardware Monitor", "Sensores em tempo real e especificações do PC"),
            2 => ("Otimizar", "Memória RAM, perfis de jogos, manutenção, debloat e energia"),
            3 => ("Instalar Apps", "Instalação em lote via winget"),
            4 => ("Ferramentas & Testes", "Diagnósticos de monitor, mouse e rede"),
            5 => ("Configurações & Logs", "Histórico auditável, reversão e atualizações"),
            _ => ("Painel", "Visão geral do sistema")
        };

        if (value != 4 && IsMonitorTestRunning)
            IsMonitorTestRunning = false;
    }

    partial void OnHealthScoreChanged(int value) => OnPropertyChanged(nameof(ScoreStrokeDashOffset));
    partial void OnPackageSearchQueryChanged(string value) => ApplyPackageFilter();
    partial void OnIncludeBetaUpdatesChanged(bool value)
    {
        _settings.IncludeBetaUpdates = value;
        _settingsService.Save(_settings);
    }

    private void TickSensors()
    {
        _sensorService.Refresh();
        MemorySnapshot = _memoryService.GetSnapshot();

        if (!_pawnIODismissed && _sensorService.NeedsPawnIODriver)
            ShowPawnIOBanner = true;
        else if (!_sensorService.NeedsPawnIODriver)
            ShowPawnIOBanner = false;

        if (IsOverlayEnabled && _overlayWindow != null)
            RefreshOverlayWindow();
    }

    private async Task EvaluateGamesTickAsync()
    {
        if (GameProfiles.Count == 0) return;
        string? evt = await _gameProfileService.EvaluateRunningGamesAsync(GameProfiles);
        if (!string.IsNullOrWhiteSpace(evt))
            ShowNotice(evt);
    }

    [RelayCommand]
    private async Task RefreshSystemSnapshotAsync()
    {
        var specsTask = _systemInfoService.GetSystemSpecsAsync();
        var plansTask = _maintenanceService.GetPowerPlansAsync();
        var cleanupTask = _cleanupService.ScanAsync();

        await Task.WhenAll(specsTask, plansTask, cleanupTask);

        SystemSpecs.Clear();
        foreach (var item in await specsTask)
            SystemSpecs.Add(item);

        PowerPlans.Clear();
        foreach (var plan in await plansTask)
            PowerPlans.Add(plan);

        ActivePowerPlan = PowerPlans.FirstOrDefault(p => p.IsActive);
        ActivePowerPlanName = ActivePowerPlan?.Name ?? "Não identificado";

        CleanupSummary = await cleanupTask;
        MemorySnapshot = _memoryService.GetSnapshot();

        EvaluateHealth();
    }

    private async Task RefreshPhase2DataAsync()
    {
        var startupTask = _startupManagerService.GetStartupEntriesAsync();
        var bloatTask = _debloatService.ScanInstalledBloatwareAsync();
        var pkgTask = _packageCatalogService.LoadCatalogWithStatusAsync();

        await Task.WhenAll(startupTask, bloatTask, pkgTask);

        StartupEntries.Clear();
        foreach (var item in await startupTask)
            StartupEntries.Add(item);

        BloatwareApps.Clear();
        foreach (var item in await bloatTask)
            BloatwareApps.Add(item);

        _allPackages = (await pkgTask).ToList();
        ApplyPackageFilter();
    }

    private void ApplyPackageFilter()
    {
        if (IsWingetSearchActive) return;

        FilteredPackages.Clear();
        string q = PackageSearchQuery.Trim();
        foreach (var pkg in _allPackages)
        {
            if (string.IsNullOrEmpty(q)
                || pkg.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || pkg.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredPackages.Add(pkg);
            }
        }
    }

    [RelayCommand]
    private async Task SearchWingetAsync()
    {
        string query = PackageSearchQuery.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            ShowNotice("Digite o nome de um programa para buscar no winget.");
            return;
        }

        if (!_settings.WingetSearchDisclaimerAccepted)
        {
            OpenConfirmationModal(
                "Aviso sobre busca pública do winget",
                "Os resultados vêm diretamente dos repositórios públicos do winget. Antes de instalar, confira sempre o Nome e o ID oficial do pacote (ex.: Microsoft.Office vs terceiros). O PC Control Hub não se responsabiliza por aplicativos de terceiros instalados através da busca aberta.",
                RiskLevel.Medium,
                async () =>
                {
                    _settings.WingetSearchDisclaimerAccepted = true;
                    _settingsService.Save(_settings);
                    await ExecuteWingetSearchAsync(query);
                },
                confirmText: "Entendi e aceito");
            return;
        }

        await ExecuteWingetSearchAsync(query);
    }

    private async Task ExecuteWingetSearchAsync(string query)
    {
        IsBusy = true;
        BusyMessage = $"Buscando '{query}' no winget...";
        try
        {
            var results = await _packageCatalogService.SearchWingetAsync(query);
            IsWingetSearchActive = true;
            FilteredPackages.Clear();
            foreach (var item in results)
                FilteredPackages.Add(item);

            WingetProgressText = results.Count > 0
                ? $"{results.Count} resultado(s) encontrado(s) no winget para '{query}'."
                : $"Nenhum pacote encontrado no winget para '{query}'.";
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void ResetPackageCatalog()
    {
        IsWingetSearchActive = false;
        PackageSearchQuery = string.Empty;
        WingetProgressText = string.Empty;
        ApplyPackageFilter();
    }

    private void EvaluateHealth()
    {
        var report = _healthScoreService.Evaluate(
            MemorySnapshot,
            CleanupSummary,
            ActivePowerPlan,
            CpuCard.TemperatureCelsius);

        HealthScore = report.Score;
        HealthBadge = report.StatusBadge;
        HealthHeadline = report.Headline;

        Recommendations.Clear();
        foreach (var rec in report.Recommendations)
            Recommendations.Add(rec);
    }

    [RelayCommand]
    private async Task RunCheckupAsync()
    {
        IsBusy = true;
        BusyMessage = "Analisando memória, arquivos temporários e planos de energia...";
        try
        {
            await RefreshSystemSnapshotAsync();
            LastCheckupText = $"Check-up concluído às {DateTime.Now:HH:mm:ss}";
            ShowNotice($"Check-up concluído. Score atual: {HealthScore}% ({Recommendations.Count} recomendação(ões)).");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void RequestCreateRestorePoint()
    {
        OpenConfirmationModal(
            "Criar Ponto de Restauração",
            "O Windows criará um ponto de restauração na unidade do sistema antes de alterações manuais.",
            RiskLevel.Low,
            async () =>
            {
                var res = await _restorePointService.CreateRestorePointAsync("PC Control Hub - Ponto Preventivo", force: true);
                ShowNotice(res.Summary);
            });
    }

    [RelayCommand]
    private void RequestRecommendation(HealthRecommendation? rec)
    {
        if (rec == null) return;

        OpenConfirmationModal(
            rec.Title,
            rec.ConfirmationDetail,
            rec.Risk,
            async () =>
            {
                if (rec.Id == "purge-standby-ram")
                {
                    var res = await _memoryService.PurgeStandbyListAsync();
                    ShowNotice(res.Message);
                }
                else if (rec.Id == "clean-temp-files")
                {
                    var (_, deleted) = await _cleanupService.CleanTempFilesAsync();
                    ShowNotice($"Limpeza concluída: {deleted} arquivo(s) temporário(s) removido(s).");
                }
                else if (rec.Id == "power-plan-review")
                {
                    SelectedPageIndex = 2;
                    SelectedOptimizeTabIndex = 4;
                    return;
                }
                else if (rec.Id == "thermal-warning")
                {
                    SelectedPageIndex = 1;
                    return;
                }

                await RefreshSystemSnapshotAsync();
            });
    }

    [RelayCommand]
    private void RequestPurgeStandbyRam()
    {
        OpenConfirmationModal(
            "Limpar memória em standby",
            $"A lista de memória standby ({MemorySnapshot.StandbyGb:F2} GB) será liberada via NtSetSystemInformation sem encerrar aplicativos.",
            RiskLevel.Low,
            async () =>
            {
                var res = await _memoryService.PurgeStandbyListAsync();
                ShowNotice(res.Message);
                await RefreshSystemSnapshotAsync();
            });
    }

    [RelayCommand]
    private void AddGameProfile()
    {
        if (string.IsNullOrWhiteSpace(NewGameName) || string.IsNullOrWhiteSpace(NewGameExecutable))
        {
            ShowNotice("Informe o nome do jogo e o executável (ex.: cs2.exe).");
            return;
        }

        var priority = NewGamePriorityIndex switch
        {
            0 => ProcessPriorityClass.Normal,
            1 => ProcessPriorityClass.AboveNormal,
            _ => ProcessPriorityClass.High
        };

        long mask = GameProfileService.BuildAffinityMask(
            CoreToggles.Where(c => c.IsSelected).Select(c => c.Index),
            Environment.ProcessorCount);

        var profile = new GameProfile
        {
            Name = NewGameName.Trim(),
            ExecutableName = NewGameExecutable.Trim(),
            Priority = priority,
            AffinityMask = mask,
            PurgeStandbyOnLaunch = NewGamePurgeStandby,
            IsEnabled = true
        };

        GameProfiles.Add(profile);
        _gameProfileService.SaveProfiles(GameProfiles);
        NewGameName = string.Empty;
        NewGameExecutable = string.Empty;
        ShowNotice($"Perfil '{profile.Name}' salvo. Será aplicado automaticamente ao iniciar {profile.ExecutableName}.");
    }

    [RelayCommand]
    private void RemoveGameProfile(GameProfile? profile)
    {
        if (profile == null) return;
        GameProfiles.Remove(profile);
        _gameProfileService.SaveProfiles(GameProfiles);
        ShowNotice($"Perfil '{profile.Name}' removido.");
    }

    [RelayCommand]
    private void RequestCleanTempFiles()
    {
        OpenConfirmationModal(
            "Limpar arquivos temporários",
            $"Remover arquivos não utilizados em pastas temporárias ({CleanupSummary.FormattedSize}). Documentos e downloads não serão afetados.",
            RiskLevel.Low,
            async () =>
            {
                var (freed, deleted) = await _cleanupService.CleanTempFilesAsync();
                double mb = freed / 1024d / 1024d;
                ShowNotice($"Limpeza concluída: {deleted} arquivo(s) removido(s) ({mb:F1} MB liberados).");
                await RefreshSystemSnapshotAsync();
            });
    }

    [RelayCommand]
    private void RequestRunSfc()
    {
        OpenConfirmationModal(
            "Verificar arquivos do sistema (SFC)",
            "Executa 'sfc /scannow' para verificar e reparar arquivos protegidos do Windows. Pode levar alguns minutos.",
            RiskLevel.Medium,
            () => RunMaintenanceCommandInternalAsync("sfc.exe", "/scannow", "Verificação SFC (/scannow)"));
    }

    [RelayCommand]
    private void RequestRunDism()
    {
        OpenConfirmationModal(
            "Reparar imagem do Windows (DISM)",
            "Executa 'DISM /Online /Cleanup-Image /RestoreHealth' para restaurar a integridade da imagem do sistema.",
            RiskLevel.Advanced,
            () => RunMaintenanceCommandInternalAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth", "Reparo DISM (/RestoreHealth)"));
    }

    [RelayCommand]
    private void RequestFlushDns()
    {
        OpenConfirmationModal(
            "Limpar cache DNS",
            "Executa 'ipconfig /flushdns' para renovar a tabela de resolução de nomes local.",
            RiskLevel.Low,
            () => RunMaintenanceCommandInternalAsync("ipconfig.exe", "/flushdns", "Limpeza de cache DNS"));
    }

    [RelayCommand]
    private void RequestApplyTweak(SystemTweakItem? tweak)
    {
        if (tweak == null) return;

        OpenConfirmationModal(
            tweak.Title,
            $"{tweak.Description} O valor anterior do Registro será salvo para reversão em 1 clique.",
            tweak.Risk,
            () =>
            {
                var res = _debloatService.ApplyTweak(tweak.Id);
                ShowNotice(res.Summary);
                ReloadTweaks();
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void RequestToggleStartup(StartupEntryItem? item)
    {
        if (item == null) return;
        string actionLabel = item.IsEnabled ? "Desativar inicialização" : "Reativar inicialização";

        OpenConfirmationModal(
            $"{actionLabel}: {item.Name}",
            $"Comando: {item.Command}\nA alteração é reversível pelo histórico auditável.",
            RiskLevel.Low,
            async () =>
            {
                var res = _startupManagerService.ToggleStartupEntry(item);
                ShowNotice(res.Summary);
                await RefreshPhase2DataAsync();
            });
    }

    [RelayCommand]
    private void RequestRemoveSelectedBloatware()
    {
        int count = BloatwareApps.Count(a => a.IsSelected);
        if (count == 0)
        {
            ShowNotice("Selecione ao menos um aplicativo UWP para remover.");
            return;
        }

        OpenConfirmationModal(
            "Remover aplicativos UWP selecionados",
            $"{count} aplicativo(s) de consumo serão removidos. Aplicativos Xbox e recursos de jogos são preservados.",
            RiskLevel.Medium,
            async () =>
            {
                var res = await _debloatService.RemoveBloatwareAsync(BloatwareApps);
                ShowNotice(res.Summary);
                await RefreshPhase2DataAsync();
            });
    }

    [RelayCommand]
    private void RequestInstallSelectedPackages()
    {
        var selected = FilteredPackages.Where(p => p.IsSelected)
            .Concat(_allPackages.Where(p => p.IsSelected))
            .DistinctBy(p => p.Id)
            .ToList();
        if (selected.Count == 0)
        {
            ShowNotice("Selecione ao menos um aplicativo para instalar.");
            return;
        }

        string names = string.Join(", ", selected.Select(s => s.Name));
        OpenConfirmationModal(
            $"Instalar {selected.Count} aplicativo(s) via winget",
            $"Pacotes selecionados: {names}. A instalação será silenciosa com aceitação automática dos termos.",
            RiskLevel.Low,
            async () =>
            {
                var (ok, fail) = await _packageCatalogService.InstallSelectedAsync(
                    selected,
                    msg => App.Current?.Dispatcher.Invoke(() => WingetProgressText = msg));

                WingetProgressText = string.Empty;
                ShowNotice($"Instalação concluída: {ok} instalado(s), {fail} falha(s).");
            });
    }

    [RelayCommand]
    private void ToggleMonitorTest() => IsMonitorTestRunning = !IsMonitorTestRunning;

    public void OnTestMouseMove()
    {
        _mouseTestService.RecordMove();
        MouseCurrentHz = _mouseTestService.CurrentPollingHz;
        MousePeakHz = _mouseTestService.PeakPollingHz;
    }

    public void OnTestMouseClick()
    {
        _mouseTestService.RecordClick();
        MouseTotalClicks = _mouseTestService.TotalClicks;
        MouseDoubleClickFaults = _mouseTestService.DoubleClickFaults;
    }

    [RelayCommand]
    private void ResetMouseTest()
    {
        _mouseTestService.Reset();
        MouseCurrentHz = 0;
        MousePeakHz = 0;
        MouseTotalClicks = 0;
        MouseDoubleClickFaults = 0;
    }

    [RelayCommand]
    private async Task RunPingTestAsync()
    {
        if (IsPingRunning)
        {
            _pingCts?.Cancel();
            return;
        }

        string target = string.IsNullOrWhiteSpace(PingHost) ? "1.1.1.1" : PingHost.Trim();
        _pingCts = new CancellationTokenSource();
        IsPingRunning = true;
        NetPingSummary = $"Testando {target}...";

        try
        {
            await _networkService.RunContinuousPingAsync(
                target,
                count: 20,
                stats => App.Current?.Dispatcher.Invoke(() =>
                {
                    NetPingSummary = $"Enviados: {stats.SentCount}/20 · Média: {stats.AveragePingMs:F1} ms · Jitter: {stats.JitterMs:F1} ms · Perda: {stats.PacketLossPercent:F1}%";
                }),
                _pingCts.Token);
        }
        catch (OperationCanceledException)
        {
            NetPingSummary += " (cancelado)";
        }
        finally
        {
            IsPingRunning = false;
            _pingCts.Dispose();
            _pingCts = null;
        }
    }

    [RelayCommand]
    private void RequestActivatePowerPlan(PowerPlanInfo? plan)
    {
        if (plan == null || plan.IsActive) return;

        OpenConfirmationModal(
            $"Ativar plano \"{plan.Name}\"",
            "O plano anterior será salvo no histórico auditável para reversão em 1 clique.",
            RiskLevel.Low,
            async () =>
            {
                var res = await _maintenanceService.SetPowerPlanAsync(plan);
                ShowNotice(res.Summary);
                await RefreshSystemSnapshotAsync();
            });
    }

    [RelayCommand]
    private async Task RevertLogEntryAsync(AuditLogEntry? entry)
    {
        if (entry == null) return;

        IsBusy = true;
        BusyMessage = $"Revertendo '{entry.Action}'...";
        try
        {
            var res = await _maintenanceService.RevertActionAsync(entry);
            ShowNotice(res.Summary);
            ReloadTweaks();
            await RefreshSystemSnapshotAsync();
            await RefreshPhase2DataAsync();
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void RequestInstallPawnIO()
    {
        OpenConfirmationModal(
            "Instalar driver opcional PawnIO",
            "Sensores avançados da CPU/placa-mãe exigem o driver PawnIO. Com sua permissão, o aplicativo executará a instalação via winget (Namazso.PawnIO).",
            RiskLevel.Medium,
            async () =>
            {
                var res = await _dependencyManager.InstallPawnIOWithConsentAsync();
                ShowNotice(res.Summary);
                if (res.Success)
                {
                    ShowPawnIOBanner = false;
                    await _sensorService.OpenAsync();
                    TickSensors();
                }
            });
    }

    [RelayCommand]
    private void DismissPawnIOBanner()
    {
        _pawnIODismissed = true;
        ShowPawnIOBanner = false;
    }

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        IsBusy = true;
        BusyMessage = "Consultando GitHub Releases...";
        try
        {
            var res = await _updateService.CheckForUpdatesAsync(IncludeBetaUpdates);
            ShowNotice(res.Message);

            if (res.UpdateAvailable)
            {
                if (!string.IsNullOrWhiteSpace(res.InstallerDownloadUrl))
                {
                    OpenConfirmationModal(
                        $"Atualização disponível: v{res.LatestVersion}",
                        $"Você está usando a versão v{res.CurrentVersion}. Deseja baixar e instalar a versão v{res.LatestVersion} automaticamente agora?",
                        RiskLevel.Low,
                        async () =>
                        {
                            var installRes = await _updateService.DownloadAndInstallUpdateAsync(
                                res.InstallerDownloadUrl,
                                msg => App.Current?.Dispatcher.Invoke(() => BusyMessage = msg));
                            ShowNotice(installRes.Summary);
                            if (installRes.Success)
                                App.Current?.Dispatcher.Invoke(() => App.Current.Shutdown());
                        },
                        confirmText: "Baixar e instalar");
                }
                else if (!string.IsNullOrWhiteSpace(res.ReleaseUrl))
                {
                    OpenConfirmationModal(
                        $"Atualização disponível: v{res.LatestVersion}",
                        $"Você está usando a versão v{res.CurrentVersion}. Deseja abrir a página do release v{res.LatestVersion} no GitHub para baixar?",
                        RiskLevel.Low,
                        () =>
                        {
                            Process.Start(new ProcessStartInfo(res.ReleaseUrl) { UseShellExecute = true });
                            return Task.CompletedTask;
                        },
                        confirmText: "Abrir GitHub");
                }
            }
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private async Task ConfirmModalAsync()
    {
        var action = _pendingModalAction;
        CloseModal();
        if (action == null) return;

        IsBusy = true;
        BusyMessage = "Executando operação...";
        try
        {
            await action();
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void CloseModal()
    {
        IsModalOpen = false;
        _pendingModalAction = null;
    }

    [RelayCommand]
    private void DismissNotice()
    {
        HasNotice = false;
        NoticeMessage = string.Empty;
    }

    private async Task RunMaintenanceCommandInternalAsync(string exe, string args, string title)
    {
        MaintenanceOutputLines.Clear();
        MaintenanceOutputLines.Add($"> {exe} {args}");

        var res = await _maintenanceService.RunMaintenanceCommandAsync(
            exe,
            args,
            title,
            line => App.Current?.Dispatcher.Invoke(() => MaintenanceOutputLines.Add(line)));

        ShowNotice(res.Summary);
    }

    [RelayCommand]
    private void ShowInfo(string? topicKey)
    {
        (string title, string body) = topicKey switch
        {
            "monitor" => (
                "Como interpretar o Teste de Monitor",
                "• Taxa Medida (Hz): deve ficar próxima da taxa configurada no Windows (ex.: 60, 120, 144 ou 240 Hz).\n" +
                "• Frame Time (ms): tempo entre quadros (1000 ÷ Hz). Em 144 Hz é ~6,94 ms; em 60 Hz é ~16,67 ms.\n" +
                "• Faixas em movimento: a faixa superior roda na taxa nativa (VSync) e a inferior simula 60 Hz. Se a faixa superior deixar rastro borrado ou duplicado, há ghosting/overshoot no painel."),
            "mouse" => (
                "Como interpretar o Teste de Mouse",
                "• Polling Rate (Hz): mova o mouse em círculos contínuos dentro da caixa. Valores comuns são 125 Hz (escritório), 500 Hz ou 1000+ Hz (gamer).\n" +
                "• Double-Click: conta cliques consecutivos com intervalo menor que 80 ms. Se subir com um único clique físico, o switch pode estar com desgaste.\n" +
                "• Use 'Travar mouse' para não sair da caixa e pressione ESC para soltar."),
            "standby-ram" => (
                "O que faz a Limpeza de Memória Standby",
                "A memória standby armazena dados em cache que o Windows pode reaproveitar. Limpá-la via NtSetSystemInformation libera RAM física imediatamente para jogos pesados sem fechar nenhum programa aberto."),
            "temp-files" => (
                "O que limpa Arquivos Temporários",
                "Remove apenas arquivos temporários sem uso em %TEMP% e Windows\\Temp. Documentos, imagens, downloads e configurações de aplicativos nunca são tocados."),
            "flush-dns" => (
                "O que faz ipconfig /flushdns",
                "Apaga o cache local de endereços DNS do Windows, útil para resolver rotas antigas ou problemas de conexão após trocar de DNS/roteador."),
            "sfc" => (
                "O que faz sfc /scannow",
                "O Verificador de Arquivos do Sistema analisa e repara arquivos protegidos e corrompidos do Windows usando o cache local oficial."),
            "dism" => (
                "O que faz DISM /RestoreHealth",
                "Repara a imagem base do Windows (Component Store) via Windows Update quando o SFC encontra arquivos que não consegue corrigir sozinho."),
            "power-plans" => (
                "Como funcionam os Planos de Energia",
                "Controlam agressividade de clock da CPU, estados de suspensão e economia. 'Alto desempenho' evita quedas de clock em jogos; você pode reverter para o plano anterior em 1 clique no histórico."),
            "tweak" => (
                "Sobre os Ajustes de Privacidade & Gaming",
                "Cada ajuste grava o valor anterior do Registro no histórico auditável antes de aplicar a mudança, permitindo reverter individualmente em 'Configurações & Logs'."),
            _ => ("Informação", "Selecione uma opção para ver detalhes.")
        };

        ModalTitle = title;
        ModalDescription = body;
        ModalShowRiskBadge = false;
        ModalIsInfoOnly = true;
        ModalConfirmText = "Entendi";
        _pendingModalAction = null;
        IsModalOpen = true;
    }

    private void OpenConfirmationModal(
        string title,
        string description,
        RiskLevel risk,
        Func<Task> onConfirm,
        string confirmText = "Confirmar")
    {
        ModalTitle = title;
        ModalDescription = description;
        ModalRiskLabel = risk switch
        {
            RiskLevel.Low => "Risco Baixo",
            RiskLevel.Medium => "Risco Médio",
            RiskLevel.Advanced => "Risco Avançado",
            _ => "Risco Baixo"
        };
        ModalIsHighRisk = risk != RiskLevel.Low;
        ModalShowRiskBadge = true;
        ModalIsInfoOnly = false;
        ModalConfirmText = confirmText;
        _pendingModalAction = onConfirm;
        IsModalOpen = true;
    }

    private void ShowNotice(string message)
    {
        NoticeMessage = message;
        HasNotice = !string.IsNullOrWhiteSpace(message);
    }

    private void ReloadAuditLogs()
    {
        AuditLogs.Clear();
        foreach (var item in _auditLogger.GetEntries())
            AuditLogs.Add(item);
    }

    private void ReloadGameProfiles()
    {
        GameProfiles.Clear();
        foreach (var p in _gameProfileService.LoadProfiles())
            GameProfiles.Add(p);
    }

    private void ReloadTweaks()
    {
        SystemTweaks.Clear();
        foreach (var t in _debloatService.GetTweaks())
            SystemTweaks.Add(t);
    }

    [RelayCommand]
    private void ToggleOverlay()
    {
        IsOverlayEnabled = !IsOverlayEnabled;
        if (IsOverlayEnabled)
        {
            _frameMonitorService.Start();
            _overlayWindow ??= new OverlayWindow();
            RefreshOverlayWindow();
            _overlayWindow.Show();
            ShowNotice("Overlay ativado (pressione Alt + O para mostrar/ocultar).");
        }
        else
        {
            _overlayWindow?.Hide();
            _frameMonitorService.Stop();
        }
    }

    private void RefreshOverlayWindow()
    {
        if (_overlayWindow == null) return;

        var rows = new List<(string Label, string Value, bool Highlight)>();
        var frameStats = _frameMonitorService.GetForegroundStats();

        if (OverlayShowFps)
        {
            rows.Add(("FPS", frameStats != null ? $"{frameStats.Fps:F0}" : "—", true));
            rows.Add(("1% LOW", frameStats != null ? $"{frameStats.Low1Fps:F0}" : "—", false));
        }
        if (OverlayShowFrametime)
            rows.Add(("FRAME", frameStats != null ? $"{frameStats.FrameTimeMs:F1} ms" : "—", false));
        if (OverlayShowCpu)
            rows.Add(("CPU", $"{CpuCard.PrimaryValue:F0}% · {CpuCard.FormattedTemperature}", false));
        if (OverlayShowGpu)
            rows.Add(("GPU", $"{GpuCard.PrimaryValue:F0}% · {GpuCard.FormattedTemperature}", false));
        if (OverlayShowRam)
            rows.Add(("RAM", $"{MemorySnapshot.UsedGb:F1} GB", false));

        if (rows.Count == 0)
            rows.Add(("OVERLAY", "Sem métricas", false));

        var corner = OverlayCornerIndex switch
        {
            1 => OverlayCorner.TopRight,
            2 => OverlayCorner.BottomLeft,
            3 => OverlayCorner.BottomRight,
            _ => OverlayCorner.TopLeft
        };
        _overlayWindow.UpdateMetrics(rows, corner);
    }

    [RelayCommand]
    private async Task RunSpeedTestAsync()
    {
        if (IsSpeedTestRunning)
        {
            _speedCts?.Cancel();
            return;
        }

        _speedCts = new CancellationTokenSource();
        IsSpeedTestRunning = true;
        try
        {
            var res = await _speedTestService.RunAsync(
                msg => App.Current?.Dispatcher.Invoke(() => SpeedTestSummary = msg),
                _speedCts.Token);
            SpeedTestSummary = res.Summary;
        }
        catch (OperationCanceledException)
        {
            SpeedTestSummary = "Teste de velocidade cancelado.";
        }
        finally
        {
            IsSpeedTestRunning = false;
            _speedCts.Dispose();
            _speedCts = null;
        }
    }

    [RelayCommand]
    private async Task ToggleWeeklyReviewAsync()
    {
        bool target = !IsWeeklyReviewEnabled;
        var res = await _scheduledService.SetWeeklyReviewEnabledAsync(target);
        if (res.Success)
            IsWeeklyReviewEnabled = target;
        ShowNotice(res.Summary);
    }

    [RelayCommand]
    private void ExportProfiles()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar configurações e perfis",
            Filter = "JSON (*.json)|*.json",
            FileName = $"pc-control-hub-backup-{DateTime.Now:yyyyMMdd}.json"
        };
        if (dlg.ShowDialog() != true) return;

        ProfileExportService.ExportToFile(dlg.FileName, _settings, GameProfiles);
        ShowNotice($"Configurações exportadas para {dlg.FileName}.");
    }

    [RelayCommand]
    private void ImportProfiles()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar configurações e perfis",
            Filter = "JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;

        var bundle = ProfileExportService.ImportFromFile(dlg.FileName);
        if (bundle == null)
        {
            ShowNotice("Arquivo JSON inválido ou incompatível.");
            return;
        }

        IncludeBetaUpdates = bundle.Settings.IncludeBetaUpdates;
        GameProfiles.Clear();
        foreach (var p in bundle.GameProfiles)
            GameProfiles.Add(p);
        _gameProfileService.SaveProfiles(GameProfiles);
        ShowNotice($"Importados {GameProfiles.Count} perfil(is) de jogos e preferências.");
    }

    public void Dispose()
    {
        _pingCts?.Cancel();
        _speedCts?.Cancel();
        _sensorTimer.Stop();
        _gameTimer.Stop();
        _overlayWindow?.Close();
        _frameMonitorService.Dispose();
        _sensorService.Dispose();
    }
}
