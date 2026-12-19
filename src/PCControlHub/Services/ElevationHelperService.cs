using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public enum PrivilegedActionKind
{
    PurgeStandbyRam,
    FlushDns,
    SfcScan,
    DismRestoreHealth,
    SetPowerPlan,
    CreateRestorePoint,
    ConfigureWeeklyReview,
    ConfigureAutoStart,
    InstallTelemetryService,
    ApplyTweak,
    ToggleStartupEntry,
    RevertAuditEntry
}

/// <summary>
/// Gerencia execução sob demanda de operações privilegiadas com lista fechada (allowlist),
/// validação estrita de argumentos e tratamento explícito de cancelamento do UAC (#14).
/// </summary>
public static class ElevationHelperService
{
    public const int UacCancelledErrorCode = 1223;

    public static bool IsCurrentProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseAction(string? raw, out PrivilegedActionKind kind) =>
        Enum.TryParse(raw, ignoreCase: true, out kind) && Enum.IsDefined(kind);

    public static bool ValidateActionArgument(PrivilegedActionKind kind, string? argument, out string? error)
    {
        error = null;
        switch (kind)
        {
            case PrivilegedActionKind.PurgeStandbyRam:
            case PrivilegedActionKind.FlushDns:
            case PrivilegedActionKind.SfcScan:
            case PrivilegedActionKind.DismRestoreHealth:
            case PrivilegedActionKind.InstallTelemetryService:
                return true;

            case PrivilegedActionKind.SetPowerPlan:
                if (Guid.TryParse(argument, out _)) return true;
                error = "GUID do plano de energia inválido.";
                return false;

            case PrivilegedActionKind.CreateRestorePoint:
                if (string.IsNullOrWhiteSpace(argument) || argument.Length > 120 || argument.IndexOfAny(new[] { '"', '`', '$', ';', '|', '&' }) >= 0)
                {
                    error = "Descrição de ponto de restauração inválida.";
                    return false;
                }
                return true;

            case PrivilegedActionKind.ConfigureAutoStart:
                if (argument is "cleanup-legacy" or "disable") return true;
                error = "Modo de limpeza de inicialização legada inválido.";
                return false;

            case PrivilegedActionKind.ApplyTweak:
                if (DebloatAndTweakService.IsValidTweakId(argument)) return true;
                error = "Identificador de ajuste inválido.";
                return false;

            case PrivilegedActionKind.ToggleStartupEntry:
                if (!string.IsNullOrWhiteSpace(argument)
                    && argument.Length <= 256
                    && argument.Count(c => c == '|') == 2
                    && argument.IndexOfAny(new[] { '"', '`', '$', ';', '&' }) < 0)
                {
                    return true;
                }
                error = "Chave de entrada de inicialização inválida.";
                return false;

            case PrivilegedActionKind.RevertAuditEntry:
                if (!string.IsNullOrWhiteSpace(argument)
                    && argument.Length <= 64
                    && argument.All(c => char.IsLetterOrDigit(c) || c == '-'))
                {
                    return true;
                }
                error = "Identificador de entrada de auditoria inválido.";
                return false;

            case PrivilegedActionKind.ConfigureWeeklyReview:
                if (argument == "disable") return true;
                if (!string.IsNullOrWhiteSpace(argument))
                {
                    var parts = argument.Split('|');
                    if (parts.Length == 3
                        && ScheduledMaintenanceService.TryNormalizeTimeOfDay(parts[1], out _)
                        && (parts[2] is "0" or "1"))
                    {
                        return true;
                    }
                }
                error = "Parâmetros de agenda semanal inválidos.";
                return false;

            default:
                error = "Operação privilegiada não autorizada.";
                return false;
        }
    }

    public static async Task<CommandExecutionResult> InvokeElevatedActionAsync(
        PrivilegedActionKind kind,
        string? argument = null)
    {
        if (!ValidateActionArgument(kind, argument, out string? validationError))
            return new CommandExecutionResult(-1, false, validationError ?? "Argumento inválido.");

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return new CommandExecutionResult(-1, false, "Executável do aplicativo não localizado para elevação sob demanda.");

        string resultFile = Path.Combine(Path.GetTempPath(), $"pch-elev-{Guid.NewGuid():N}.json");
        string dataDir = AppPaths.DataDirectory;
        try
        {
            string safeArg = string.IsNullOrWhiteSpace(argument) ? string.Empty : $" --action-arg \"{argument.Replace("\"", "")}\"";
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"--elevated-action {kind}{safeArg} --data-dir \"{dataDir}\" --result-file \"{resultFile}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                return new CommandExecutionResult(-1, false, "Não foi possível iniciar o auxiliar elevado.");

            await proc.WaitForExitAsync();

            if (File.Exists(resultFile))
            {
                string json = await File.ReadAllTextAsync(resultFile);
                var parsed = JsonSerializer.Deserialize<CommandExecutionResult>(json);
                if (parsed != null)
                    return parsed;
            }

