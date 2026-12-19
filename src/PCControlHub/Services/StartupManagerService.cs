using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class StartupManagerService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string BackupSubKey = @"Software\PCControlHub\DisabledStartup";
    private readonly AuditLoggerService _logger;
    private readonly string _disabledFolderBackupDir;

    public StartupManagerService(AuditLoggerService logger, string? baseDirectory = null)
    {
        _logger = logger;
        string root = baseDirectory ?? AppPaths.DataDirectory;
        _disabledFolderBackupDir = Path.Combine(root, "disabled-startup");
    }

    public Task<IReadOnlyList<StartupEntryItem>> GetStartupEntriesAsync() => Task.Run<IReadOnlyList<StartupEntryItem>>(() =>
    {
        var items = new List<StartupEntryItem>();

        // 1. Registro (HKCU/HKLM Run + backups desativados)
        ReadRunKey(RegistryHive.CurrentUser, "HKCU", RunSubKey, true, items);
        ReadRunKey(RegistryHive.LocalMachine, "HKLM", RunSubKey, true, items);
        ReadRunKey(RegistryHive.CurrentUser, "HKCU", BackupSubKey, false, items);

        // 2. Pastas de Inicialização (Usuário + Comum + backup desativado)
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Pasta Inicializar (Usuário)", true, items);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Pasta Inicializar (Todos)", true, items);
        ReadDisabledStartupFolderBackup(items);

        // 3. Tarefas Agendadas não-sistema (usuário/terceiros)
        ReadUserScheduledTasks(items);

        return items.OrderBy(i => i.Source).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    });

    public static string BuildEntryKey(StartupEntryItem item) =>
        $"{(int)item.Source}|{item.RegistryHive}|{item.Name}";

    public static bool RequiresElevation(StartupEntryItem item)
    {
        if (item.Source == StartupEntrySource.RegistryRun)
            return string.Equals(item.RegistryHive, "HKLM", StringComparison.OrdinalIgnoreCase);

        if (item.Source == StartupEntrySource.StartupFolder)
        {
            if (item.Location.Contains("Todos", StringComparison.OrdinalIgnoreCase))
                return true;

            string commonStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            if (!string.IsNullOrWhiteSpace(commonStartup)
                && item.Command.StartsWith(commonStartup, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<CommandExecutionResult> ToggleStartupEntryByKeyAsync(string encodedKey)
    {
        var entries = await GetStartupEntriesAsync();
        var match = entries.FirstOrDefault(e => string.Equals(BuildEntryKey(e), encodedKey, StringComparison.OrdinalIgnoreCase));
        if (match == null)
            return new CommandExecutionResult(-1, false, "Entrada de inicialização não encontrada para alteração.");

        return ToggleStartupEntry(match);
    }

    public CommandExecutionResult ToggleStartupEntry(StartupEntryItem item)
    {
        if (!item.CanToggle)
            return new CommandExecutionResult(-1, false, "Esta entrada protegida não suporta alteração direta.");

        return item.Source switch
        {
            StartupEntrySource.RegistryRun => ToggleRegistryEntry(item),
            StartupEntrySource.StartupFolder => ToggleStartupFolderEntry(item),
            StartupEntrySource.ScheduledTask => ToggleScheduledTaskEntry(item),
            _ => new CommandExecutionResult(-1, false, "Tipo de entrada de inicialização não suportado.")
        };
    }

    private CommandExecutionResult ToggleRegistryEntry(StartupEntryItem item)
    {
        try
        {
            if (item.IsEnabled)
            {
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

    private CommandExecutionResult ToggleStartupFolderEntry(StartupEntryItem item)
    {
        try
        {
            Directory.CreateDirectory(_disabledFolderBackupDir);
            string fileName = Path.GetFileName(item.Command);
            string backupFile = Path.Combine(_disabledFolderBackupDir, fileName);
            string metaFile = backupFile + ".origin";

            if (item.IsEnabled)
            {
                if (!File.Exists(item.Command))
                    return new CommandExecutionResult(-1, false, $"Arquivo '{fileName}' não encontrado na pasta de inicialização.");

                File.WriteAllText(metaFile, item.Command);
                File.Move(item.Command, backupFile, overwrite: true);
                item.IsEnabled = false;
                _logger.RecordAction("Inicialização", $"Desativado atalho de inicialização {item.Name}", previousValue: item.Command, newValue: "Desativado");
                return new CommandExecutionResult(0, true, $"Atalho '{item.Name}' movido para backup e desativado.");
            }
            else
            {
                if (!File.Exists(backupFile) || !File.Exists(metaFile))
                    return new CommandExecutionResult(-1, false, $"Backup de '{item.Name}' não encontrado.");

                string originalPath = File.ReadAllText(metaFile).Trim();
                string? targetDir = Path.GetDirectoryName(originalPath);
                if (!string.IsNullOrWhiteSpace(targetDir))
                    Directory.CreateDirectory(targetDir);

                File.Move(backupFile, originalPath, overwrite: true);
                File.Delete(metaFile);
                item.IsEnabled = true;
                _logger.RecordAction("Inicialização", $"Reativado atalho de inicialização {item.Name}", newValue: originalPath);
                return new CommandExecutionResult(0, true, $"Atalho '{item.Name}' restaurado na pasta de inicialização.");
            }
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.StartupEntryToggleFailed, ex.Message), AppErrorCatalog.GetCodeString(AppErrorCode.StartupEntryToggleFailed));
        }
    }

    private CommandExecutionResult ToggleScheduledTaskEntry(StartupEntryItem item)
    {
        try
        {
            string flag = item.IsEnabled ? "/DISABLE" : "/ENABLE";
            var (code, err) = RunSchtasks($"/Change /TN \"{item.Command}\" {flag}");
            if (code != 0)
                return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.StartupEntryToggleFailed, string.IsNullOrWhiteSpace(err) ? $"Código {code}" : err), AppErrorCatalog.GetCodeString(AppErrorCode.StartupEntryToggleFailed));

            item.IsEnabled = !item.IsEnabled;
            _logger.RecordAction(
                "Inicialização",
                item.IsEnabled ? $"Reativada tarefa agendada {item.Name}" : $"Desativada tarefa agendada {item.Name}",
                previousValue: item.IsEnabled ? "Desativada" : "Ativa",
                newValue: item.IsEnabled ? "Ativa" : "Desativada");
            return new CommandExecutionResult(0, true, item.IsEnabled ? $"Tarefa '{item.Name}' reativada." : $"Tarefa '{item.Name}' desativada.");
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
                    Source = StartupEntrySource.RegistryRun,
                    CanToggle = true,
                    IsEnabled = enabled
                });
            }
        }
        catch { }
    }

    private static void ReadStartupFolder(string folderPath, string locationLabel, bool enabled, List<StartupEntryItem> target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;
            foreach (string file in Directory.GetFiles(folderPath))
            {
                string fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                target.Add(new StartupEntryItem
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    Command = file,
                    Location = locationLabel,
                    Source = StartupEntrySource.StartupFolder,
                    CanToggle = true,
                    IsEnabled = enabled
                });
            }
        }
        catch { }
    }

    private void ReadDisabledStartupFolderBackup(List<StartupEntryItem> target)
    {
        try
        {
            if (!Directory.Exists(_disabledFolderBackupDir)) return;
            foreach (string meta in Directory.GetFiles(_disabledFolderBackupDir, "*.origin"))
            {
                string backupFile = meta[..^".origin".Length];
                if (!File.Exists(backupFile)) continue;
                string originalPath = File.ReadAllText(meta).Trim();

                target.Add(new StartupEntryItem
                {
                    Name = Path.GetFileNameWithoutExtension(backupFile),
                    Command = originalPath,
                    Location = "Pasta Inicializar (Backup)",
                    Source = StartupEntrySource.StartupFolder,
                    CanToggle = true,
                    IsEnabled = false
                });
            }
        }
        catch { }
    }

    private static void ReadUserScheduledTasks(List<StartupEntryItem> target)
    {
        try
        {
            var (code, output) = RunSchtasks("/Query /FO CSV /NH", captureStdOut: true);
            if (code != 0 || string.IsNullOrWhiteSpace(output)) return;

            foreach (var item in ParseScheduledTasksCsv(output))
                target.Add(item);
        }
        catch { }
    }

    public static IReadOnlyList<StartupEntryItem> ParseScheduledTasksCsv(string csvOutput)
    {
        var list = new List<StartupEntryItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawLine in csvOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (!line.StartsWith('"')) continue;

            // Formato CSV: "TaskName","Next Run Time","Status"
            var cols = line.Split("\",\"");
            if (cols.Length < 3) continue;

            string taskPath = cols[0].Trim('"').Trim();
            string status = cols[2].Trim('"').Trim();

            // Filtra apenas tarefas na raiz (não tarefas internas da pasta \Microsoft\Windows\...)
            if (!taskPath.StartsWith('\\') || taskPath.Count(c => c == '\\') > 1)
                continue;
            if (taskPath.Equals("\\PCControlHub_WeeklyReview", StringComparison.OrdinalIgnoreCase))
                continue;

            string shortName = taskPath.TrimStart('\\');
            if (string.IsNullOrWhiteSpace(shortName) || !seen.Add(shortName))
                continue;

            bool isDisabled = status.Contains("Disabled", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Desabilit", StringComparison.OrdinalIgnoreCase)
                || status.Contains("Desativ", StringComparison.OrdinalIgnoreCase);

            list.Add(new StartupEntryItem
            {
                Name = shortName,
                Command = taskPath,
                Location = "Agendador de Tarefas",
                Source = StartupEntrySource.ScheduledTask,
                CanToggle = true,
                IsEnabled = !isDisabled
            });

            if (list.Count >= 25) break;
        }

        return list;
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments, bool captureStdOut = false)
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
        if (proc == null) return (-1, string.Empty);
        string text = captureStdOut ? proc.StandardOutput.ReadToEnd() : proc.StandardError.ReadToEnd();
        proc.WaitForExit(5000);
        return (proc.ExitCode, text.Trim());
    }
}
