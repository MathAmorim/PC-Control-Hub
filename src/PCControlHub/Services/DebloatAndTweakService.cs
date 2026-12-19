using System.Diagnostics;
using Microsoft.Win32;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class DebloatAndTweakService
{
    private readonly AuditLoggerService _logger;

    private sealed record TweakSpec(
        string Id,
        string Title,
        string Description,
        string Category,
        RiskLevel Risk,
        RegistryHive Hive,
        string SubKey,
        string ValueName,
        object DesiredValue,
        RegistryValueKind Kind);

    private static readonly IReadOnlyList<TweakSpec> Tweaks = new[]
    {
        new TweakSpec(
            "disable-copilot",
            "Desativar Windows Copilot",
            "Desativa o Windows Copilot no sistema.",
            "Privacidade & IA",
            RiskLevel.Low,
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot",
            "TurnOffWindowsCopilot",
            1,
            RegistryValueKind.DWord),

        new TweakSpec(
            "disable-web-search",
            "Remover busca web / Bing no Menu Iniciar",
            "Impede que o Menu Iniciar envie pesquisas locais para a web.",
            "Privacidade & IA",
            RiskLevel.Low,
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\Explorer",
            "DisableSearchBoxSuggestions",
            1,
            RegistryValueKind.DWord),

        new TweakSpec(
            "disable-consumer-ads",
            "Desativar sugestões e anúncios do Windows",
            "Desativa aplicativos sugeridos e dicas no Menu Iniciar.",
            "Privacidade & IA",
            RiskLevel.Low,
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent",
            "DisableWindowsConsumerFeatures",
            1,
            RegistryValueKind.DWord),

        new TweakSpec(
            "enable-hags",
            "Ativar Agendamento de GPU por Hardware (HAGS)",
            "Reduz a latência de renderização em GPUs compatíveis.",
            "Gaming & GPU",
            RiskLevel.Medium,
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
            "HwSchMode",
            2,
            RegistryValueKind.DWord),

        new TweakSpec(
            "disable-gamedvr",
            "Desativar gravação em segundo plano (GameDVR)",
            "Evita engasgos causados pela gravação em segundo plano durante jogos.",
            "Gaming & GPU",
            RiskLevel.Low,
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\GameDVR",
            "AllowGameDVR",
            0,
            RegistryValueKind.DWord),

        new TweakSpec(
            "disable-mouse-accel",
            "Desativar aceleração do mouse",
            "Desativa a aceleração do ponteiro para resposta 1:1 em jogos.",
            "Periféricos",
            RiskLevel.Low,
            RegistryHive.CurrentUser,
            @"Control Panel\Mouse",
            "MouseSpeed",
            "0",
            RegistryValueKind.String)
    };

    // Lista segura portada de shell/setup.ps1 (mantém Xbox / Game Bar intactos)
    private static readonly IReadOnlyList<(string Package, string Name)> SafeBloatwareList = new[]
    {
        ("Microsoft.BingNews", "Microsoft News"),
        ("Microsoft.BingWeather", "Clima (Bing Weather)"),
        ("Microsoft.GetHelp", "Obter Ajuda"),
        ("Microsoft.Getstarted", "Dicas / Get Started"),
        ("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection"),
        ("Microsoft.People", "Pessoas"),
        ("Microsoft.SkypeApp", "Skype"),
        ("Microsoft.Todos", "Microsoft To Do"),
        ("Microsoft.WindowsFeedbackHub", "Hub de Feedback"),
        ("Microsoft.WindowsMaps", "Mapas"),
        ("Microsoft.YourPhone", "Vincular ao Celular"),
        ("Microsoft.ZuneMusic", "Groove / Media Player legado"),
        ("Microsoft.ZuneVideo", "Filmes e TV"),
        ("Microsoft.Clipchamp.Clipchamp", "Clipchamp")
    };

    public DebloatAndTweakService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public static bool IsValidTweakId(string? tweakId) =>
        !string.IsNullOrWhiteSpace(tweakId) && Tweaks.Any(t => string.Equals(t.Id, tweakId, StringComparison.Ordinal));

    public static bool RequiresElevation(string? tweakId)
    {
        var spec = Tweaks.FirstOrDefault(t => string.Equals(t.Id, tweakId, StringComparison.Ordinal));
        return spec?.Hive == RegistryHive.LocalMachine;
    }

    public IReadOnlyList<SystemTweakItem> GetTweaks()
    {
        return Tweaks.Select(t => new SystemTweakItem
        {
            Id = t.Id,
            Title = t.Title,
            Description = t.Description,
            Category = t.Category,
            Risk = t.Risk,
            IsApplied = IsTweakApplied(t)
        }).ToList();
    }

    public CommandExecutionResult ApplyTweak(string tweakId)
    {
        var spec = Tweaks.FirstOrDefault(t => t.Id == tweakId);
        if (spec == null)
            return new CommandExecutionResult(-1, false, "Ajuste não encontrado.");

        try
        {
            using var root = RegistryKey.OpenBaseKey(spec.Hive, RegistryView.Registry64);
            using var key = root.CreateSubKey(spec.SubKey);
            if (key == null)
                return new CommandExecutionResult(-1, false, "Não foi possível abrir chave de registro.");

            object? prevObj = key.GetValue(spec.ValueName);
            string hiveLabel = spec.Hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
            string prevEncoded = prevObj == null
                ? $"{hiveLabel}|{spec.SubKey}|{spec.ValueName}|<ABSENT>|{spec.Kind}"
                : $"{hiveLabel}|{spec.SubKey}|{spec.ValueName}|{prevObj}|{spec.Kind}";

            key.SetValue(spec.ValueName, spec.DesiredValue, spec.Kind);

            _logger.RecordAction(
                spec.Category,
                $"Aplicado: {spec.Title}",
                previousValue: prevEncoded,
                newValue: spec.DesiredValue.ToString(),
                revertType: AuditRevertType.RegistryValue);

            return new CommandExecutionResult(0, true, $"{spec.Title} aplicado com sucesso.");
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.RegistryWriteFailed, ex.Message), AppErrorCatalog.CodeOf(AppErrorCode.RegistryWriteFailed));
        }
    }

    public static CommandExecutionResult RevertRegistryValue(string encodedPrevious)
    {
        try
        {
            string[] parts = encodedPrevious.Split('|', 5);
            if (parts.Length != 5)
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.RegistryRevertFailed, "Formato inválido."), AppErrorCatalog.CodeOf(AppErrorCode.RegistryRevertFailed));

            var hive = parts[0] == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            string subKey = parts[1];
            string valueName = parts[2];
            string rawPrev = parts[3];
            var kind = Enum.Parse<RegistryValueKind>(parts[4]);

            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.CreateSubKey(subKey);
            if (key == null)
                return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.RegistryRevertFailed, "Chave inacessível."), AppErrorCatalog.CodeOf(AppErrorCode.RegistryRevertFailed));

            if (rawPrev == "<ABSENT>")
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
            }
            else if (kind == RegistryValueKind.DWord && int.TryParse(rawPrev, out int dw))
            {
                key.SetValue(valueName, dw, RegistryValueKind.DWord);
            }
            else
            {
                key.SetValue(valueName, rawPrev, kind);
            }

            return new CommandExecutionResult(0, true, $"Configuração '{valueName}' restaurada.");
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.RegistryRevertFailed, ex.Message), AppErrorCatalog.CodeOf(AppErrorCode.RegistryRevertFailed));
        }
    }

    public async Task<IReadOnlyList<BloatwareAppItem>> ScanInstalledBloatwareAsync()
    {
        var result = new List<BloatwareAppItem>();
        string output = await RunPowerShellAsync("Get-AppxPackage | Select-Object -ExpandProperty Name");
        var installed = new HashSet<string>(
            output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);

        foreach (var (pkg, name) in SafeBloatwareList)
        {
            if (installed.Contains(pkg))
            {
                result.Add(new BloatwareAppItem
                {
                    PackageName = pkg,
                    DisplayName = name,
                    IsInstalled = true
                });
            }
        }

        return result;
    }

    public async Task<CommandExecutionResult> RemoveBloatwareAsync(IEnumerable<BloatwareAppItem> selectedApps)
    {
        var targets = selectedApps.Where(a => a.IsSelected).ToList();
        if (targets.Count == 0)
            return new CommandExecutionResult(0, false, "Nenhum aplicativo selecionado.");

        int removed = 0;
        foreach (var app in targets)
        {
            string cmd = $"Get-AppxPackage -Name '{app.PackageName}' -AllUsers | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue";
            await RunPowerShellAsync(cmd);
            removed++;
            _logger.RecordAction("Debloat", $"Removido pacote UWP {app.DisplayName}", newValue: app.PackageName);
        }

        return new CommandExecutionResult(0, true, $"{removed} pacote(s) UWP processado(s) para remoção.");
    }

    private static bool IsTweakApplied(TweakSpec spec)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(spec.Hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(spec.SubKey);
            object? current = key?.GetValue(spec.ValueName);
            return current != null && string.Equals(current.ToString(), spec.DesiredValue.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> RunPowerShellAsync(string command)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{command}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return string.Empty;
            string stdout = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return stdout;
        }
        catch
        {
            return string.Empty;
        }
    }
}
