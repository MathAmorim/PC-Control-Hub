using System.IO;
using System.Management;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class RestorePointService
{
    private readonly AuditLoggerService _logger;
    private bool _createdInSession;

    public RestorePointService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public Task<CommandExecutionResult> CreateRestorePointAsync(string description, bool force = false) => Task.Run(() =>
    {
        if (_createdInSession && !force)
            return new CommandExecutionResult(0, true, "Ponto de restauração já criado nesta sessão.");

        try
        {
            // Libera trava padrão de 24h do Windows entre pontos de restauração (mesma estratégia de shell/setup.ps1)
            using (var srKey = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore"))
            {
                srKey?.SetValue("SystemRestorePointCreationFrequency", 0, RegistryValueKind.DWord);
            }

            string systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            EnableSystemRestore(systemDrive);

            using var restoreClass = new ManagementClass(new ManagementPath(@"\\.\root\default:SystemRestore"));
            using var inParams = restoreClass.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = description;
            inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
            inParams["EventType"] = 100;        // BEGIN_SYSTEM_CHANGE

            using var outParams = restoreClass.InvokeMethod("CreateRestorePoint", inParams, null);
            uint returnValue = outParams?["ReturnValue"] != null ? Convert.ToUInt32(outParams["ReturnValue"]) : 1;

            if (returnValue == 0)
            {
                _createdInSession = true;
                _logger.RecordAction(
                    "Segurança",
                    "Criação de Ponto de Restauração do Windows",
                    newValue: description);
                return new CommandExecutionResult(0, true, $"Ponto de restauração \"{description}\" criado com sucesso.");
            }

            return new CommandExecutionResult((int)returnValue, false, AppErrorCatalog.FormatMessage(AppErrorCode.RestorePointFailed, $"Código {returnValue}."), AppErrorCatalog.CodeOf(AppErrorCode.RestorePointFailed));
        }
        catch (Exception ex)
        {
            _logger.LogDiagnostic($"[{AppErrorCatalog.CodeOf(AppErrorCode.RestorePointFailed)}] Falha ao criar ponto de restauração: {ex.Message}");
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.RestorePointFailed, ex.Message), AppErrorCatalog.CodeOf(AppErrorCode.RestorePointFailed));
        }
    });

    private static void EnableSystemRestore(string drive)
    {
        try
        {
            using var restoreClass = new ManagementClass(new ManagementPath(@"\\.\root\default:SystemRestore"));
            using var inParams = restoreClass.GetMethodParameters("Enable");
            inParams["Drive"] = drive;
            restoreClass.InvokeMethod("Enable", inParams, null);
        }
        catch
        {
            // Caso já esteja habilitado ou restrito, o CreateRestorePoint reportará o status real
        }
    }
}
