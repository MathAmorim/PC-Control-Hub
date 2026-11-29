using System.Collections.ObjectModel;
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
    private readonly DispatcherTimer _sensorTimer;

    private Func<Task>? _pendingModalAction;
    private bool _pawnIODismissed;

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

        _auditLogger.LogsChanged += () => App.Current?.Dispatcher.Invoke(ReloadAuditLogs);

        _sensorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _sensorTimer.Tick += (_, _) => TickSensors();
    }

    public async Task InitializeAsync()
    {
        ReloadAuditLogs();
        await _sensorService.OpenAsync();
        TickSensors();
        _sensorTimer.Start();

        await RefreshSystemSnapshotAsync();
    }

    partial void OnSelectedPageIndexChanged(int value)
    {
        (CurrentPageTitle, CurrentPageSubtitle) = value switch
        {
            0 => ("Painel", "Visão geral da saúde e desempenho do sistema"),
            1 => ("Hardware Monitor", "Sensores em tempo real e especificações do PC"),
            2 => ("Otimizar", "Memória RAM, manutenção do Windows e energia"),
            3 => ("Configurações & Logs", "Histórico auditável, reversão e atualizações"),
            _ => ("Painel", "Visão geral do sistema")
        };
    }

    partial void OnHealthScoreChanged(int value) => OnPropertyChanged(nameof(ScoreStrokeDashOffset));

    private void TickSensors()
    {
        _sensorService.Refresh();
        MemorySnapshot = _memoryService.GetSnapshot();

        if (!_pawnIODismissed && _sensorService.NeedsPawnIODriver)
            ShowPawnIOBanner = true;
        else if (!_sensorService.NeedsPawnIODriver)
            ShowPawnIOBanner = false;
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
                    SelectedOptimizeTabIndex = 2;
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
            await RefreshSystemSnapshotAsync();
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
            var res = await _updateService.CheckForUpdatesAsync();
            ShowNotice(res.Message);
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

    private void OpenConfirmationModal(string title, string description, RiskLevel risk, Func<Task> onConfirm)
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

    public void Dispose()
    {
        _sensorTimer.Stop();
        _sensorService.Dispose();
    }
}
