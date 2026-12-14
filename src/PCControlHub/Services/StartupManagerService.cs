using System.IO;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class StartupManagerService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string BackupSubKey = @"Software\PCControlHub\DisabledStartup";
    private readonly AuditLoggerService _logger;

    public StartupManagerService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public Task<IReadOnlyList<StartupEntryItem>> GetStartupEntriesAsync() => Task.Run<IReadOnlyList<StartupEntryItem>>(() =>
    {
        var items = new List<StartupEntryItem>();

        ReadRunKey(RegistryHive.CurrentUser, "HKCU", RunSubKey, true, items);
        ReadRunKey(RegistryHive.LocalMachine, "HKLM", RunSubKey, true, items);
        ReadRunKey(RegistryHive.CurrentUser, "HKCU", BackupSubKey, false, items);

        return items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    });

    public CommandExecutionResult ToggleStartupEntry(StartupEntryItem item)
    {
        try
        {
            if (item.IsEnabled)
            {
                // Desativar: move valor do Run para BackupSubKey em HKCU (ou remove do HKLM salvando em HKCU Backup)
                using var sourceRoot = RegistryKey.OpenBaseKey(
                    item.RegistryHive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                    RegistryView.Registry64);
                using var runKey = sourceRoot.OpenSubKey(item.RegistrySubKey, writable: true);
                if (runKey == null)
                    return new CommandExecutionResult(-1, false, "Chave de inicialização não encontrada.");

                string? value = runKey.GetValue(item.Name)?.ToString();
                if (value == null)
                    return new CommandExecutionResult(-1, false, $"Entrada '{item.Name}' não encontrada.");

                using var backupKey = Registry.CurrentUser.CreateSubKey(BackupSubKey);
                backupKey?.SetValue(item.Name, $"{item.RegistryHive}|{value}", RegistryValueKind.String);
                runKey.DeleteValue(item.Name, throwOnMissingValue: false);

                item.IsEnabled = false;
                _logger.RecordAction(
                    "Inicialização",
                    $"Desativada inicialização automática de {item.Name}",
                    previousValue: $"{item.RegistryHive}|{item.Name}|{value}",
                    newValue: "Desativado",
                    revertType: AuditRevertType.StartupEntry);

                return new CommandExecutionResult(0, true, $"'{item.Name}' removido da inicialização.");
            }
            else
            {
                return RestoreStartupEntry(item.Name, recordAudit: true);
            }
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.StartupEntryToggleFailed, ex.Message), AppErrorCatalog.GetCodeString(AppErrorCode.StartupEntryToggleFailed));
        }
    }

    public CommandExecutionResult RestoreStartupEntry(string name, bool recordAudit = false)
    {
        try
        {
            using var backupKey = Registry.CurrentUser.OpenSubKey(BackupSubKey, writable: true);
            string? stored = backupKey?.GetValue(name)?.ToString();
            if (string.IsNullOrWhiteSpace(stored))
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.StartupEntryToggleFailed, $"Backup de '{name}' não encontrado."), AppErrorCatalog.GetCodeString(AppErrorCode.StartupEntryToggleFailed));

            string[] parts = stored.Split('|', 2);
            string hive = parts.Length == 2 ? parts[0] : "HKCU";
            string cmd = parts.Length == 2 ? parts[1] : stored;

            using var targetRoot = RegistryKey.OpenBaseKey(
                hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                RegistryView.Registry64);
            using var runKey = targetRoot.CreateSubKey(RunSubKey);
            runKey?.SetValue(name, cmd, RegistryValueKind.String);
            backupKey?.DeleteValue(name, throwOnMissingValue: false);

            if (recordAudit)
                _logger.RecordAction("Inicialização", $"Reativada inicialização de {name}", newValue: cmd);

            return new CommandExecutionResult(0, true, $"Inicialização de '{name}' restaurada.");
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.StartupEntryToggleFailed, ex.Message), AppErrorCatalog.GetCodeString(AppErrorCode.StartupEntryToggleFailed));
        }
    }

    private static void ReadRunKey(RegistryHive hive, string hiveLabel, string subKey, bool enabled, List<StartupEntryItem> target)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(subKey);
            if (key == null) return;

            foreach (string valueName in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(valueName)) continue;
                string rawVal = key.GetValue(valueName)?.ToString() ?? string.Empty;
                string displayCmd = rawVal;
                string actualHive = hiveLabel;

                if (!enabled && rawVal.Contains('|'))
                {
                    var parts = rawVal.Split('|', 2);
                    actualHive = parts[0];
                    displayCmd = parts[1];
                }

                target.Add(new StartupEntryItem
                {
                    Name = valueName,
                    Command = displayCmd,
                    Location = $"{actualHive}\\...\\Run",
                    RegistryHive = actualHive,
                    RegistrySubKey = RunSubKey,
                    IsEnabled = enabled
                });
            }
        }
        catch { }
    }
}
