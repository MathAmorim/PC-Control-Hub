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
            bool isScheduledCleanup = e.Args.Any(a => string.Equals(a, "--scheduled-cleanup", StringComparison.OrdinalIgnoreCase));

            if (!isScheduledCleanup && SingleInstanceService.IsAlreadyRunning())
            {
                new SingleInstanceService().NotifyExistingInstanceToRestore();
                Shutdown(0);
                return;
            }

            if (!IsRunningAsAdministrator() && !e.Args.Any(a => string.Equals(a, "--no-elevate", StringComparison.OrdinalIgnoreCase)))
            {
                RelaunchElevated(e.Args);
                Shutdown(0);
                return;
            }

            if (isScheduledCleanup)
            {
                await RunScheduledCleanupAsync();
                Shutdown(0);
                return;
            }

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
        var logger = new AuditLoggerService();
        var cleanup = new CleanupService(logger);
        var maintenance = new MaintenanceService(logger);

        var (freedBytes, deleted) = await cleanup.CleanTempFilesAsync();
        await maintenance.RunMaintenanceCommandAsync("ipconfig.exe", "/flushdns", "Revisão Semanal (Cache DNS)", _ => { });
        logger.RecordAction(
            "Revisão Semanal",
            "Limpeza semanal automática concluída",
            newValue: $"{deleted} arquivo(s) · {freedBytes / 1024d / 1024d:F1} MB liberados");
    }
}