            return proc.ExitCode == 0
                ? new CommandExecutionResult(0, true, "Operação privilegiada concluída com sucesso.")
                : new CommandExecutionResult(proc.ExitCode, false, $"A operação privilegiada falhou (código {proc.ExitCode}).");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == UacCancelledErrorCode)
        {
            return new CommandExecutionResult(
                UacCancelledErrorCode,
                false,
                "Elevação cancelada no prompt do Windows (UAC). Nenhuma alteração foi aplicada.");
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, $"Falha ao solicitar elevação sob demanda: {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(resultFile)) File.Delete(resultFile); }
            catch { }
        }
    }

    public static async Task<int> ExecuteHelperCommandAsync(string[] args)
    {
        string? rawAction = GetArgValue(args, "--elevated-action");
        string? actionArg = GetArgValue(args, "--action-arg");
        string? dataDir = GetArgValue(args, "--data-dir");
        string? resultFile = GetArgValue(args, "--result-file");

        string? err = null;
        CommandExecutionResult result;
        if (!TryParseAction(rawAction, out var kind) || !ValidateActionArgument(kind, actionArg, out err))
        {
            result = new CommandExecutionResult(-1, false, err ?? "Operação privilegiada inválida ou não permitida.");
        }
        else if (!IsCurrentProcessElevated())
        {
            result = new CommandExecutionResult(-1, false, "O auxiliar não está rodando com privilégios administrativos.");
        }
        else
        {
            var store = new AppDataStore(string.IsNullOrWhiteSpace(dataDir) ? null : dataDir);
            var logger = new AuditLoggerService(store, string.IsNullOrWhiteSpace(dataDir) ? null : dataDir);
            result = await ExecuteAllowlistedAsync(kind, actionArg, logger, string.IsNullOrWhiteSpace(dataDir) ? null : dataDir);
        }

        if (!string.IsNullOrWhiteSpace(resultFile))
        {
            try
            {
                string json = JsonSerializer.Serialize(result);
                await File.WriteAllTextAsync(resultFile, json);
            }
            catch { }
        }

        return result.Success ? 0 : (result.ExitCode == 0 ? -1 : result.ExitCode);
    }

    private static async Task<CommandExecutionResult> ExecuteAllowlistedAsync(
        PrivilegedActionKind kind,
        string? arg,
        AuditLoggerService logger,
        string? dataDir)
    {
        switch (kind)
        {
            case PrivilegedActionKind.PurgeStandbyRam:
                var purge = await new MemoryService(logger).PurgeStandbyListAsync();
                return new CommandExecutionResult(purge.Success ? 0 : -1, purge.Success, purge.Message);

            case PrivilegedActionKind.FlushDns:
                return await new MaintenanceService(logger).RunMaintenanceCommandAsync("ipconfig.exe", "/flushdns", "Limpar Cache DNS", _ => { });

            case PrivilegedActionKind.SfcScan:
                return await new MaintenanceService(logger).RunMaintenanceCommandAsync("sfc.exe", "/scannow", "Verificação de arquivos do sistema", _ => { });

            case PrivilegedActionKind.DismRestoreHealth:
                return await new MaintenanceService(logger).RunMaintenanceCommandAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth", "Reparo da imagem do Windows", _ => { });

            case PrivilegedActionKind.SetPowerPlan:
                Guid planGuid = Guid.Parse(arg!);
                return await new MaintenanceService(logger).SetPowerPlanAsync(new PowerPlanInfo(planGuid, "Plano selecionado", false));

            case PrivilegedActionKind.CreateRestorePoint:
                return await new RestorePointService(logger).CreateRestorePointAsync(arg!, force: true);

            case PrivilegedActionKind.ConfigureAutoStart:
                return await new AutoStartService(logger).RemoveLegacySystemAutoStartAsync();

            case PrivilegedActionKind.InstallTelemetryService:
                var svcRes = await TelemetryServiceInstaller.InstallOrUpdateAndStartAsync();
                if (svcRes.Success)
                    logger.RecordAction("Telemetria", "Serviço de telemetria instalado e iniciado");
                return svcRes;

            case PrivilegedActionKind.ApplyTweak:
                return new DebloatAndTweakService(logger).ApplyTweak(arg!);

            case PrivilegedActionKind.ToggleStartupEntry:
                return await new StartupManagerService(logger, dataDir).ToggleStartupEntryByKeyAsync(arg!);

            case PrivilegedActionKind.RevertAuditEntry:
                var targetEntry = logger.GetEntries().FirstOrDefault(e => string.Equals(e.Id, arg, StringComparison.Ordinal));
                if (targetEntry == null)
                    return new CommandExecutionResult(-1, false, "Registro de auditoria não encontrado para reversão.");
                return await new MaintenanceService(logger).RevertActionAsync(targetEntry);

            case PrivilegedActionKind.ConfigureWeeklyReview:
                var sched = new ScheduledMaintenanceService(logger);
                if (arg == "disable")
                    return await sched.SetWeeklyReviewEnabledAsync(false);
                var parts = arg!.Split('|');
                var cfg = new WeeklyScheduleConfig
                {
                    DayOfWeekCode = parts[0],
                    TimeOfDay = parts[1],
                    OnlyWhenUserLoggedOn = parts[2] == "1"
                };
                return await sched.SetWeeklyReviewEnabledAsync(true, cfg);

            default:
                return new CommandExecutionResult(-1, false, "Operação não suportada.");
        }
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
