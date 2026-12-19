using System.Diagnostics;
using System.Globalization;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed record WeeklyScheduleOption(string Code, string DisplayName);

public sealed class ScheduledMaintenanceService
{
    private const string TaskName = "PCControlHub_WeeklyReview";
    private readonly AuditLoggerService _logger;

    public static readonly IReadOnlyList<WeeklyScheduleOption> DaysOfWeek = new[]
    {
        new WeeklyScheduleOption("SUN", "Domingo"),
        new WeeklyScheduleOption("MON", "Segunda-feira"),
        new WeeklyScheduleOption("TUE", "Terça-feira"),
        new WeeklyScheduleOption("WED", "Quarta-feira"),
        new WeeklyScheduleOption("THU", "Quinta-feira"),
        new WeeklyScheduleOption("FRI", "Sexta-feira"),
        new WeeklyScheduleOption("SAT", "Sábado")
    };

    public ScheduledMaintenanceService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public static string NormalizeDayCode(string? dayCode)
    {
        if (string.IsNullOrWhiteSpace(dayCode)) return "SUN";
        string upper = dayCode.Trim().ToUpperInvariant();
        return DaysOfWeek.Any(d => d.Code == upper) ? upper : "SUN";
    }

    public static string GetDayDisplayName(string? dayCode)
    {
        string normalized = NormalizeDayCode(dayCode);
        return DaysOfWeek.First(d => d.Code == normalized).DisplayName;
    }

    public static bool TryNormalizeTimeOfDay(string? input, out string normalized)
    {
        normalized = "10:00";
        if (string.IsNullOrWhiteSpace(input)) return false;

        if (TimeSpan.TryParseExact(input.Trim(), new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out var ts)
            && ts.TotalMinutes >= 0 && ts.TotalHours < 24)
        {
            normalized = $"{ts.Hours:D2}:{ts.Minutes:D2}";
            return true;
        }
        return false;
    }

    public static string BuildSchtasksCreateArgs(string exePath, WeeklyScheduleConfig config)
    {
        string day = NormalizeDayCode(config.DayOfWeekCode);
        string time = TryNormalizeTimeOfDay(config.TimeOfDay, out string parsed) ? parsed : "10:00";
        string interactiveFlag = config.OnlyWhenUserLoggedOn ? " /IT" : string.Empty;
        return $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --scheduled-cleanup\" /SC WEEKLY /D {day} /ST {time} /RL HIGHEST{interactiveFlag} /F";
    }

    public async Task<bool> IsWeeklyReviewEnabledAsync()
    {
        int code = await RunSchtasksAsync($"/Query /TN \"{TaskName}\"");
        return code == 0;
    }

    public async Task<CommandExecutionResult> SetWeeklyReviewEnabledAsync(bool enabled, WeeklyScheduleConfig? config = null)
    {
        if (enabled)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.WeeklyScheduleFailed, "Executável não localizado."), AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));

            var cfg = config ?? new WeeklyScheduleConfig();
            if (!TryNormalizeTimeOfDay(cfg.TimeOfDay, out string validTime))
                return new CommandExecutionResult(-1, false, "Horário inválido. Use o formato HH:mm (ex.: 10:00).", AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));

            cfg.TimeOfDay = validTime;
            cfg.DayOfWeekCode = NormalizeDayCode(cfg.DayOfWeekCode);

            string args = BuildSchtasksCreateArgs(exePath, cfg);
            int code = await RunSchtasksAsync(args);
            if (code == 0)
            {
                string dayName = GetDayDisplayName(cfg.DayOfWeekCode);
                string mode = cfg.OnlyWhenUserLoggedOn ? "somente conectado" : "qualquer sessão";
                _logger.RecordAction("Manutenção", $"Revisão Semanal configurada ({dayName} às {cfg.TimeOfDay} · {mode})", newValue: TaskName);
                return new CommandExecutionResult(0, true, $"Revisão Semanal agendada para {dayName} às {cfg.TimeOfDay}.");
            }
            return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.WeeklyScheduleFailed, $"Código {code}."), AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));
        }
        else
        {
            int code = await RunSchtasksAsync($"/Delete /TN \"{TaskName}\" /F");
            if (code == 0)
            {
                _logger.RecordAction("Manutenção", "Desativada Revisão Semanal automática", newValue: "Removida");
                return new CommandExecutionResult(0, true, "Revisão Semanal automática desativada.");
            }
            return new CommandExecutionResult(code, false, AppErrorCatalog.FormatMessage(AppErrorCode.WeeklyScheduleFailed, $"Código {code}."), AppErrorCatalog.CodeOf(AppErrorCode.WeeklyScheduleFailed));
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
