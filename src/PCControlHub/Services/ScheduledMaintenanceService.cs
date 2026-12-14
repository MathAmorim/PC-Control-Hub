using System.Diagnostics;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class ScheduledMaintenanceService
{
    private const string TaskName = "PCControlHub_WeeklyReview";
    private readonly AuditLoggerService _logger;

    public ScheduledMaintenanceService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public async Task<bool> IsWeeklyReviewEnabledAsync()
    {
        int code = await RunSchtasksAsync($"/Query /TN \"{TaskName}\"");
        return code == 0;
    }

    public async Task<CommandExecutionResult> SetWeeklyReviewEnabledAsync(bool enabled)
    {
        if (enabled)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.WeeklyScheduleFailed, "Executável não localizado."), AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));

            string args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --scheduled-cleanup\" /SC WEEKLY /D SUN /ST 10:00 /RL HIGHEST /F";
            int code = await RunSchtasksAsync(args);
            if (code == 0)
            {
                _logger.RecordAction("Manutenção", "Ativada Revisão Semanal automática (Domingos 10:00)", newValue: TaskName);
                return new CommandExecutionResult(0, true, "Revisão Semanal agendada para todos os domingos às 10:00.");
            }
            return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.WeeklyScheduleFailed, $"Código {code}."), AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));
        }
        else
        {
            int code = await RunSchtasksAsync($"/Delete /TN \"{TaskName}\" /F");
            if (code == 0)
            {
                _logger.RecordAction("Manutenção", "Desativada Revisão Semanal automática", newValue: "Removida");
                return new CommandExecutionResult(0, true, "Revisão Semanal automática desativada.");
            }
            return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.WeeklyScheduleFailed, $"Código {code}."), AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));
        }
    }

    private static async Task<int> RunSchtasksAsync(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return -1;
            await proc.WaitForExitAsync();
            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }
}
