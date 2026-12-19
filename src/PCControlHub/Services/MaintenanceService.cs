using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed partial class MaintenanceService
{
    private readonly AuditLoggerService _logger;

    static MaintenanceService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding GetConsoleOutputEncoding(string fileName)
    {
        string exe = Path.GetFileNameWithoutExtension(fileName);
        if (string.Equals(exe, "sfc", StringComparison.OrdinalIgnoreCase))
            return Encoding.Unicode;

        try
        {
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    }

    public MaintenanceService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public async Task<IReadOnlyList<PowerPlanInfo>> GetPowerPlansAsync()
    {
        var result = await CaptureProcessOutputAsync("powercfg", "/list");
        return ParsePowerPlans(result.Output);
    }

    public static IReadOnlyList<PowerPlanInfo> ParsePowerPlans(string output)
    {
        var plans = new List<PowerPlanInfo>();
        if (string.IsNullOrWhiteSpace(output)) return plans;

        var regex = PowerPlanLineRegex();
        foreach (Match match in regex.Matches(output))
        {
            if (Guid.TryParse(match.Groups[1].Value, out Guid guid))
            {
                string name = match.Groups[2].Value.Trim();
                bool isActive = match.Groups[3].Success;
                plans.Add(new PowerPlanInfo(guid, name, isActive));
            }
        }

        return plans;
    }

    public async Task<CommandExecutionResult> SetPowerPlanAsync(PowerPlanInfo targetPlan, bool recordAudit = true)
    {
        var plans = await GetPowerPlansAsync();
        var currentActive = plans.FirstOrDefault(p => p.IsActive);

        var res = await CaptureProcessOutputAsync("powercfg", $"/setactive {targetPlan.Guid:D}");
        if (res.ExitCode != 0)
        {
            return new CommandExecutionResult(res.ExitCode, false, AppErrorCatalog.FormatMessage(AppErrorCode.PowerPlanChangeFailed, targetPlan.Name), AppErrorCatalog.CodeOf(AppErrorCode.PowerPlanChangeFailed));
        }

        if (recordAudit)
        {
            _logger.RecordAction(
                category: "Energia",
                action: $"Alteração do plano de energia para {targetPlan.Name}",
                previousValue: currentActive != null ? $"{currentActive.Guid:D}|{currentActive.Name}" : null,
                newValue: $"{targetPlan.Guid:D}|{targetPlan.Name}",
                revertType: AuditRevertType.PowerPlan);
        }

        return new CommandExecutionResult(0, true, $"Plano de energia \"{targetPlan.Name}\" ativado.");
    }

    public static bool RequiresElevationToRevert(AuditLogEntry entry)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.PreviousValue))
            return false;

        return entry.RevertType switch
        {
            AuditRevertType.PowerPlan => false,
            AuditRevertType.RegistryValue => entry.PreviousValue.StartsWith("HKLM|", StringComparison.OrdinalIgnoreCase),
            AuditRevertType.StartupEntry => entry.PreviousValue.StartsWith("HKLM|", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    public async Task<CommandExecutionResult> RevertActionAsync(AuditLogEntry entry)
    {
        if (!entry.IsReversible || entry.IsReverted || string.IsNullOrWhiteSpace(entry.PreviousValue))
            return new CommandExecutionResult(-1, false, "Esta ação não pode ser revertida.");

        if (entry.RevertType == AuditRevertType.PowerPlan)
        {
            string[] parts = entry.PreviousValue.Split('|', 2);
            if (Guid.TryParse(parts[0], out Guid prevGuid))
            {
                string prevName = parts.Length > 1 ? parts[1] : prevGuid.ToString("D");
                var res = await SetPowerPlanAsync(new PowerPlanInfo(prevGuid, prevName, false), recordAudit: false);
                if (res.Success)
                {
                    _logger.MarkReverted(entry.Id);
                    return new CommandExecutionResult(0, true, $"Plano de energia restaurado para \"{prevName}\".");
                }

                return res;
            }
        }
        else if (entry.RevertType == AuditRevertType.RegistryValue)
        {
            var res = DebloatAndTweakService.RevertRegistryValue(entry.PreviousValue);
            if (res.Success)
                _logger.MarkReverted(entry.Id);
            return res;
        }
        else if (entry.RevertType == AuditRevertType.StartupEntry)
        {
            string[] parts = entry.PreviousValue.Split('|', 3);
            string name = parts.Length >= 2 ? parts[1] : entry.PreviousValue;
            var startup = new StartupManagerService(_logger);
            var res = startup.RestoreStartupEntry(name, recordAudit: false);
            if (res.Success)
                _logger.MarkReverted(entry.Id);
            return res;
        }

        return new CommandExecutionResult(-1, false, "Tipo de reversão não suportado.");
    }

    public async Task<CommandExecutionResult> RunMaintenanceCommandAsync(
        string fileName,
        string arguments,
        string actionTitle,
        Action<string> onOutputLine,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var outputEncoding = GetConsoleOutputEncoding(fileName);
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = outputEncoding,
                StandardErrorEncoding = outputEncoding
            };

            using var process = new Process { StartInfo = psi };
            process.OutputDataReceived += (_, e) =>
            {
                string? clean = e.Data?.Replace("\0", string.Empty);
                if (!string.IsNullOrWhiteSpace(clean))
                    onOutputLine(clean);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                string? clean = e.Data?.Replace("\0", string.Empty);
                if (!string.IsNullOrWhiteSpace(clean))
                    onOutputLine($"[ERR] {clean}");
            };

            if (!process.Start())
                return new CommandExecutionResult(-1, false, $"Não foi possível iniciar {fileName}.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(cancellationToken);

            bool success = process.ExitCode == 0;
            _logger.RecordAction(
                "Manutenção",
                actionTitle,
                newValue: success ? "Concluído com êxito" : $"Código de saída {process.ExitCode}");

            return new CommandExecutionResult(
                process.ExitCode,
                success,
                success ? $"{actionTitle} concluído." : AppErrorCatalog.FormatMessage(AppErrorCode.MaintenanceCommandFailed, $"{actionTitle} (código {process.ExitCode})"),
                success ? null : AppErrorCatalog.CodeOf(AppErrorCode.MaintenanceCommandFailed));
        }
        catch (OperationCanceledException)
        {
            return new CommandExecutionResult(-1, false, $"{actionTitle} cancelado.");
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.MaintenanceCommandFailed, ex.Message), AppErrorCatalog.CodeOf(AppErrorCode.MaintenanceCommandFailed));
        }
    }

    private static async Task<(int ExitCode, string Output)> CaptureProcessOutputAsync(string fileName, string arguments)
    {
        try
        {
            var outputEncoding = GetConsoleOutputEncoding(fileName);
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = outputEncoding,
                StandardErrorEncoding = outputEncoding
            };

            using var process = Process.Start(psi);
            if (process == null) return (-1, string.Empty);

            string output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, output);
        }
        catch
        {
            return (-1, string.Empty);
        }
    }

    [GeneratedRegex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\(([^)]+)\)\s*(\*)?", RegexOptions.Compiled)]
    private static partial Regex PowerPlanLineRegex();
}
