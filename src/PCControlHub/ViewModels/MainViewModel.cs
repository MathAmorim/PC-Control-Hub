using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCControlHub.Models;
using PCControlHub.Services;

namespace PCControlHub.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly AppDataStore _dataStore;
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
    private readonly AutoStartService _autoStartService;
    private OverlayWindow? _overlayWindow;
    private readonly DispatcherTimer _sensorTimer;
    private readonly DispatcherTimer _gameTimer;
    private readonly DispatcherTimer _noticeTimer;
    private CancellationTokenSource? _pingCts;
    private CancellationTokenSource? _netDiagCts;
    private CancellationTokenSource? _speedCts;
    private CancellationTokenSource? _wingetCts;
    private CancellationTokenSource? _updateDownloadCts;
    private UpdateCheckResult? _pendingAutoUpdateResult;

    private Func<Task>? _pendingModalAction;
    private bool _pawnIODismissed;
    private bool _overlayAutoEnabledByGame;
    private OverlaySettings? _activeGameOverlayOverride;
    private List<CatalogPackageItem> _allPackages = new();
    private List<InstalledAppHistoryItem> _allInstalledApps = new();
    private bool _loadingSettings;

    public event Action<string>? HotkeyChanged;
    public event Action<IReadOnlyList<OverlaySectionRenderData>, OverlaySettings>? OverlayPreviewUpdated;

    public string AppVersionText => $"v{AppInfo.Version}";
    public string ProductTitle => AppInfo.ProductName;

    public HardwareSensorCard CpuCard => _sensorService.CpuCard;
    public HardwareSensorCard GpuCard => _sensorService.GpuCard;
    public HardwareSensorCard RamCard => _sensorService.RamCard;

    public ObservableCollection<SystemSpecItem> SystemSpecs { get; } = new();
    public ObservableCollection<GpuAdapterSnapshot> GpuAdapters { get; } = new();
    public ObservableCollection<ProcessResourceSnapshot> TopMemoryProcesses { get; } = new();
    public ObservableCollection<NetworkDiagnosticStepResult> NetworkDiagnosticSteps { get; } = new();
    public ObservableCollection<HealthRecommendation> Recommendations { get; } = new();
    public ObservableCollection<PowerPlanInfo> PowerPlans { get; } = new();
    public ObservableCollection<AuditLogEntry> AuditLogs { get; } = new();
    public ObservableCollection<string> MaintenanceOutputLines { get; } = new();

    public ObservableCollection<GameProfile> GameProfiles { get; } = new();
    public ObservableCollection<CoreToggleItem> CoreToggles { get; } = new();
    public ObservableCollection<StartupEntryItem> StartupEntries { get; } = new();
    public ObservableCollection<SystemTweakItem> SystemTweaks { get; } = new();
    public ObservableCollection<BloatwareAppItem> BloatwareApps { get; } = new();
    public ObservableCollection<CatalogPackageItem> FilteredPackages { get; } = new();
    public ObservableCollection<InstalledAppHistoryItem> InstalledAppHistory { get; } = new();
    public ObservableCollection<OverlaySectionId> OverlaySectionOrder { get; } = new();

    public IReadOnlyList<string> AvailableHotkeys { get; } = new[] { "Alt+O", "F9", "F10", "F11", "Ctrl+Shift+O" };
    public IReadOnlyList<string> AvailableColorHexes { get; } = new[]
    {
        "#E38B8B", "#E4BD76", "#82C99B", "#C084FC", "#A8C7FA", "#38BDF8", "#F97316", "#EDF0F4"
    };

    [ObservableProperty] private int _selectedPageIndex;
    [ObservableProperty] private int _selectedOptimizeTabIndex;
    [ObservableProperty] private int _selectedAppsTabIndex;
    [ObservableProperty] private int _selectedSettingsTabIndex;
    [ObservableProperty] private string _currentPageTitle = "Painel";
    [ObservableProperty] private string _currentPageSubtitle = "Visão geral do sistema";

    [ObservableProperty] private int _healthScore = 100;
    [ObservableProperty] private string _healthBadge = "Analisando...";
    [ObservableProperty] private string _healthHeadline = "Verificando sistema";
    [ObservableProperty] private string _healthScoreExplanation = string.Empty;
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
    [ObservableProperty] private bool _noticeIsError;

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

    // Novo Perfil de Jogo
    [ObservableProperty] private string _newGameName = string.Empty;
    [ObservableProperty] private string _newGameExecutable = string.Empty;
    [ObservableProperty] private int _newGamePriorityIndex = 2;
    [ObservableProperty] private bool _newGameAutoEnableOverlay = true;
    [ObservableProperty] private bool _newGameUseCurrentOverlayPreset;

    // Catálogo Winget
    [ObservableProperty] private string _packageSearchQuery = string.Empty;
    [ObservableProperty] private string _wingetProgressText = string.Empty;
    [ObservableProperty] private bool _isWingetSearchActive;
    [ObservableProperty] private bool _isWingetOperationRunning;
    [ObservableProperty] private string _installedAppsStatusText = "Nenhum aplicativo instalado por aqui ainda.";
    [ObservableProperty] private bool _hasAvailableAppUpdates;
    [ObservableProperty] private int _selectedInstalledAppsFilter;
    [ObservableProperty] private string _installedAppsSearchQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstalledAppHistoryEmpty))]
    private bool _hasInstalledAppHistory;

    public bool IsInstalledAppHistoryEmpty => !HasInstalledAppHistory;
    public string InstalledAppsTabHeader => _allInstalledApps.Count > 0
        ? $"Instalados ({_allInstalledApps.Count})"
        : "Instalados";

    // Alerta do Check-up Semanal e Atualização do App no Painel
    [ObservableProperty] private bool _hasWeeklyUpdatesBanner;
    [ObservableProperty] private string _weeklyUpdatesBannerTitle = string.Empty;
    [ObservableProperty] private string _weeklyUpdatesBannerDetail = string.Empty;
    [ObservableProperty] private bool _hasAppUpdateBanner;
    [ObservableProperty] private string _appUpdateBannerTitle = string.Empty;
    [ObservableProperty] private string _appUpdateBannerDetail = string.Empty;

    // Hardware Monitor (#3)
    [ObservableProperty] private string _pawnIOStatusSummary = "Verificando sensores...";
    [ObservableProperty] private bool _hasGpuAdapters;

    // Testes Integrados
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
    [ObservableProperty] private string _networkDiagnosticSummary = "Execute o diagnóstico completo para testar DNS, ICMP, TCP/HTTPS (443) e rota.";
    [ObservableProperty] private bool _isNetworkDiagnosticRunning;
    [ObservableProperty] private string _fpsCaptureDiagnosticText = "Monitor de FPS parado";
    [ObservableProperty] private bool _showInstallTelemetryServiceButton;

    // Configurações do Sistema & Bandeja
    [ObservableProperty] private bool _includeBetaUpdates;
    [ObservableProperty] private bool _autoCheckUpdatesOnStartup = true;
    [ObservableProperty] private int _selectedThemeIndex; // 0=Escuro, 1=Claro
    [ObservableProperty] private double _uiFontScale = 1.0;
    [ObservableProperty] private bool _startWithWindows;

    public bool IsRunningElevated => ElevationHelperService.IsCurrentProcessElevated();
    public bool IsRunningStandardUser => !IsRunningElevated;
    public string PrivilegeStatusText => IsRunningElevated
        ? "Modo administrador (acesso total a sensores e otimizações)"
        : "Modo padrão (elevação solicitada sob demanda quando necessário)";
    public string UiFontScaleDisplay => $"{Math.Round(UiFontScale * 100)}%";
    [ObservableProperty] private bool _minimizeToTrayOnClose;
    [ObservableProperty] private bool _startMinimizedToTray;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WeeklyReviewStatusText))]
    private bool _isWeeklyReviewEnabled;

    public IReadOnlyList<WeeklyScheduleOption> WeeklyScheduleDays => ScheduledMaintenanceService.DaysOfWeek;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WeeklyReviewStatusText))]
    private string _weeklyScheduleDayCode = "SUN";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WeeklyReviewStatusText))]
    private string _weeklyScheduleTime = "10:00";

    [ObservableProperty] private bool _weeklyScheduleOnlyWhenLoggedOn = true;
    [ObservableProperty] private string _weeklyLastRunSummary = "Nenhuma revisão semanal registrada ainda.";
    [ObservableProperty] private bool _weeklyLastRunFailed;

    public string WeeklyReviewStatusText => IsWeeklyReviewEnabled
        ? $"Revisão semanal: Ativa ({ScheduledMaintenanceService.GetDayDisplayName(WeeklyScheduleDayCode)} às {WeeklyScheduleTime})"
        : "Revisão semanal: Desativada";

    // Overlay (Persistente)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlayButtonText))]
    private bool _isOverlayEnabled;

    public string OverlayButtonText => IsOverlayEnabled ? "Desligar Monitor de Desempenho" : "Ligar Monitor de Desempenho";

    [ObservableProperty] private int _overlayLayoutModeIndex; // 0=Horizontal, 1=Vertical
    [ObservableProperty] private int _overlayCornerIndex;
    [ObservableProperty] private double _overlayMarginX = 18;
    [ObservableProperty] private double _overlayMarginY = 18;
    [ObservableProperty] private double _overlayFontSize = 12.5;
    [ObservableProperty] private double _overlayBackgroundOpacity = 0.78;
    [ObservableProperty] private double _overlayOverallOpacity = 1.0;
    [ObservableProperty] private int _overlayRefreshIntervalMs = 1000;
    [ObservableProperty] private string _overlayHotkeyName = "Alt+O";

    // Sub-métricas do Overlay
    [ObservableProperty] private bool _overlayShowFps = true;
    [ObservableProperty] private bool _overlayShowLow1Fps = true;
    [ObservableProperty] private bool _overlayShowMinMaxFps = true;
    [ObservableProperty] private bool _overlayShowFrametime;

    [ObservableProperty] private bool _overlayShowCpu = true;
    [ObservableProperty] private bool _overlayShowCpuLoad = true;
    [ObservableProperty] private bool _overlayShowCpuPeakLoad = true;
    [ObservableProperty] private bool _overlayShowCpuTemp = true;
    [ObservableProperty] private bool _overlayShowCpuClock = true;
    [ObservableProperty] private bool _overlayShowCpuPeakClock = true;

    [ObservableProperty] private bool _overlayShowGpu = true;
    [ObservableProperty] private bool _overlayShowGpuLoad = true;
    [ObservableProperty] private bool _overlayShowGpuTemp = true;
    [ObservableProperty] private bool _overlayShowGpuVram = true;
    [ObservableProperty] private int _overlayVramUnitIndex; // 0=GB, 1=%

    [ObservableProperty] private bool _overlayShowRam = true;
    [ObservableProperty] private int _overlayRamUnitIndex; // 0=GB, 1=%

    [ObservableProperty] private string _overlayFpsColorHex = "#E38B8B";
    [ObservableProperty] private string _overlayCpuColorHex = "#E4BD76";
    [ObservableProperty] private string _overlayGpuColorHex = "#82C99B";
    [ObservableProperty] private string _overlayRamColorHex = "#C084FC";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HotkeyRecordButtonText))]
    private bool _isRecordingHotkey;

    public string HotkeyRecordButtonText => IsRecordingHotkey ? "Pressione o atalho..." : "Gravar atalho";

    [ObservableProperty] private bool _isColorPickerOpen;
    [ObservableProperty] private string _colorPickerTitle = string.Empty;
    private string _colorPickerTargetGroup = string.Empty;
    public event Action<string>? ColorPickerOpened;

    // SpeedTest
    [ObservableProperty] private bool _isSpeedTestRunning;
    [ObservableProperty] private string _speedTestSummary = "Pronto para medir Download e Upload";

    public double ScoreStrokeDashOffset => 383.27 * (1.0 - Math.Clamp(HealthScore, 0, 100) / 100.0);

    public bool IsWindowMaximized
    {
        get => _settings.IsWindowMaximized;
        set
        {
            if (_settings.IsWindowMaximized == value) return;
            _settings.IsWindowMaximized = value;
            _settingsService.Save(_settings);
        }
    }

    public MainViewModel()
    {
        _dataStore = new AppDataStore();
        _auditLogger = new AuditLoggerService(_dataStore);
        _systemInfoService = new SystemInfoService();
        _dependencyManager = new DependencyManagerService(_auditLogger);
        _memoryService = new MemoryService(_auditLogger);
        _sensorService = new HardwareSensorService(_memoryService, _dependencyManager);
        _restorePointService = new RestorePointService(_auditLogger);
        _cleanupService = new CleanupService(_auditLogger);
        _healthScoreService = new HealthScoreService();
        _maintenanceService = new MaintenanceService(_auditLogger);
        _updateService = new UpdateService();
        _settingsService = new AppSettingsService(_dataStore);
        _settings = _settingsService.Load();
        _gameProfileService = new GameProfileService(_auditLogger, _memoryService, _maintenanceService, _dataStore);
        _startupManagerService = new StartupManagerService(_auditLogger);
        _debloatService = new DebloatAndTweakService(_auditLogger);
        _packageCatalogService = new PackageCatalogService(_auditLogger, _dataStore);
        _mouseTestService = new MouseTestService();
        _networkService = new NetworkDiagnosticsService();
        _frameMonitorService = new FrameMonitorService();
        _speedTestService = new SpeedTestService();
        _scheduledService = new ScheduledMaintenanceService(_auditLogger);
        _autoStartService = new AutoStartService(_auditLogger);

        LoadSettingsIntoProperties();
        ReloadInstalledAppHistory();
        LoadWeeklyCheckupBanner();

        _auditLogger.LogsChanged += () => System.Windows.Application.Current?.Dispatcher.Invoke(ReloadAuditLogs);

        for (int i = 0; i < Environment.ProcessorCount; i++)
            CoreToggles.Add(new CoreToggleItem { Index = i, IsSelected = true });

        _sensorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(OverlayRefreshIntervalMs, 250, 3000)) };
        _sensorTimer.Tick += (_, _) => TickSensors();

        _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.0) };
        _gameTimer.Tick += async (_, _) => await EvaluateGamesTickAsync();

        _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _noticeTimer.Tick += (_, _) => DismissNotice();
    }

    private void LoadSettingsIntoProperties()
    {
        _loadingSettings = true;
        try
        {
            IncludeBetaUpdates = _settings.IncludeBetaUpdates;
            AutoCheckUpdatesOnStartup = _settings.AutoCheckUpdatesOnStartup;
            SelectedThemeIndex = _settings.ThemeMode == AppThemeMode.Light ? 1 : 0;
            UiFontScale = Math.Clamp(_settings.UiFontScale <= 0 ? 1.0 : _settings.UiFontScale, 0.9, 1.25);
            StartWithWindows = _settings.StartWithWindows;
            MinimizeToTrayOnClose = _settings.MinimizeToTrayOnClose;
            StartMinimizedToTray = _settings.StartMinimizedToTray;

            var ws = _settings.WeeklySchedule ?? new WeeklyScheduleConfig();
            WeeklyScheduleDayCode = ScheduledMaintenanceService.NormalizeDayCode(ws.DayOfWeekCode);
            WeeklyScheduleTime = ScheduledMaintenanceService.TryNormalizeTimeOfDay(ws.TimeOfDay, out string validTime) ? validTime : "10:00";
            WeeklyScheduleOnlyWhenLoggedOn = ws.OnlyWhenUserLoggedOn;

            var ov = _settings.Overlay ?? new OverlaySettings();
            OverlayLayoutModeIndex = ov.LayoutMode == OverlayLayoutMode.HorizontalStrip ? 0 : 1;
            OverlayCornerIndex = ov.CornerIndex;
            OverlayMarginX = ov.MarginX;
            OverlayMarginY = ov.MarginY;
            OverlayFontSize = ov.FontSize;
            OverlayBackgroundOpacity = ov.BackgroundOpacity;
            OverlayOverallOpacity = OverlayWindow.ClampOverallOpacity(ov.OverallOpacity);
            OverlayRefreshIntervalMs = ov.RefreshIntervalMs;
            OverlayHotkeyName = string.IsNullOrWhiteSpace(ov.HotkeyName) ? "Alt+O" : ov.HotkeyName;

            OverlayShowFps = ov.ShowFps;
            OverlayShowLow1Fps = ov.ShowLow1Fps;
            OverlayShowMinMaxFps = ov.ShowMinMaxFps;
            OverlayShowFrametime = ov.ShowFrametime;

            OverlayShowCpu = ov.ShowCpu;
            OverlayShowCpuLoad = ov.ShowCpuLoad;
            OverlayShowCpuPeakLoad = ov.ShowCpuPeakLoad;
            OverlayShowCpuTemp = ov.ShowCpuTemp;
            OverlayShowCpuClock = ov.ShowCpuClock;
            OverlayShowCpuPeakClock = ov.ShowCpuPeakClock;

            OverlayShowGpu = ov.ShowGpu;
            OverlayShowGpuLoad = ov.ShowGpuLoad;
            OverlayShowGpuTemp = ov.ShowGpuTemp;
            OverlayShowGpuVram = ov.ShowGpuVram;
            OverlayVramUnitIndex = MemoryUnitToIndex(ov.VramDisplayUnit);

            OverlayShowRam = ov.ShowRam;
            OverlayRamUnitIndex = MemoryUnitToIndex(ov.RamDisplayUnit);

            OverlayFpsColorHex = ov.FpsColorHex;
            OverlayCpuColorHex = ov.CpuColorHex;
            OverlayGpuColorHex = ov.GpuColorHex;
            OverlayRamColorHex = ov.RamColorHex;

            OverlaySectionOrder.Clear();
            var order = ov.SectionOrder is { Count: > 0 }
                ? ov.SectionOrder
                : new List<OverlaySectionId> { OverlaySectionId.Fps, OverlaySectionId.Cpu, OverlaySectionId.Gpu, OverlaySectionId.Ram };
            foreach (var id in order.Distinct())
                OverlaySectionOrder.Add(id);
        }
        finally
        {
            _loadingSettings = false;
            NotifyOverlayDependencyProperties();
        }
    }

    public bool OverlayCanToggleCpuPeakLoad => OverlayShowCpu && OverlayShowCpuLoad;
    public bool OverlayCanToggleCpuPeakClock => OverlayShowCpu && OverlayShowCpuClock;
    public bool OverlayCanToggleGpuVramUnit => OverlayShowGpu && OverlayShowGpuVram;

    private void NotifyOverlayDependencyProperties()
    {
        OnPropertyChanged(nameof(OverlayCanToggleCpuPeakLoad));
        OnPropertyChanged(nameof(OverlayCanToggleCpuPeakClock));
        OnPropertyChanged(nameof(OverlayCanToggleGpuVramUnit));
    }

    private static int MemoryUnitToIndex(OverlayMemoryUnit unit) => unit switch
    {
        OverlayMemoryUnit.UsedGigabytes => 1,
        OverlayMemoryUnit.Percent => 2,
        _ => 0
    };

    private static OverlayMemoryUnit IndexToMemoryUnit(int index) => index switch
    {
        1 => OverlayMemoryUnit.UsedGigabytes,
        2 => OverlayMemoryUnit.Percent,
        _ => OverlayMemoryUnit.Gigabytes
    };

    private OverlaySettings BuildOverlaySettingsFromProperties() => new()
    {
        IsEnabled = _overlayAutoEnabledByGame ? _settings.Overlay.IsEnabled : IsOverlayEnabled,
        LayoutMode = OverlayLayoutModeIndex == 0 ? OverlayLayoutMode.HorizontalStrip : OverlayLayoutMode.VerticalList,
        CornerIndex = OverlayCornerIndex,
        MarginX = OverlayMarginX,
        MarginY = OverlayMarginY,
        FontSize = OverlayFontSize,
        BackgroundOpacity = OverlayBackgroundOpacity,
        OverallOpacity = OverlayWindow.ClampOverallOpacity(OverlayOverallOpacity),
        RefreshIntervalMs = Math.Clamp(OverlayRefreshIntervalMs, 250, 3000),
        HotkeyName = OverlayHotkeyName,
        SectionOrder = OverlaySectionOrder.ToList(),
        ShowFps = OverlayShowFps,
        ShowLow1Fps = OverlayShowLow1Fps,
        ShowMinMaxFps = OverlayShowMinMaxFps,
        ShowFrametime = OverlayShowFrametime,
        ShowCpu = OverlayShowCpu,
        ShowCpuLoad = OverlayShowCpuLoad,
        ShowCpuPeakLoad = OverlayShowCpuPeakLoad,
        ShowCpuTemp = OverlayShowCpuTemp,
        ShowCpuClock = OverlayShowCpuClock,
        ShowCpuPeakClock = OverlayShowCpuPeakClock,
        ShowGpu = OverlayShowGpu,
        ShowGpuLoad = OverlayShowGpuLoad,
        ShowGpuTemp = OverlayShowGpuTemp,
        ShowGpuVram = OverlayShowGpuVram,
        VramDisplayUnit = IndexToMemoryUnit(OverlayVramUnitIndex),
        ShowRam = OverlayShowRam,
        RamDisplayUnit = IndexToMemoryUnit(OverlayRamUnitIndex),
        FpsColorHex = OverlayFpsColorHex,
        CpuColorHex = OverlayCpuColorHex,
        GpuColorHex = OverlayGpuColorHex,
        RamColorHex = OverlayRamColorHex
    };

    private void SaveOverlaySettingsAndRefresh()
    {
        if (_loadingSettings) return;
        _settings.Overlay = BuildOverlaySettingsFromProperties();
        _settingsService.Save(_settings);
        _sensorTimer.Interval = TimeSpan.FromMilliseconds(_settings.Overlay.RefreshIntervalMs);
        RefreshOverlayAndPreview();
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

        if (_settings.Overlay.IsEnabled && !IsOverlayEnabled)
            SetOverlayActive(true, persistPreference: false, showNotice: false);

        await RefreshSystemSnapshotAsync();
        await RefreshPhase2DataAsync();
        IsWeeklyReviewEnabled = await _scheduledService.IsWeeklyReviewEnabledAsync();

        var actualAutoStart = await _autoStartService.GetAutoStartStateAsync();
        _loadingSettings = true;
        StartWithWindows = actualAutoStart.IsEnabled;
        if (actualAutoStart.IsEnabled)
            StartMinimizedToTray = actualAutoStart.StartMinimized;
        _loadingSettings = false;

        if (AutoCheckUpdatesOnStartup)
            _ = CheckForUpdatesSilentlyAsync();
    }

    partial void OnSelectedPageIndexChanged(int value)
    {
        DismissNotice();

        (CurrentPageTitle, CurrentPageSubtitle) = value switch
        {
            0 => ("Painel", "Visão geral da saúde e desempenho do sistema"),
            1 => ("Hardware Monitor", "Sensores em tempo real e especificações do PC"),
            2 => ("Otimizar", "Memória RAM, perfis de jogos, manutenção, debloat e energia"),
            3 => ("Instalar Apps", "Instalação em lote de aplicativos"),
            4 => ("Monitor de Desempenho", "Personalize métricas, aparência e posição na tela"),
            5 => ("Ferramentas & Testes", "Diagnósticos de monitor, mouse, rede e velocidade"),
            6 => ("Configurações & Logs", "Sistema, bandeja, atualizações e histórico"),
            _ => ("Painel", "Visão geral do sistema")
        };

        if (value != 5 && IsMonitorTestRunning)
            IsMonitorTestRunning = false;

        if (value == 4)
            RefreshOverlayAndPreview();
    }

    partial void OnHealthScoreChanged(int value) => OnPropertyChanged(nameof(ScoreStrokeDashOffset));
    partial void OnPackageSearchQueryChanged(string value) => ApplyPackageFilter();

    partial void OnIncludeBetaUpdatesChanged(bool value)
    {
        if (_loadingSettings) return;
        _settings.IncludeBetaUpdates = value;
        _settingsService.Save(_settings);
    }

    partial void OnAutoCheckUpdatesOnStartupChanged(bool value)
    {
        if (_loadingSettings) return;
        _settings.AutoCheckUpdatesOnStartup = value;
        _settingsService.Save(_settings);
    }

    partial void OnSelectedThemeIndexChanged(int value)
    {
        var mode = value == 1 ? AppThemeMode.Light : AppThemeMode.Dark;
        ThemeAndWindowService.ApplyTheme(mode);
        if (_loadingSettings) return;
        _settings.ThemeMode = mode;
        _settingsService.Save(_settings);
    }

    partial void OnUiFontScaleChanged(double value)
    {
        OnPropertyChanged(nameof(UiFontScaleDisplay));
        if (_loadingSettings) return;
        _settings.UiFontScale = Math.Clamp(value, 0.9, 1.25);
        _settingsService.Save(_settings);
    }

    public WindowPlacementData GetSavedWindowPlacement()
    {
        var p = _settings.WindowPlacement ?? new WindowPlacementData();
        p.IsMaximized = _settings.IsWindowMaximized;
        return p;
    }

    public void SaveWindowPlacement(WindowPlacementData placement)
    {
        _settings.WindowPlacement = placement;
        _settings.IsWindowMaximized = placement.IsMaximized;
        _settingsService.Save(_settings);
    }

    [RelayCommand]
    private void RestartAsAdministrator()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });
            System.Windows.Application.Current?.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ElevationHelperService.UacCancelledErrorCode)
        {
            ShowNotice("Elevação cancelada no prompt do Windows (UAC). O aplicativo continua em modo padrão.");
        }
        catch (Exception ex)
        {
            ShowNotice($"Não foi possível reiniciar como administrador: {ex.Message}", isError: true);
        }
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value)
    {
        if (_loadingSettings) return;
        _settings.MinimizeToTrayOnClose = value;
        _settingsService.Save(_settings);
    }

    partial void OnStartMinimizedToTrayChanged(bool value)
    {
        if (_loadingSettings) return;
        if (!StartWithWindows)
        {
            _settings.StartMinimizedToTray = value;
            _settingsService.Save(_settings);
            return;
        }
        _ = ApplyAutoStartPreferencesAsync(targetEnabled: true, targetMinimized: value);
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_loadingSettings) return;
        _ = ApplyAutoStartPreferencesAsync(targetEnabled: value, targetMinimized: StartMinimizedToTray);
    }

    public Task ToggleStartWithWindowsFromTrayAsync() =>
        ApplyAutoStartPreferencesAsync(targetEnabled: !StartWithWindows, targetMinimized: StartMinimizedToTray);

    public Task ToggleStartMinimizedFromTrayAsync()
    {
        if (!StartWithWindows) return Task.CompletedTask;
        return ApplyAutoStartPreferencesAsync(targetEnabled: true, targetMinimized: !StartMinimizedToTray);
    }

    private async Task ApplyAutoStartPreferencesAsync(bool targetEnabled, bool targetMinimized)
    {
        // Usa a pasta Inicializar do usuário (shell:startup) sem exigir UAC nem alterar o Registro (#19)
        var res = await _autoStartService.SetAutoStartEnabledAsync(targetEnabled, targetMinimized);

        // Compatibilidade com instalações anteriores: se estiver desativando e ainda existir entrada legada em HKLM, remove-a
        if (res.Success && !targetEnabled && _autoStartService.HasLegacyHklmEntry())
        {
            var legacyRes = ElevationHelperService.IsCurrentProcessElevated()
                ? await _autoStartService.RemoveLegacySystemAutoStartAsync()
                : await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.ConfigureAutoStart, "cleanup-legacy");

            if (!legacyRes.Success)
            {
                res = legacyRes;
            }
            else if (!ElevationHelperService.IsCurrentProcessElevated())
            {
                ReloadAuditLogs();
            }
        }

        if (res.Success)
        {
            _loadingSettings = true;
            StartWithWindows = targetEnabled;
            StartMinimizedToTray = targetMinimized;
            _loadingSettings = false;

            _settings.StartWithWindows = targetEnabled;
            _settings.StartMinimizedToTray = targetMinimized;
            _settingsService.Save(_settings);
        }
        else
        {
            // Restaura o estado real para não divergir da interface nem da bandeja
            var actual = await _autoStartService.GetAutoStartStateAsync();
            _loadingSettings = true;
            StartWithWindows = actual.IsEnabled;
            StartMinimizedToTray = actual.IsEnabled ? actual.StartMinimized : _settings.StartMinimizedToTray;
            _loadingSettings = false;
        }

        ShowNotice(res.Summary, isError: !res.Success);
    }

    // Gatilhos de persistência imediata do Overlay
    partial void OnOverlayLayoutModeIndexChanged(int value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayCornerIndexChanged(int value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayMarginXChanged(double value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayMarginYChanged(double value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayFontSizeChanged(double value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayBackgroundOpacityChanged(double value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayOverallOpacityChanged(double value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayRefreshIntervalMsChanged(int value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayHotkeyNameChanged(string value)
    {
        SaveOverlaySettingsAndRefresh();
        if (!_loadingSettings && !string.IsNullOrWhiteSpace(value))
            HotkeyChanged?.Invoke(value);
    }
    partial void OnOverlayShowFpsChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowLow1FpsChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowMinMaxFpsChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowFrametimeChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowCpuChanged(bool value)
    {
        OnPropertyChanged(nameof(OverlayCanToggleCpuPeakLoad));
        OnPropertyChanged(nameof(OverlayCanToggleCpuPeakClock));
        SaveOverlaySettingsAndRefresh();
    }
    partial void OnOverlayShowCpuLoadChanged(bool value)
    {
        OnPropertyChanged(nameof(OverlayCanToggleCpuPeakLoad));
        SaveOverlaySettingsAndRefresh();
    }
    partial void OnOverlayShowCpuPeakLoadChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowCpuTempChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowCpuClockChanged(bool value)
    {
        OnPropertyChanged(nameof(OverlayCanToggleCpuPeakClock));
        SaveOverlaySettingsAndRefresh();
    }
    partial void OnOverlayShowCpuPeakClockChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowGpuChanged(bool value)
    {
        OnPropertyChanged(nameof(OverlayCanToggleGpuVramUnit));
        SaveOverlaySettingsAndRefresh();
    }
    partial void OnOverlayShowGpuLoadChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowGpuTempChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowGpuVramChanged(bool value)
    {
        OnPropertyChanged(nameof(OverlayCanToggleGpuVramUnit));
        SaveOverlaySettingsAndRefresh();
    }
    partial void OnOverlayVramUnitIndexChanged(int value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayShowRamChanged(bool value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayRamUnitIndexChanged(int value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayFpsColorHexChanged(string value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayCpuColorHexChanged(string value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayGpuColorHexChanged(string value) => SaveOverlaySettingsAndRefresh();
    partial void OnOverlayRamColorHexChanged(string value) => SaveOverlaySettingsAndRefresh();

    private void TickSensors()
    {
        _sensorService.Refresh();
        MemorySnapshot = _memoryService.GetSnapshot();
        PawnIOStatusSummary = _sensorService.PawnIOStatusSummary;

        var adapters = _sensorService.GpuAdapters;
        GpuAdapters.Clear();
        foreach (var adapter in adapters)
            GpuAdapters.Add(adapter);
        HasGpuAdapters = GpuAdapters.Count > 0;

        if (!_pawnIODismissed && _sensorService.NeedsPawnIODriver)
            ShowPawnIOBanner = true;
        else if (!_sensorService.NeedsPawnIODriver)
            ShowPawnIOBanner = false;

        if (IsOverlayEnabled || SelectedPageIndex == 4)
            RefreshOverlayAndPreview();
    }

    private async Task EvaluateGamesTickAsync()
    {
        if (GameProfiles.Count == 0) return;
        string? evt = await _gameProfileService.EvaluateRunningGamesAsync(GameProfiles);
        if (!string.IsNullOrWhiteSpace(evt))
            ShowNotice(evt);

        var activeGame = _gameProfileService.ActiveRunningProfile;
        if (activeGame != null && activeGame.AutoEnableOverlay)
        {
            _activeGameOverlayOverride = activeGame.UseCustomOverlay ? activeGame.CustomOverlaySettings : null;
            if (!IsOverlayEnabled)
            {
                _overlayAutoEnabledByGame = true;
                SetOverlayActive(true);
            }
        }
        else if (activeGame == null && _overlayAutoEnabledByGame)
        {
            _overlayAutoEnabledByGame = false;
            _activeGameOverlayOverride = null;
            if (IsOverlayEnabled)
                SetOverlayActive(false);
        }
    }

    [RelayCommand]
    private void ToggleRecordHotkey() => IsRecordingHotkey = !IsRecordingHotkey;

    public void ApplyRecordedHotkey(string formattedHotkey)
    {
        IsRecordingHotkey = false;
        OverlayHotkeyName = formattedHotkey;
        ShowNotice($"Atalho global do Monitor de Desempenho alterado para {formattedHotkey}.");
    }

    [RelayCommand]
    private void OpenColorPicker(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;
        _colorPickerTargetGroup = group;
        string currentHex = group switch
        {
            "FPS" => OverlayFpsColorHex,
            "CPU" => OverlayCpuColorHex,
            "GPU" => OverlayGpuColorHex,
            "RAM" => OverlayRamColorHex,
            _ => "#A8C7FA"
        };
        ColorPickerTitle = $"Cor personalizada — {group}";
        IsColorPickerOpen = true;
        ColorPickerOpened?.Invoke(currentHex);
    }

    public void ApplyPickedColor(string hex)
    {
        switch (_colorPickerTargetGroup)
        {
            case "FPS": OverlayFpsColorHex = hex; break;
            case "CPU": OverlayCpuColorHex = hex; break;
            case "GPU": OverlayGpuColorHex = hex; break;
            case "RAM": OverlayRamColorHex = hex; break;
        }
    }

    [RelayCommand]
    private void CloseColorPicker() => IsColorPickerOpen = false;

    public void MoveOverlaySection(OverlaySectionId source, OverlaySectionId target)
    {
        int oldIdx = OverlaySectionOrder.IndexOf(source);
        int newIdx = OverlaySectionOrder.IndexOf(target);
        if (oldIdx < 0 || newIdx < 0 || oldIdx == newIdx) return;
        OverlaySectionOrder.Move(oldIdx, newIdx);
        SaveOverlaySettingsAndRefresh();
    }

    [RelayCommand]
    private void MoveOverlaySectionUp(OverlaySectionId id)
    {
        int idx = OverlaySectionOrder.IndexOf(id);
        if (idx <= 0) return;
        OverlaySectionOrder.Move(idx, idx - 1);
        SaveOverlaySettingsAndRefresh();
    }

    [RelayCommand]
    private void MoveOverlaySectionDown(OverlaySectionId id)
    {
        int idx = OverlaySectionOrder.IndexOf(id);
        if (idx < 0 || idx >= OverlaySectionOrder.Count - 1) return;
        OverlaySectionOrder.Move(idx, idx + 1);
        SaveOverlaySettingsAndRefresh();
    }

    [RelayCommand]
    private void ResetOverlayPeaks()
    {
        _frameMonitorService.ResetSessionPeaks();
        _sensorService.ResetSessionPeaks();
        RefreshOverlayAndPreview();
        ShowNotice("Valores de Mín/Máx e picos de sessão zerados.");
    }

    [RelayCommand]
    private void ResetOverlayToDefaults()
    {
        OpenConfirmationModal(
            "Restaurar padrão do Monitor de Desempenho",
            "Todas as configurações do Monitor de Desempenho (layout, cores, fonte, opacidade, margens, ordem, sub-métricas e atalho) voltarão ao padrão original.",
            RiskLevel.Low,
            () =>
            {
                bool currentEnabled = _overlayAutoEnabledByGame ? _settings.Overlay.IsEnabled : IsOverlayEnabled;
                _settings.Overlay = new OverlaySettings { IsEnabled = currentEnabled };
                _settingsService.Save(_settings);
                LoadSettingsIntoProperties();
                _sensorTimer.Interval = TimeSpan.FromMilliseconds(_settings.Overlay.RefreshIntervalMs);
                HotkeyChanged?.Invoke(_settings.Overlay.HotkeyName);
                RefreshOverlayAndPreview();
                ShowNotice("Configurações do Monitor de Desempenho restauradas para o padrão.");
                return Task.CompletedTask;
            },
            confirmText: "Restaurar padrão");
    }

    [RelayCommand]
    private void ToggleOverlay()
    {
        _overlayAutoEnabledByGame = false;
        SetOverlayActive(!IsOverlayEnabled, persistPreference: true, showNotice: true);
    }

    private void SetOverlayActive(bool active, bool persistPreference = false, bool showNotice = true)
    {
        IsOverlayEnabled = active;
        if (persistPreference)
        {
            _settings.Overlay.IsEnabled = active;
            _settingsService.Save(_settings);
        }

        if (active)
        {
            _frameMonitorService.Start();
            FpsCaptureDiagnosticText = _frameMonitorService.DiagnosticStatusText;
            ShowInstallTelemetryServiceButton = _frameMonitorService.CaptureState == FpsCaptureState.PermissionDenied;
            _overlayWindow ??= new OverlayWindow();
            RefreshOverlayAndPreview();
            if (showNotice)
                ShowNotice($"Monitor de Desempenho pronto (aparecerá automaticamente dentro de jogos · atalho {OverlayHotkeyName}).");
        }
        else
        {
            _overlayWindow?.Hide();
            _frameMonitorService.Stop();
            FpsCaptureDiagnosticText = _frameMonitorService.DiagnosticStatusText;
            ShowInstallTelemetryServiceButton = false;
        }
    }

    [RelayCommand]
    private async Task InstallTelemetryServiceAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        BusyMessage = "Ativando serviço de telemetria...";
        try
        {
            var res = ElevationHelperService.IsCurrentProcessElevated()
                ? await TelemetryServiceInstaller.InstallOrUpdateAndStartAsync()
                : await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.InstallTelemetryService);

            if (res.Success)
            {
                _frameMonitorService.Stop();
                if (IsOverlayEnabled)
                    _frameMonitorService.Start();
                FpsCaptureDiagnosticText = _frameMonitorService.DiagnosticStatusText;
                ShowInstallTelemetryServiceButton = _frameMonitorService.CaptureState == FpsCaptureState.PermissionDenied;
                RefreshOverlayAndPreview();
                ShowNotice(res.Summary);
            }
            else
            {
                ShowNotice(res.Summary, isError: true);
            }
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private void RefreshOverlayAndPreview()
    {
        var previewSettings = BuildOverlaySettingsFromProperties();
        var effectiveSettings = _activeGameOverlayOverride ?? previewSettings;
        var frameStats = _frameMonitorService.IsRunning ? _frameMonitorService.GetForegroundStats() : null;
        FpsCaptureDiagnosticText = _frameMonitorService.DiagnosticStatusText;
        ShowInstallTelemetryServiceButton = IsOverlayEnabled && _frameMonitorService.CaptureState == FpsCaptureState.PermissionDenied;

        if (IsOverlayEnabled && _overlayWindow != null)
        {
            if (frameStats != null)
            {
                var liveSections = OverlayRenderBuilder.Build(
                    effectiveSettings,
                    frameStats,
                    CpuCard.PrimaryValue,
                    _sensorService.CpuPeakLoad,
                    CpuCard.TemperatureCelsius,
                    _sensorService.CpuClockGhz,
                    _sensorService.CpuPeakClockGhz,
                    GpuCard.PrimaryValue,
                    GpuCard.TemperatureCelsius,
                    _sensorService.GpuVramUsedGb,
                    _sensorService.GpuVramTotalGb,
                    _sensorService.GpuVramPercent,
                    MemorySnapshot,
                    useZeroFpsPlaceholder: false);

                _overlayWindow.Render(liveSections, effectiveSettings, frameStats.WindowBounds);
                if (!_overlayWindow.IsVisible)
                    _overlayWindow.Show();
            }
            else if (_overlayWindow.IsVisible)
            {
                _overlayWindow.Hide();
            }
        }

        var previewSections = OverlayRenderBuilder.Build(
            previewSettings,
            frameStats,
            CpuCard.PrimaryValue,
            _sensorService.CpuPeakLoad,
            CpuCard.TemperatureCelsius,
            _sensorService.CpuClockGhz,
            _sensorService.CpuPeakClockGhz,
            GpuCard.PrimaryValue,
            GpuCard.TemperatureCelsius,
            _sensorService.GpuVramUsedGb,
            _sensorService.GpuVramTotalGb,
            _sensorService.GpuVramPercent,
            MemorySnapshot,
            useZeroFpsPlaceholder: true);

        OverlayPreviewUpdated?.Invoke(previewSections, previewSettings);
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
        var installedAppsTask = _packageCatalogService.LoadAllInstalledAppsAsync();

        await Task.WhenAll(startupTask, bloatTask, pkgTask, installedAppsTask);

        StartupEntries.Clear();
        foreach (var item in await startupTask)
            StartupEntries.Add(item);

        BloatwareApps.Clear();
        foreach (var item in await bloatTask)
            BloatwareApps.Add(item);

        _allPackages = (await pkgTask).ToList();
        ApplyPackageFilter();

        MergeIntoAllInstalledApps(await installedAppsTask);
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
        _wingetCts?.Cancel();
        _wingetCts?.Dispose();
        _wingetCts = new CancellationTokenSource();

        IsBusy = true;
        IsWingetOperationRunning = true;
        BusyMessage = $"Buscando '{query}' no winget...";
        try
        {
            var searchResult = await _packageCatalogService.SearchWingetDetailedAsync(query, _wingetCts.Token);
            if (searchResult.Status != WingetOperationStatus.Success)
            {
                string msg = searchResult.DiagnosticMessage ?? PackageCatalogService.GetDiagnosticMessage(searchResult.Status);
                WingetProgressText = msg;
                ShowNotice(msg, isError: searchResult.Status != WingetOperationStatus.Cancelled);
                return;
            }

            IsWingetSearchActive = true;
            FilteredPackages.Clear();
            foreach (var item in searchResult.Items)
                FilteredPackages.Add(item);

            WingetProgressText = searchResult.Items.Count > 0
                ? $"{searchResult.Items.Count} resultado(s) encontrado(s) no winget para '{query}'."
                : $"Nenhum pacote encontrado no winget para '{query}'.";
        }
        finally
        {
            IsWingetOperationRunning = false;
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void CancelWingetOperation()
    {
        _wingetCts?.Cancel();
        WingetProgressText = "Cancelando operação no winget...";
    }

    [RelayCommand]
    private void ResetPackageCatalog()
    {
        IsWingetSearchActive = false;
        PackageSearchQuery = string.Empty;
        WingetProgressText = string.Empty;
        ApplyPackageFilter();
    }

    partial void OnSelectedInstalledAppsFilterChanged(int value) => ApplyInstalledAppsFilter();

    partial void OnInstalledAppsSearchQueryChanged(string value) => ApplyInstalledAppsFilter();

    private void ReloadInstalledAppHistory()
    {
        MergeIntoAllInstalledApps(_packageCatalogService.GetHistoryItems(), keepExistingExternal: true);
    }

    private void MergeIntoAllInstalledApps(List<InstalledAppHistoryItem> freshList, bool keepExistingExternal = false)
    {
        var previousStates = _allInstalledApps.ToDictionary(
            i => i.Id,
            i => (i.HasUpdateAvailable, i.AvailableVersion, i.InstalledVersion, i.StatusText, i.IsSelected, i.IsStillInstalled),
            StringComparer.OrdinalIgnoreCase);

        var combined = new List<InstalledAppHistoryItem>(freshList);
        if (keepExistingExternal)
        {
            var freshIds = new HashSet<string>(freshList.Select(f => f.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var ext in _allInstalledApps.Where(a => !a.IsInstalledByApp && !freshIds.Contains(a.Id)))
                combined.Add(ext);
        }

        foreach (var item in combined)
        {
            if (previousStates.TryGetValue(item.Id, out var prev))
            {
                item.HasUpdateAvailable = prev.HasUpdateAvailable;
                item.AvailableVersion = prev.AvailableVersion;
                if (item.InstalledVersion == "—" && prev.InstalledVersion != "—")
                    item.InstalledVersion = prev.InstalledVersion;
                if (prev.HasUpdateAvailable)
                {
                    item.StatusText = item.IsUpdateIgnored ? "Ignorado" : prev.StatusText;
                    item.IsSelected = !item.IsUpdateIgnored && prev.IsSelected;
                }
                item.IsStillInstalled = prev.IsStillInstalled;
            }
        }

        _allInstalledApps = combined;
        ApplyInstalledAppsFilter();
        UpdateInstalledHistorySummary();
    }

    private void ApplyInstalledAppsFilter()
    {
        InstalledAppHistory.Clear();
        string q = InstalledAppsSearchQuery.Trim();

        IEnumerable<InstalledAppHistoryItem> query = _allInstalledApps;
        if (SelectedInstalledAppsFilter == 1)
            query = query.Where(i => i.IsInstalledByApp);
        else if (SelectedInstalledAppsFilter == 2)
            query = query.Where(i => !i.IsInstalledByApp);

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(i =>
                i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Id.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        query = query
            .OrderByDescending(i => i.HasUpdateAvailable && !i.IsUpdateIgnored)
            .ThenByDescending(i => i.HasUpdateAvailable && i.IsUpdateIgnored)
            .ThenByDescending(i => i.IsInstalledByApp)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var item in query)
            InstalledAppHistory.Add(item);

        HasInstalledAppHistory = InstalledAppHistory.Count > 0;
        OnPropertyChanged(nameof(InstalledAppsTabHeader));
    }

    private void UpdateInstalledHistorySummary(string? customStatus = null)
    {
        HasInstalledAppHistory = InstalledAppHistory.Count > 0;
        HasAvailableAppUpdates = _allInstalledApps.Any(i => i.CanSelectForBatchUpdate);
        OnPropertyChanged(nameof(InstalledAppsTabHeader));

        if (!string.IsNullOrWhiteSpace(customStatus))
        {
            InstalledAppsStatusText = customStatus;
            return;
        }

        if (_allInstalledApps.Count == 0)
        {
            InstalledAppsStatusText = "Nenhum aplicativo encontrado.";
            return;
        }

        int byApp = _allInstalledApps.Count(i => i.IsInstalledByApp);
        int external = _allInstalledApps.Count - byApp;
        int updates = _allInstalledApps.Count(i => i.HasUpdateAvailable && !i.IsUpdateIgnored);
        int ignored = _allInstalledApps.Count(i => i.HasUpdateAvailable && i.IsUpdateIgnored);

        if (updates > 0 || ignored > 0)
        {
            string part = updates > 0
                ? $"{updates} atualização(ões) disponível(is)"
                : "Nenhuma atualização ativa";
            if (ignored > 0)
                part += $" · {ignored} ignorado(s)";
            InstalledAppsStatusText = $"{_allInstalledApps.Count} aplicativo(s) · {part}.";
            return;
        }

        InstalledAppsStatusText = $"{_allInstalledApps.Count} aplicativo(s) ({byApp} pelo PC Control Hub · {external} no sistema).";
    }

    [RelayCommand]
    private async Task RefreshInstalledAppsListAsync()
    {
        IsBusy = true;
        BusyMessage = "Carregando aplicativos instalados...";
        try
        {
            var all = await _packageCatalogService.LoadAllInstalledAppsAsync();
            MergeIntoAllInstalledApps(all);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private async Task CheckInstalledAppsUpdatesAsync()
    {
        IsBusy = true;
        BusyMessage = "Buscando atualizações dos aplicativos instalados...";
        InstalledAppsStatusText = "Verificando atualizações...";
        try
        {
            if (_allInstalledApps.Count == 0)
                MergeIntoAllInstalledApps(await _packageCatalogService.LoadAllInstalledAppsAsync());

            if (_allInstalledApps.Count == 0)
            {
                ShowNotice("Nenhum aplicativo encontrado para verificar.");
                return;
            }

            var (updatesAvailable, ignoredUpdates, checkedCount) = await _packageCatalogService.CheckHistoryUpdatesAsync(_allInstalledApps);
            string summary;
            if (updatesAvailable > 0)
            {
                summary = ignoredUpdates > 0
                    ? $"{updatesAvailable} atualização(ões) encontrada(s) ({ignoredUpdates} ignorada(s)) entre {checkedCount} aplicativo(s)."
                    : $"{updatesAvailable} atualização(ões) encontrada(s) entre {checkedCount} aplicativo(s).";
            }
            else if (ignoredUpdates > 0)
            {
                summary = $"Nenhuma atualização pendente ({ignoredUpdates} atualização(ões) ignorada(s)).";
            }
            else
            {
                summary = $"Todos os {checkedCount} aplicativo(s) verificados estão atualizados.";
            }

            ApplyInstalledAppsFilter();
            UpdateInstalledHistorySummary(summary);
            ShowNotice(summary);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void RequestUpgradeSelectedApps()
    {
        var selected = _allInstalledApps.Where(i => i.CanSelectForBatchUpdate && i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            ShowNotice("Selecione ao menos um aplicativo com atualização disponível.");
            return;
        }

        string names = string.Join(", ", selected.Select(s => s.Name));
        OpenConfirmationModal(
            $"Atualizar {selected.Count} aplicativo(s)",
            $"Aplicativos selecionados: {names}. A atualização será silenciosa com aceitação automática dos termos.",
            RiskLevel.Low,
            async () =>
            {
                var (ok, fail) = await _packageCatalogService.UpgradePackagesAsync(
                    selected,
                    msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => InstalledAppsStatusText = msg));

                UpdateInstalledHistorySummary();
                ShowNotice($"Atualização concluída: {ok} atualizado(s), {fail} falha(s).");
            });
    }

    [RelayCommand]
    private void RequestUpgradeSingleApp(InstalledAppHistoryItem? item)
    {
        if (item == null || !item.HasUpdateAvailable)
            return;

        OpenConfirmationModal(
            $"Atualizar {item.Name}",
            $"Atualizar {item.Name} de {item.InstalledVersion} para {item.AvailableVersion}. A atualização será silenciosa.",
            RiskLevel.Low,
            async () =>
            {
                var (ok, fail) = await _packageCatalogService.UpgradePackagesAsync(
                    new[] { item },
                    msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => InstalledAppsStatusText = msg));

                UpdateInstalledHistorySummary();
                ShowNotice(ok > 0
                    ? $"{item.Name} atualizado com sucesso."
                    : $"Não foi possível atualizar {item.Name}.");
            });
    }

    [RelayCommand]
    private void RequestReinstallApp(InstalledAppHistoryItem? item)
    {
        if (item == null) return;

        OpenConfirmationModal(
            $"Reinstalar {item.Name}",
            $"Forçar a reinstalação silenciosa de {item.Name} ({item.Id}) com aceitação automática dos termos.",
            RiskLevel.Low,
            async () =>
            {
                bool ok = await _packageCatalogService.ReinstallPackageAsync(
                    item,
                    msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => InstalledAppsStatusText = msg));

                if (ok)
                    ReloadInstalledAppHistory();
                UpdateInstalledHistorySummary();
                ShowNotice(ok
                    ? $"{item.Name} reinstalado com sucesso."
                    : $"Não foi possível reinstalar {item.Name}.");
            });
    }

    [RelayCommand]
    private void ToggleIgnoreAppUpdate(InstalledAppHistoryItem? item)
    {
        if (item == null) return;

        bool nextIgnored = !item.IsUpdateIgnored;
        _packageCatalogService.SetUpdateIgnored(item.Id, nextIgnored);
        item.IsUpdateIgnored = nextIgnored;

        if (nextIgnored)
        {
            item.IsSelected = false;
            item.StatusText = "Ignorado";
            ShowNotice($"Atualizações de {item.Name} ignoradas.");
        }
        else
        {
            item.StatusText = item.HasUpdateAvailable ? "Atualização disponível" : "Instalado";
            if (item.HasUpdateAvailable)
                item.IsSelected = true;
            ShowNotice($"Atualizações de {item.Name} reativadas.");
        }

        UpdateInstalledHistorySummary();
    }

    [RelayCommand]
    private void RemoveInstalledAppHistoryItem(InstalledAppHistoryItem? item)
    {
        if (item == null || !item.IsInstalledByApp) return;
        _packageCatalogService.RemoveFromHistory(item.Id);
        _allInstalledApps.Remove(item);
        InstalledAppHistory.Remove(item);
        UpdateInstalledHistorySummary();
        ShowNotice($"{item.Name} removido do histórico.");
    }

    private void LoadWeeklyCheckupBanner()
    {
        var summary = _dataStore.Read(vault => vault.LastWeeklyCheckup);
        if (summary == null)
        {
            WeeklyLastRunSummary = "Nenhuma revisão semanal registrada ainda.";
            WeeklyLastRunFailed = false;
            HasWeeklyUpdatesBanner = false;
            return;
        }

        string dateStr = summary.CheckedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm");
        if (!summary.Succeeded)
        {
            WeeklyLastRunFailed = true;
            WeeklyLastRunSummary = $"Última execução ({dateStr}): Falha — {summary.ErrorMessage ?? "erro desconhecido"}";
            HasWeeklyUpdatesBanner = !summary.IsDismissed;
            if (HasWeeklyUpdatesBanner)
            {
                WeeklyUpdatesBannerTitle = "Revisão semanal: última execução falhou";
                WeeklyUpdatesBannerDetail = $"Em {dateStr}: {summary.ErrorMessage ?? "erro desconhecido"}. Abra Configurações para repetir.";
            }
            return;
        }

        WeeklyLastRunFailed = false;
        WeeklyLastRunSummary = summary.PendingUpdatesCount > 0
            ? $"Última execução ({dateStr}): {summary.DeletedFiles} arquivo(s) · {summary.FreedMegabytes:F1} MB liberados · {summary.PendingUpdatesCount} atualização(ões)."
            : $"Última execução ({dateStr}): {summary.DeletedFiles} arquivo(s) · {summary.FreedMegabytes:F1} MB liberados · Apps atualizados.";

        if (summary.IsDismissed || summary.PendingUpdatesCount <= 0)
        {
            HasWeeklyUpdatesBanner = false;
            return;
        }

        string preview = summary.PendingUpdateNames.Count > 0
            ? string.Join(", ", summary.PendingUpdateNames.Take(4))
            : "Consulte a aba Instalar Apps";
        if (summary.PendingUpdatesCount > summary.PendingUpdateNames.Count && summary.PendingUpdateNames.Count > 0)
            preview += $" e mais {summary.PendingUpdatesCount - summary.PendingUpdateNames.Count}";

        WeeklyUpdatesBannerTitle = $"Revisão semanal: {summary.PendingUpdatesCount} aplicativo(s) com atualização disponível";
        WeeklyUpdatesBannerDetail = $"Verificado em {dateStr} · {preview}.";
        HasWeeklyUpdatesBanner = true;
    }

    [RelayCommand]
    private async Task OpenWeeklyAppUpdatesAsync()
    {
        DismissWeeklyUpdatesBanner();
        SelectedPageIndex = 3;
        SelectedAppsTabIndex = 1;
        await CheckInstalledAppsUpdatesAsync();
    }

    [RelayCommand]
    private void DismissWeeklyUpdatesBanner()
    {
        HasWeeklyUpdatesBanner = false;
        _dataStore.Update(vault =>
        {
            if (vault.LastWeeklyCheckup != null)
                vault.LastWeeklyCheckup.IsDismissed = true;
        });
    }

    private void EvaluateHealth()
    {
        var indicators = _healthScoreService.CollectIndicators(GpuCard.TemperatureCelsius, GpuCard.PrimaryValue);
        var report = _healthScoreService.Evaluate(
            MemorySnapshot,
            CleanupSummary,
            ActivePowerPlan,
            CpuCard.TemperatureCelsius,
            indicators);

        HealthScore = report.Score;
        HealthBadge = report.StatusBadge;
        HealthHeadline = report.Headline;
        HealthScoreExplanation = report.ScoreExplanation;

        TopMemoryProcesses.Clear();
        if (indicators.TopMemoryProcesses != null)
        {
            foreach (var proc in indicators.TopMemoryProcesses)
                TopMemoryProcesses.Add(proc);
        }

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
                CommandExecutionResult res;
                if (ElevationHelperService.IsCurrentProcessElevated())
                {
                    res = await _restorePointService.CreateRestorePointAsync("PC Control Hub - Ponto Preventivo", force: true);
                }
                else
                {
                    res = await ElevationHelperService.InvokeElevatedActionAsync(
                        PrivilegedActionKind.CreateRestorePoint,
                        "PC Control Hub - Ponto Preventivo");
                    if (res.Success) ReloadAuditLogs();
                }
                ShowNotice(res.Summary, isError: !res.Success);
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
                    var (ok, msg) = await ExecutePurgeStandbyRamAsync();
                    ShowNotice(msg, isError: !ok);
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
            $"A memória em standby ({MemorySnapshot.StandbyGb:F2} GB) será liberada sem encerrar seus aplicativos.",
            RiskLevel.Low,
            async () =>
            {
                var (ok, msg) = await ExecutePurgeStandbyRamAsync();
                ShowNotice(msg, isError: !ok);
                await RefreshSystemSnapshotAsync();
            });
    }

    private async Task<(bool Success, string Message)> ExecutePurgeStandbyRamAsync()
    {
        if (ElevationHelperService.IsCurrentProcessElevated())
        {
            var res = await _memoryService.PurgeStandbyListAsync();
            return (res.Success, res.Message);
        }

        var elevRes = await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.PurgeStandbyRam);
        if (elevRes.Success) ReloadAuditLogs();
        return (elevRes.Success, elevRes.Summary);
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
            PurgeStandbyOnLaunch = false,
            AutoEnableOverlay = NewGameAutoEnableOverlay,
            UseCustomOverlay = NewGameUseCurrentOverlayPreset,
            CustomOverlaySettings = NewGameUseCurrentOverlayPreset ? BuildOverlaySettingsFromProperties().Clone() : null,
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
            "Verificar arquivos do sistema",
            "Verifica e repara arquivos protegidos do Windows. Pode levar alguns minutos.",
            RiskLevel.Medium,
            () => RunMaintenanceCommandInternalAsync("sfc.exe", "/scannow", "Verificação de arquivos do sistema"));
    }

    [RelayCommand]
    private void RequestRunDism()
    {
        OpenConfirmationModal(
            "Reparar imagem do Windows",
            "Restaura a integridade da imagem do sistema operacional. Pode levar alguns minutos.",
            RiskLevel.Advanced,
            () => RunMaintenanceCommandInternalAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth", "Reparo da imagem do Windows"));
    }

    [RelayCommand]
    private void RequestFlushDns()
    {
        OpenConfirmationModal(
            "Limpar cache DNS",
            "Renova o cache local de resolução de endereços DNS.",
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
            async () =>
            {
                CommandExecutionResult res;
                if (!ElevationHelperService.IsCurrentProcessElevated() && DebloatAndTweakService.RequiresElevation(tweak.Id))
                {
                    res = await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.ApplyTweak, tweak.Id);
                    if (res.Success) ReloadAuditLogs();
                }
                else
                {
                    res = _debloatService.ApplyTweak(tweak.Id);
                }

                ShowNotice(res.Summary, isError: !res.Success);
                ReloadTweaks();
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
                CommandExecutionResult res;
                bool needsElev = !ElevationHelperService.IsCurrentProcessElevated() && StartupManagerService.RequiresElevation(item);
                if (needsElev)
                {
                    res = await ElevationHelperService.InvokeElevatedActionAsync(
                        PrivilegedActionKind.ToggleStartupEntry,
                        StartupManagerService.BuildEntryKey(item));
                    if (res.Success) ReloadAuditLogs();
                }
                else
                {
                    res = _startupManagerService.ToggleStartupEntry(item);
                    if (!res.Success && !ElevationHelperService.IsCurrentProcessElevated() && item.Source == StartupEntrySource.ScheduledTask)
                    {
                        res = await ElevationHelperService.InvokeElevatedActionAsync(
                            PrivilegedActionKind.ToggleStartupEntry,
                            StartupManagerService.BuildEntryKey(item));
                        if (res.Success) ReloadAuditLogs();
                    }
                }

                ShowNotice(res.Summary, isError: !res.Success);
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

        string detailLines = string.Join("\n", selected.Select(s => $"• {s.Name} ({s.DetailMeta})"));
        OpenConfirmationModal(
            $"Instalar {selected.Count} aplicativo(s) via winget",
            $"Confira identificador, versão e origem antes de confirmar:\n{detailLines}\n\nA instalação será silenciosa com aceitação automática dos termos.",
            RiskLevel.Low,
            async () =>
            {
                _wingetCts?.Cancel();
                _wingetCts?.Dispose();
                _wingetCts = new CancellationTokenSource();
                IsWingetOperationRunning = true;
                try
                {
                    var batch = await _packageCatalogService.InstallSelectedAsync(
                        selected,
                        msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => WingetProgressText = msg),
                        _wingetCts.Token);

                    WingetProgressText = string.Empty;
                    ReloadInstalledAppHistory();

                    string summary = batch.WasCancelled
                        ? $"Instalação cancelada: {batch.Succeeded} concluído(s), {batch.Failed} falha(s)."
                        : $"Instalação concluída: {batch.Succeeded} instalado(s), {batch.Failed} falha(s).";
                    if (batch.FailedDetails.Count > 0)
                        summary += " Falhas: " + string.Join("; ", batch.FailedDetails.Take(2));
                    ShowNotice(summary, isError: batch.Failed > 0);
                }
                finally
                {
                    IsWingetOperationRunning = false;
                }
            });
    }

    [RelayCommand]
    private async Task ToggleFullNetworkDiagnosticAsync()
    {
        if (IsNetworkDiagnosticRunning)
        {
            _netDiagCts?.Cancel();
            return;
        }

        _netDiagCts?.Dispose();
        _netDiagCts = new CancellationTokenSource();
        IsNetworkDiagnosticRunning = true;
        NetworkDiagnosticSteps.Clear();
        NetworkDiagnosticSummary = $"Iniciando diagnóstico completo para {PingHost}...";

        try
        {
            var report = await _networkService.RunFullDiagnosticAsync(
                PingHost,
                msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => NetworkDiagnosticSummary = msg),
                _netDiagCts.Token);

            NetworkDiagnosticSteps.Clear();
            foreach (var step in report.Steps)
                NetworkDiagnosticSteps.Add(step);

            NetworkDiagnosticSummary = $"{report.FormattedHeader}\n{report.Conclusion}";
        }
        catch (OperationCanceledException)
        {
            NetworkDiagnosticSummary = "Diagnóstico de rede cancelado pelo usuário.";
        }
        finally
        {
            IsNetworkDiagnosticRunning = false;
        }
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
                stats => System.Windows.Application.Current?.Dispatcher.Invoke(() =>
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
                msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => SpeedTestSummary = msg),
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
                if (!res.Success && !ElevationHelperService.IsCurrentProcessElevated())
                {
                    res = await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.SetPowerPlan, plan.Guid.ToString());
                    if (res.Success) ReloadAuditLogs();
                }
                ShowNotice(res.Summary, isError: !res.Success);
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
            CommandExecutionResult res;
            if (!ElevationHelperService.IsCurrentProcessElevated() && MaintenanceService.RequiresElevationToRevert(entry))
            {
                res = await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.RevertAuditEntry, entry.Id);
                if (res.Success) ReloadAuditLogs();
            }
            else
            {
                res = await _maintenanceService.RevertActionAsync(entry);
            }

            ShowNotice(res.Summary, isError: !res.Success);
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
            "Sensores avançados de temperatura e frequência exigem o driver PawnIO. Deseja permitir a instalação agora?",
            RiskLevel.Medium,
            async () =>
            {
                var res = await _dependencyManager.InstallPawnIOWithConsentAsync();
                ShowNotice(res.Summary, !res.Success);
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

    private async Task CheckForUpdatesSilentlyAsync()
    {
        try
        {
            var res = await _updateService.CheckForUpdatesAsync(IncludeBetaUpdates);
            if (!res.UpdateAvailable || string.IsNullOrWhiteSpace(res.LatestVersion))
                return;

            _pendingAutoUpdateResult = res;
            string channel = res.IsPrerelease ? "Beta" : "Estável";
            AppUpdateBannerTitle = $"Nova versão disponível: v{res.LatestVersion} ({channel})";
            AppUpdateBannerDetail = $"Você está usando v{res.CurrentVersion}. Clique em 'Ver atualização' para revisar as notas e decidir quando instalar.";
            HasAppUpdateBanner = true;
        }
        catch
        {
            // Verificação automática em segundo plano nunca interrompe o uso
        }
    }

    [RelayCommand]
    private void OpenAutoUpdatePrompt()
    {
        if (_pendingAutoUpdateResult == null) return;
        PromptAndInstallUpdate(_pendingAutoUpdateResult);
    }

    [RelayCommand]
    private void DismissAppUpdateBanner()
    {
        HasAppUpdateBanner = false;
    }

    [RelayCommand]
    private void CancelUpdateDownload()
    {
        _updateDownloadCts?.Cancel();
    }

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        IsBusy = true;
        BusyMessage = "Consultando GitHub Releases...";
        try
        {
            var res = await _updateService.CheckForUpdatesAsync(IncludeBetaUpdates);
            ShowNotice(res.Message, isError: !string.IsNullOrWhiteSpace(res.ErrorCode));

            if (res.UpdateAvailable)
            {
                _pendingAutoUpdateResult = res;
                PromptAndInstallUpdate(res);
            }
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private void PromptAndInstallUpdate(UpdateCheckResult res)
    {
        string channel = res.IsPrerelease ? "Beta" : "Estável";
        string formattedNotes = UpdateService.FormatReleaseNotesForDisplay(res.ReleaseNotes);

        if (!string.IsNullOrWhiteSpace(res.InstallerDownloadUrl))
        {
            string modalBody =
                $"Versão atual: v{res.CurrentVersion} → Destino: v{res.LatestVersion} ({channel})\n\n" +
                $"{formattedNotes}";

            OpenConfirmationModal(
                $"Atualização disponível: v{res.LatestVersion}",
                modalBody,
                RiskLevel.Low,
                async () =>
                {
                    _updateDownloadCts?.Cancel();
                    _updateDownloadCts?.Dispose();
                    _updateDownloadCts = new CancellationTokenSource();

                    var installRes = await _updateService.DownloadAndInstallUpdateAsync(
                        res.InstallerDownloadUrl,
                        res.ChecksumDownloadUrl,
                        res.InstallerFileName,
                        msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => BusyMessage = msg),
                        _auditLogger,
                        _updateDownloadCts.Token);
                    ShowNotice(installRes.Summary, isError: !installRes.Success);
                    if (installRes.Success)
                    {
                        HasAppUpdateBanner = false;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
                    }
                },
                confirmText: "Baixar e instalar");
        }
        else if (!string.IsNullOrWhiteSpace(res.ReleaseUrl))
        {
            OpenConfirmationModal(
                $"Atualização disponível: v{res.LatestVersion}",
                $"Versão atual: v{res.CurrentVersion} → Destino: v{res.LatestVersion} ({channel})\n\n{formattedNotes}\n\nDeseja abrir a página da release no GitHub?",
                RiskLevel.Low,
                () =>
                {
                    Process.Start(new ProcessStartInfo(res.ReleaseUrl) { UseShellExecute = true });
                    return Task.CompletedTask;
                },
                confirmText: "Abrir GitHub");
        }
    }

    [RelayCommand]
    private async Task SaveWeeklyScheduleAsync()
    {
        if (!ScheduledMaintenanceService.TryNormalizeTimeOfDay(WeeklyScheduleTime, out string validTime))
        {
            ShowNotice("Horário inválido. Use o formato HH:mm (ex.: 10:00).", isError: true);
            return;
        }

        WeeklyScheduleTime = validTime;
        var cfg = new WeeklyScheduleConfig
        {
            DayOfWeekCode = ScheduledMaintenanceService.NormalizeDayCode(WeeklyScheduleDayCode),
            TimeOfDay = validTime,
            OnlyWhenUserLoggedOn = WeeklyScheduleOnlyWhenLoggedOn
        };

        _settings.WeeklySchedule = cfg;
        _settingsService.Save(_settings);

        var res = ElevationHelperService.IsCurrentProcessElevated()
            ? await _scheduledService.SetWeeklyReviewEnabledAsync(true, cfg)
            : await ElevationHelperService.InvokeElevatedActionAsync(
                PrivilegedActionKind.ConfigureWeeklyReview,
                $"{cfg.DayOfWeekCode}|{cfg.TimeOfDay}|{(cfg.OnlyWhenUserLoggedOn ? "1" : "0")}");
        if (res.Success)
            IsWeeklyReviewEnabled = true;
        ShowNotice(res.Summary, isError: !res.Success);
    }

    [RelayCommand]
    private async Task ToggleWeeklyReviewAsync()
    {
        bool target = !IsWeeklyReviewEnabled;
        var cfg = new WeeklyScheduleConfig
        {
            DayOfWeekCode = ScheduledMaintenanceService.NormalizeDayCode(WeeklyScheduleDayCode),
            TimeOfDay = WeeklyScheduleTime,
            OnlyWhenUserLoggedOn = WeeklyScheduleOnlyWhenLoggedOn
        };

        var res = ElevationHelperService.IsCurrentProcessElevated()
            ? await _scheduledService.SetWeeklyReviewEnabledAsync(target, cfg)
            : await ElevationHelperService.InvokeElevatedActionAsync(
                PrivilegedActionKind.ConfigureWeeklyReview,
                target ? $"{cfg.DayOfWeekCode}|{cfg.TimeOfDay}|{(cfg.OnlyWhenUserLoggedOn ? "1" : "0")}" : "disable");
        if (res.Success)
        {
            IsWeeklyReviewEnabled = target;
            _settings.WeeklySchedule = cfg;
            _settingsService.Save(_settings);
        }
        ShowNotice(res.Summary, isError: !res.Success);
    }

    [RelayCommand]
    private async Task RunWeeklyReviewNowAsync()
    {
        IsBusy = true;
        BusyMessage = "Executando revisão semanal (limpeza, DNS e atualizações de apps)...";
        try
        {
            var (freedBytes, deleted) = await _cleanupService.CleanTempFilesAsync();
            var dnsRes = ElevationHelperService.IsCurrentProcessElevated()
                ? await _maintenanceService.RunMaintenanceCommandAsync("ipconfig.exe", "/flushdns", "Revisão Semanal (Cache DNS)", _ => { })
                : await ElevationHelperService.InvokeElevatedActionAsync(PrivilegedActionKind.FlushDns);
            if (dnsRes.Success && !ElevationHelperService.IsCurrentProcessElevated())
                ReloadAuditLogs();
            var pendingUpdates = await _packageCatalogService.CheckSystemUpdatesForCheckupAsync();

            double freedMb = freedBytes / 1024d / 1024d;
            var summary = new WeeklyCheckupSummary
            {
                CheckedAt = DateTimeOffset.Now,
                Succeeded = dnsRes.Success,
                ErrorMessage = dnsRes.Success ? null : dnsRes.Summary,
                FreedMegabytes = freedMb,
                DeletedFiles = deleted,
                PendingUpdatesCount = pendingUpdates.Count,
                PendingUpdateNames = pendingUpdates.Take(5).Select(u => string.IsNullOrWhiteSpace(u.Name) ? u.Id : u.Name).ToList(),
                IsDismissed = false
            };

            _dataStore.Update(vault => vault.LastWeeklyCheckup = summary);
            LoadWeeklyCheckupBanner();

            if (!summary.Succeeded)
            {
                ShowNotice($"Revisão semanal concluída com erro: {summary.ErrorMessage}", isError: true);
            }
            else
            {
                ShowNotice(pendingUpdates.Count > 0
                    ? $"Revisão concluída: {freedMb:F1} MB liberados · {pendingUpdates.Count} app(s) com atualização."
                    : $"Revisão concluída: {freedMb:F1} MB liberados · Aplicativos atualizados.");
            }
        }
        catch (Exception ex)
        {
            _dataStore.Update(vault => vault.LastWeeklyCheckup = new WeeklyCheckupSummary
            {
                CheckedAt = DateTimeOffset.Now,
                Succeeded = false,
                ErrorMessage = ex.Message,
                IsDismissed = false
            });
            LoadWeeklyCheckupBanner();
            ShowNotice($"Falha na revisão semanal: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void ExportProfiles()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar configurações e perfis",
            Filter = "Arquivo PC Control Hub (*.pch)|*.pch",
            FileName = $"PCControlHub-Backup-{DateTime.Now:yyyyMMdd}.pch"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ProfileExportService.ExportToFile(
                dlg.FileName,
                _settings,
                GameProfiles,
                _packageCatalogService.LoadInstalledHistory(),
                _packageCatalogService.GetIgnoredUpdateAppIds());
            ShowNotice($"Configurações exportadas para {dlg.FileName}.");
        }
        catch (Exception ex)
        {
            ShowNotice(AppErrorCatalog.FormatMessage(AppErrorCode.ProfileImportExportFailed, ex.Message), isError: true);
        }
    }

    [RelayCommand]
    private void ImportProfiles()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar configurações e perfis",
            Filter = "Arquivo PC Control Hub (*.pch)|*.pch"
        };
        if (dlg.ShowDialog() != true) return;

        var inspection = ProfileExportService.InspectFile(dlg.FileName);
        if (!inspection.IsValid || inspection.Bundle == null)
        {
            ShowNotice(AppErrorCatalog.FormatMessage(AppErrorCode.ProfileImportExportFailed, inspection.ErrorMessage ?? "Arquivo .pch inválido ou corrompido."), isError: true);
            return;
        }

        var bundle = inspection.Bundle;
        OpenConfirmationModal(
            "Confirmar importação de backup",
            inspection.ConfirmationSummary ?? "Deseja substituir suas configurações atuais por este backup?",
            RiskLevel.Medium,
            () =>
            {
                var (ok, err) = ProfileExportService.ApplyBundleTransactionally(_dataStore, bundle);
                if (!ok)
                {
                    ShowNotice(AppErrorCatalog.FormatMessage(AppErrorCode.ProfileImportExportFailed, err ?? "Falha ao gravar dados importados."), isError: true);
                    return Task.CompletedTask;
                }

                var reloaded = _settingsService.Load();
                _settings.IncludeBetaUpdates = reloaded.IncludeBetaUpdates;
                _settings.Overlay = reloaded.Overlay ?? new OverlaySettings();
                _settings.MinimizeToTrayOnClose = reloaded.MinimizeToTrayOnClose;
                _settings.StartMinimizedToTray = reloaded.StartMinimizedToTray;

                LoadSettingsIntoProperties();
                ReloadInstalledAppHistory();
                ReloadGameProfiles();
                _overlayAutoEnabledByGame = false;
                SetOverlayActive(_settings.Overlay.IsEnabled, persistPreference: false, showNotice: false);

                ShowNotice($"Backup importado com sucesso ({GameProfiles.Count} perfil(is) de jogos e preferências).");
                return Task.CompletedTask;
            },
            confirmText: "Importar backup");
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
        _noticeTimer.Stop();
        HasNotice = false;
        NoticeIsError = false;
        NoticeMessage = string.Empty;
    }

    public void ReportError(AppErrorCode code, string? detail = null)
        => ShowNotice(AppErrorCatalog.FormatMessage(code, detail), isError: true);

    private void ShowNotice(string message, bool isError = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        bool detectedError = isError || message.StartsWith("[PCH-", StringComparison.OrdinalIgnoreCase);
        NoticeIsError = detectedError;
        NoticeMessage = message;
        HasNotice = true;

        _noticeTimer.Stop();
        _noticeTimer.Interval = TimeSpan.FromSeconds(detectedError ? 7.0 : 4.5);
        _noticeTimer.Start();
    }

    private async Task RunMaintenanceCommandInternalAsync(string exe, string args, string title)
    {
        MaintenanceOutputLines.Clear();
        MaintenanceOutputLines.Add($"> {exe} {args}");

        if (!ElevationHelperService.IsCurrentProcessElevated())
        {
            PrivilegedActionKind? kind = exe.ToLowerInvariant() switch
            {
                "ipconfig.exe" => PrivilegedActionKind.FlushDns,
                "sfc.exe" => PrivilegedActionKind.SfcScan,
                "dism.exe" => PrivilegedActionKind.DismRestoreHealth,
                _ => null
            };

            if (kind.HasValue)
            {
                MaintenanceOutputLines.Add("Solicitando elevação administrativa sob demanda (UAC)...");
                var elevRes = await ElevationHelperService.InvokeElevatedActionAsync(kind.Value);
                MaintenanceOutputLines.Add(elevRes.Summary);
                if (elevRes.Success) ReloadAuditLogs();
                ShowNotice(elevRes.Summary, isError: !elevRes.Success);
                return;
            }
        }

        var res = await _maintenanceService.RunMaintenanceCommandAsync(
            exe,
            args,
            title,
            line => System.Windows.Application.Current?.Dispatcher.Invoke(() => MaintenanceOutputLines.Add(line)));

        ShowNotice(res.Summary, isError: !res.Success);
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

    public void Dispose()
    {
        _pingCts?.Cancel();
        _speedCts?.Cancel();
        _sensorTimer.Stop();
        _gameTimer.Stop();
        _noticeTimer.Stop();
        _overlayWindow?.Close();
        _frameMonitorService.Dispose();
        _sensorService.Dispose();
    }
}
