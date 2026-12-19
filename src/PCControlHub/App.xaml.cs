using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using PCControlHub.Models;
using PCControlHub.Services;
using PCControlHub.Views;

namespace PCControlHub;

public partial class App : Application
{
    private SingleInstanceService? _singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        base.OnStartup(e);

        try
        {
            if (e.Args.Any(a => string.Equals(a, "--elevated-action", StringComparison.OrdinalIgnoreCase)))
            {
                int helperExit = await ElevationHelperService.ExecuteHelperCommandAsync(e.Args);
                Shutdown(helperExit);
                return;
            }

            bool isScheduledCleanup = e.Args.Any(a => string.Equals(a, "--scheduled-cleanup", StringComparison.OrdinalIgnoreCase));

            if (!isScheduledCleanup && SingleInstanceService.IsAlreadyRunning())
            {
                new SingleInstanceService().NotifyExistingInstanceToRestore();
                Shutdown(0);
                return;
            }

            if (isScheduledCleanup)
            {
                await RunScheduledCleanupAsync();
                Shutdown(0);
                return;
            }

            // Aplica o tema salvo antes de exibir a janela principal (#11)
            try
            {
                var initialSettings = new AppSettingsService().Load();
                ThemeAndWindowService.ApplyTheme(initialSettings.ThemeMode);
            }
            catch { }

            _singleInstance = new SingleInstanceService();
            if (!_singleInstance.TryAcquirePrimary())
            {
                _singleInstance.NotifyExistingInstanceToRestore();
                _singleInstance.Dispose();
                _singleInstance = null;
                Shutdown(0);
                return;
            }

            bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

            var window = new MainWindow(startMinimized);
            _singleInstance.AttachRestoreHook(window, () => Dispatcher.Invoke(window.RestoreFromTray));
            MainWindow = window;
            if (!startMinimized)
                window.Show();
        }
        catch (Exception ex)
        {
            ShowErrorDialog(AppErrorCode.StartupFailure, ex);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static void RelaunchElevated(string[] args)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;

        string forwardedArgs = string.Join(" ", args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = forwardedArgs,
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // Usuário cancelou o prompt do UAC: encerra silenciosamente
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowErrorDialog(AppErrorCode.UiThreadUnhandled, e.Exception);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Erro desconhecido");
        ShowErrorDialog(AppErrorCode.DomainUnhandled, ex);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog(AppErrorCode.BackgroundTaskUnobserved, e.Exception);
        e.SetObserved();
    }

    private static void ShowErrorDialog(AppErrorCode code, Exception ex)
    {
        string logPath = WriteCrashLog(code, ex);
        var desc = AppErrorCatalog.Get(code);
        try
        {
            var dialog = new ErrorDialogWindow(code, ex.Message, logPath);
            var owner = Current?.MainWindow;
            if (owner != null && owner.IsLoaded && owner.IsVisible)
            {
                dialog.Owner = owner;
            }
            else
            {
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            dialog.ShowDialog();
        }
        catch
        {
            try
            {
                MessageBox.Show(
                    $"{AppErrorCatalog.FormatMessage(code, ex.Message)}\n\n{desc.SuggestedAction}\n\nLog salvo em:\n{logPath}",
                    $"{AppInfo.ProductName} · {desc.Code}",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch { }
        }
    }

    private static string WriteCrashLog(AppErrorCode code, Exception ex)
    {
        string codeStr = AppErrorCatalog.CodeOf(code);
        string logsDir = AppPaths.LogsDirectory;

        string crashFile = Path.Combine(logsDir, $"crash-{codeStr}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        try
        {
            Directory.CreateDirectory(logsDir);
            string content =
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {AppInfo.ProductName} v{AppInfo.Version}{Environment.NewLine}" +
                $"Código: {codeStr} ({AppErrorCatalog.Get(code).Title}){Environment.NewLine}" +
                $"Exceção: {ex.GetType().FullName}: {ex.Message}{Environment.NewLine}" +
                $"StackTrace:{Environment.NewLine}{ex}{Environment.NewLine}";

            File.WriteAllText(crashFile, content);
            new AuditLoggerService().LogDiagnostic($"[{codeStr}] {ex.GetType().Name}: {ex.Message} -> {crashFile}");
        }
        catch { }

        return crashFile;
    }

    private static async Task RunScheduledCleanupAsync()
    {
        var store = new AppDataStore();
        var logger = new AuditLoggerService(store);
        var cleanup = new CleanupService(logger);
        var maintenance = new MaintenanceService(logger);
        var packageCatalog = new PackageCatalogService(logger, store);

        try
        {
            var (freedBytes, deleted) = await cleanup.CleanTempFilesAsync();
            var dnsResult = await maintenance.RunMaintenanceCommandAsync("ipconfig.exe", "/flushdns", "Revisão Semanal (Cache DNS)", _ => { });
            var pendingUpdates = await packageCatalog.CheckSystemUpdatesForCheckupAsync();

            double freedMb = freedBytes / 1024d / 1024d;
            bool succeeded = dnsResult.Success;
            string? errorMessage = dnsResult.Success ? null : dnsResult.Summary;

            var summary = new WeeklyCheckupSummary
            {
                CheckedAt = DateTimeOffset.Now,
                Succeeded = succeeded,
                ErrorMessage = errorMessage,
                FreedMegabytes = freedMb,
                DeletedFiles = deleted,
                PendingUpdatesCount = pendingUpdates.Count,
                PendingUpdateNames = pendingUpdates.Take(5).Select(u => string.IsNullOrWhiteSpace(u.Name) ? u.Id : u.Name).ToList(),
                IsDismissed = false
            };

            store.Update(vault => vault.LastWeeklyCheckup = summary);

            string updatesDetail = pendingUpdates.Count > 0
                ? $" · {pendingUpdates.Count} app(s) com atualização disponível"
                : " · Aplicativos atualizados";

            logger.RecordAction(
                "Revisão Semanal",
                succeeded ? "Revisão semanal automática concluída" : "Revisão semanal concluída com erro",
                newValue: succeeded
                    ? $"{deleted} arquivo(s) · {freedMb:F1} MB liberados{updatesDetail}"
                    : errorMessage);

            if (pendingUpdates.Count > 0)
                await ShowWeeklyUpdatesNotificationAsync(pendingUpdates);
        }
        catch (Exception ex)
        {
            var failedSummary = new WeeklyCheckupSummary
            {
                CheckedAt = DateTimeOffset.Now,
                Succeeded = false,
                ErrorMessage = ex.Message,
                IsDismissed = false
            };
            store.Update(vault => vault.LastWeeklyCheckup = failedSummary);
            logger.RecordAction("Revisão Semanal", "Falha na revisão semanal automática", newValue: ex.Message);
        }
    }

    private static async Task ShowWeeklyUpdatesNotificationAsync(IReadOnlyList<WingetUpgradeEntry> pendingUpdates)
    {
        try
        {
            System.Drawing.Icon? icon = null;
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            icon ??= System.Drawing.SystemIcons.Information;

            string preview = string.Join(", ", pendingUpdates.Take(3).Select(u => string.IsNullOrWhiteSpace(u.Name) ? u.Id : u.Name));
            if (pendingUpdates.Count > 3)
                preview += $" e mais {pendingUpdates.Count - 3}";

            using var notify = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = AppInfo.ProductName,
                Visible = true
            };

            notify.ShowBalloonTip(
                5000,
                $"{AppInfo.ProductName} · Revisão semanal",
                $"{pendingUpdates.Count} aplicativo(s) com atualização disponível: {preview}. Abra o app para atualizar.",
                System.Windows.Forms.ToolTipIcon.Info);

            await Task.Delay(4500);
            notify.Visible = false;
        }
        catch
        {
            // Ignora caso a sessão não suporte notificações na bandeja
        }
    }
}
