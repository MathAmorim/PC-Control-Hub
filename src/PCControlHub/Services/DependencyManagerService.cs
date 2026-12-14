using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class DependencyManagerService
{
    private readonly AuditLoggerService _logger;

    public DependencyManagerService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public bool IsPawnIOInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (key != null) return true;

            string sysPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "PawnIO.sys");
            return File.Exists(sysPath);
        }
        catch
        {
            return false;
        }
    }

    public async Task<CommandExecutionResult> InstallPawnIOWithConsentAsync()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget",
                Arguments = "install --id Namazso.PawnIO --exact --silent --accept-package-agreements --accept-source-agreements",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null)
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.PawnIOInstallFailed, "Instalador de pacotes indisponível."), AppErrorCatalog.CodeOf(AppErrorCode.PawnIOInstallFailed));

            string stdout = await process.StandardOutput.ReadToEndAsync();
            string stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            bool success = process.ExitCode == 0 || IsPawnIOInstalled();
            _logger.RecordAction(
                "Dependências",
                "Instalação do driver PawnIO",
                previousValue: "Ausente",
                newValue: success ? "Instalado" : $"Falha ({AppErrorCatalog.CodeOf(AppErrorCode.PawnIOInstallFailed)})");

            if (success)
                return new CommandExecutionResult(0, true, "Driver PawnIO instalado com sucesso.");

            return new CommandExecutionResult(
                process.ExitCode,
                false,
                AppErrorCatalog.FormatMessage(AppErrorCode.PawnIOInstallFailed, string.IsNullOrWhiteSpace(stderr) ? $"Código {process.ExitCode}." : stderr.Trim()),
                AppErrorCatalog.CodeOf(AppErrorCode.PawnIOInstallFailed));
        }
        catch (Exception ex)
        {
            _logger.LogDiagnostic($"[{AppErrorCatalog.CodeOf(AppErrorCode.PawnIOInstallFailed)}] Erro ao instalar PawnIO: {ex.Message}");
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.PawnIOInstallFailed, ex.Message), AppErrorCatalog.CodeOf(AppErrorCode.PawnIOInstallFailed));
        }
    }
}
