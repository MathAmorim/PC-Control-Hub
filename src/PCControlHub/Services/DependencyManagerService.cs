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
                return new CommandExecutionResult(-1, false, "Não foi possível iniciar o winget para instalar o PawnIO.");

            string stdout = await process.StandardOutput.ReadToEndAsync();
            string stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            bool success = process.ExitCode == 0 || IsPawnIOInstalled();
            _logger.RecordAction(
                "Dependências",
                "Instalação do driver PawnIO via winget",
                previousValue: "Ausente",
                newValue: success ? "Instalado" : $"Falha (código {process.ExitCode})");

            if (success)
                return new CommandExecutionResult(0, true, "Driver PawnIO instalado com sucesso. Reinicie a leitura de sensores.");

            return new CommandExecutionResult(
                process.ExitCode,
                false,
                string.IsNullOrWhiteSpace(stderr) ? $"Falha na instalação (código {process.ExitCode}). {stdout}" : stderr.Trim());
        }
        catch (Exception ex)
        {
            _logger.LogDiagnostic($"Erro ao instalar PawnIO: {ex.Message}");
            return new CommandExecutionResult(-1, false, $"Erro ao executar instalação do PawnIO: {ex.Message}");
        }
    }
}
