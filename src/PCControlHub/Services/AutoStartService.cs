using System.Diagnostics;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class AutoStartService
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PCControlHub";
    private const string LegacyTaskName = "PCControlHub_AutoStart";
    private readonly AuditLoggerService _logger;

    public AutoStartService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public static string BuildRunCommand(string exePath, bool startMinimized)
        => startMinimized ? $"\"{exePath}\" --minimized" : $"\"{exePath}\"";

    public Task<bool> IsAutoStartEnabledAsync()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RunKeyPath, writable: false);
            var val = key?.GetValue(ValueName) as string;
            return Task.FromResult(!string.IsNullOrWhiteSpace(val));
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public async Task<CommandExecutionResult> SetAutoStartEnabledAsync(bool enabled, bool startMinimized)
    {
        // Remove tarefa legada do Agendador de Tarefas, se existir
        await TryDeleteLegacyScheduledTaskAsync();

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RunKeyPath, writable: true);
            if (key == null)
                return new CommandExecutionResult(-1, false,
                    AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, "Chave de inicialização do Windows indisponível."),
                    AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                    return new CommandExecutionResult(-1, false,
                        AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, "Executável não localizado."),
                        AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));

                string command = BuildRunCommand(exePath, startMinimized);
                key.SetValue(ValueName, command, RegistryValueKind.String);
                _logger.RecordAction("Sistema", "Ativada inicialização com o Windows", newValue: command);
                return new CommandExecutionResult(0, true, "Inicialização com o Windows ativada.");
            }
            else
            {
                if (key.GetValue(ValueName) != null)
                    key.DeleteValue(ValueName, throwOnMissingValue: false);

                _logger.RecordAction("Sistema", "Desativada inicialização com o Windows", newValue: "Removida");
                return new CommandExecutionResult(0, true, "Inicialização com o Windows desativada.");
            }
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false,
                AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, ex.Message),
                AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));
        }
    }

    private static async Task TryDeleteLegacyScheduledTaskAsync()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{LegacyTaskName}\" /F",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
                await proc.WaitForExitAsync();
        }
        catch { }
    }
}
