using System.IO;
using System.Windows;
using System.Windows.Threading;
using PCControlHub.Services;

namespace PCControlHub;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        base.OnStartup(e);

        try
        {
            if (e.Args.Any(a => string.Equals(a, "--scheduled-cleanup", StringComparison.OrdinalIgnoreCase)))
            {
                await RunScheduledCleanupAsync();
                Shutdown(0);
                return;
            }

            var settings = new AppSettingsService().Load();
            bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase))
                                  || settings.StartMinimizedToTray;

            var window = new MainWindow(startMinimized);
            MainWindow = window;
            if (!startMinimized)
                window.Show();
        }
        catch (Exception ex)
        {
            HandleFatalException("Startup", ex, isTerminating: true);
            Shutdown(1);
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string logPath = WriteCrashLog("UI Thread (DispatcherUnhandledException)", e.Exception);
        MessageBox.Show(
            $"Ocorreu um erro inesperado na interface:\n\n{e.Exception.Message}\n\nDetalhes completos salvos em:\n{logPath}",
            $"{AppInfo.ProductName} — Erro Inesperado",
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        // Mantém o aplicativo aberto após informar o motivo do erro
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Erro desconhecido");
        HandleFatalException("AppDomain.UnhandledException", ex, e.IsTerminating);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("Background Task (UnobservedTaskException)", e.Exception);
        e.SetObserved();
    }

    private static void HandleFatalException(string source, Exception ex, bool isTerminating)
    {
        string logPath = WriteCrashLog(source, ex);
        try
        {
            MessageBox.Show(
                $"Ocorreu um erro inesperado ({source}):\n\n{ex.Message}\n\nDetalhes completos salvos em:\n{logPath}",
                $"{AppInfo.ProductName} — Relatório de Erro",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch { }
    }

    private static string WriteCrashLog(string source, Exception ex)
    {
        string logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PCControlHub",
            "logs");

        string crashFile = Path.Combine(logsDir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        try
        {
            Directory.CreateDirectory(logsDir);
            string content =
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {AppInfo.ProductName} v{AppInfo.Version}{Environment.NewLine}" +
                $"Origem: {source}{Environment.NewLine}" +
                $"Exceção: {ex.GetType().FullName}: {ex.Message}{Environment.NewLine}" +
                $"StackTrace:{Environment.NewLine}{ex}{Environment.NewLine}";

            File.WriteAllText(crashFile, content);
            new AuditLoggerService().LogDiagnostic($"CRASH [{source}] {ex.GetType().Name}: {ex.Message} -> {crashFile}");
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
        await maintenance.RunMaintenanceCommandAsync("ipconfig.exe", "/flushdns", "Revisão Semanal (FlushDNS)", _ => { });
        logger.RecordAction(
            "Revisão Semanal",
            "Limpeza semanal automática concluída",
            newValue: $"{deleted} arquivo(s) · {freedBytes / 1024d / 1024d:F1} MB liberados");
    }
}
