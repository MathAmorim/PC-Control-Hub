using System.Diagnostics;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class AutoStartService
{
    private const string TaskName = "PCControlHub_AutoStart";
    private readonly AuditLoggerService _logger;

    public AutoStartService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public async Task<bool> IsAutoStartEnabledAsync()
    {
        int code = await RunSchtasksAsync($"/Query /TN \"{TaskName}\"");
        return code == 0;
    }

    public async Task<CommandExecutionResult> SetAutoStartEnabledAsync(bool enabled, bool startMinimized)
    {
        if (enabled)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, "Executável não localizado."), AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));

            string arg = startMinimized ? " --minimized" : string.Empty;
            string args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"{arg}\" /SC ONLOGON /RL HIGHEST /F";
            int code = await RunSchtasksAsync(args);
            if (code == 0)
            {
                _logger.RecordAction("Sistema", "Ativada inicialização com o Windows", newValue: TaskName);
                return new CommandExecutionResult(0, true, "Inicialização com o Windows ativada.");
            }
            return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, $"Código {code}."), AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));
        }
        else
        {
            int code = await RunSchtasksAsync($"/Delete /TN \"{TaskName}\" /F");
            if (code == 0)
            {
                _logger.RecordAction("Sistema", "Desativada inicialização com o Windows", newValue: "Removida");
                return new CommandExecutionResult(0, true, "Inicialização com o Windows desativada.");
            }
            return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, $"Código {code}."), AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));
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
