using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed record AutoStartState(bool IsEnabled, bool StartMinimized, bool IsLegacyHklm = false);

public sealed class AutoStartService
{
    public const string ShortcutFileName = "PC Control Hub.lnk";
    private const string LegacyRunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "PCControlHub";
    private const string LegacyTaskName = "PCControlHub_AutoStart";

    private readonly AuditLoggerService _logger;
    private readonly string _startupFolderPath;
    private readonly bool _checkLegacyHklm;

    public AutoStartService(AuditLoggerService logger, string? startupFolderOverride = null)
    {
        _logger = logger;
        _checkLegacyHklm = string.IsNullOrWhiteSpace(startupFolderOverride);
        _startupFolderPath = string.IsNullOrWhiteSpace(startupFolderOverride)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Startup)
            : startupFolderOverride;
    }

    public string ShortcutPath => Path.Combine(_startupFolderPath, ShortcutFileName);

    public static string BuildRunCommand(string exePath, bool startMinimized)
        => startMinimized ? $"\"{exePath}\" --minimized" : $"\"{exePath}\"";

    public static string BuildShortcutArguments(bool startMinimized)
        => startMinimized ? "--minimized" : string.Empty;

    public static AutoStartState ParseRunCommandState(string? rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
            return new AutoStartState(false, false);

        bool minimized = rawCommand.Contains("--minimized", StringComparison.OrdinalIgnoreCase);
        return new AutoStartState(true, minimized);
    }

    public static AutoStartState ParseShortcutArguments(string? arguments)
    {
        bool minimized = !string.IsNullOrWhiteSpace(arguments)
            && arguments.Contains("--minimized", StringComparison.OrdinalIgnoreCase);
        return new AutoStartState(true, minimized);
    }

    public static string ResolveElevationArgument(bool enabled, bool startMinimized)
        => !enabled ? "disable" : (startMinimized ? "enable-minimized" : "enable");

    public bool HasLegacyHklmEntry()
    {
        if (!_checkLegacyHklm) return false;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(LegacyRunKeyPath, writable: false);
            var val = key?.GetValue(LegacyValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public Task<AutoStartState> GetAutoStartStateAsync()
    {
        try
        {
            if (File.Exists(ShortcutPath))
            {
                string args = ReadShortcutArguments(ShortcutPath);
                return Task.FromResult(ParseShortcutArguments(args));
            }

            if (_checkLegacyHklm)
            {
                using var key = Registry.LocalMachine.OpenSubKey(LegacyRunKeyPath, writable: false);
                var legacyVal = key?.GetValue(LegacyValueName) as string;
                if (!string.IsNullOrWhiteSpace(legacyVal))
                {
                    var parsed = ParseRunCommandState(legacyVal);
                    return Task.FromResult(parsed with { IsLegacyHklm = true });
                }
            }

            return Task.FromResult(new AutoStartState(false, false));
        }
        catch
        {
            return Task.FromResult(new AutoStartState(false, false));
        }
    }

    public async Task<bool> IsAutoStartEnabledAsync() => (await GetAutoStartStateAsync()).IsEnabled;

    public Task<CommandExecutionResult> SetAutoStartEnabledAsync(
        bool enabled,
        bool startMinimized,
        string? executablePathOverride = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_startupFolderPath))
            {
                return Task.FromResult(new CommandExecutionResult(-1, false,
                    AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, "Pasta Inicializar do usuário não localizada."),
                    AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed)));
            }

            if (enabled)
            {
                string? exePath = executablePathOverride ?? Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return Task.FromResult(new CommandExecutionResult(-1, false,
                        AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, "Executável não localizado."),
                        AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed)));
                }

                Directory.CreateDirectory(_startupFolderPath);
                string args = BuildShortcutArguments(startMinimized);
                CreateOrUpdateShortcut(ShortcutPath, exePath, args);

                // Se já estiver elevado e houver entrada legada em HKLM, limpa silenciosamente sem afetar terceiros
                if (_checkLegacyHklm && ElevationHelperService.IsCurrentProcessElevated())
                    TryRemoveLegacyHklmEntryInternal();

                _logger.RecordAction("Sistema", "Atualizada inicialização com o Windows (pasta Inicializar)",
                    newValue: string.IsNullOrWhiteSpace(args) ? ShortcutPath : $"{ShortcutPath} ({args})");

                return Task.FromResult(new CommandExecutionResult(0, true, startMinimized
                    ? "Inicialização com o Windows ativada (iniciar minimizado)."
                    : "Inicialização com o Windows ativada."));
            }
            else
            {
                if (File.Exists(ShortcutPath))
                    File.Delete(ShortcutPath);

                if (_checkLegacyHklm && ElevationHelperService.IsCurrentProcessElevated())
                    TryRemoveLegacyHklmEntryInternal();

                _logger.RecordAction("Sistema", "Desativada inicialização com o Windows", newValue: "Removida");
                return Task.FromResult(new CommandExecutionResult(0, true, "Inicialização com o Windows desativada."));
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(new CommandExecutionResult(-1, false,
                AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, ex.Message),
                AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed)));
        }
    }

    public async Task<CommandExecutionResult> RemoveLegacySystemAutoStartAsync()
    {
        await TryDeleteLegacyScheduledTaskAsync();
        bool removed = TryRemoveLegacyHklmEntryInternal();
        if (removed)
        {
            _logger.RecordAction("Sistema", "Removida entrada legada de inicialização (HKLM)", newValue: "Removida");
            return new CommandExecutionResult(0, true, "Entrada legada de inicialização removida.");
        }
        return new CommandExecutionResult(-1, false,
            AppErrorCatalog.FormatMessage(AppErrorCode.AutoStartConfigFailed, "Não foi possível remover a entrada legada em HKLM."),
            AppErrorCatalog.CodeOf(AppErrorCode.AutoStartConfigFailed));
    }

    private static bool TryRemoveLegacyHklmEntryInternal()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(LegacyRunKeyPath, writable: true);
            if (key == null) return false;
            if (key.GetValue(LegacyValueName) != null)
                key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CreateOrUpdateShortcut(string shortcutPath, string targetExePath, string arguments)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
            throw new InvalidOperationException("WScript.Shell indisponível para criar atalho.");

        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Não foi possível inicializar WScript.Shell.");
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetExePath;
        shortcut.Arguments = arguments;
        shortcut.WorkingDirectory = Path.GetDirectoryName(targetExePath) ?? string.Empty;
        shortcut.Description = "Iniciar PC Control Hub com o Windows";
        shortcut.IconLocation = $"{targetExePath},0";
        shortcut.Save();
    }

    private static string ReadShortcutArguments(string shortcutPath)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return string.Empty;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell == null) return string.Empty;
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        return shortcut.Arguments as string ?? string.Empty;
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
