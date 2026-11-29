using System.Windows;
using PCControlHub.Services;

namespace PCControlHub;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => string.Equals(a, "--scheduled-cleanup", StringComparison.OrdinalIgnoreCase)))
        {
            await RunScheduledCleanupAsync();
            Shutdown(0);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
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
