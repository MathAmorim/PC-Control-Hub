using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class GameProfileService
{
    private readonly string _profilesPath;
    private readonly AuditLoggerService _logger;
    private readonly MemoryService _memoryService;
    private readonly MaintenanceService _maintenanceService;
    private readonly HashSet<int> _appliedPids = new();
    private readonly Dictionary<string, Guid?> _previousPowerPlanByProfile = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public GameProfileService(
        AuditLoggerService logger,
        MemoryService memoryService,
        MaintenanceService maintenanceService,
        string? baseDirectory = null)
    {
        _logger = logger;
        _memoryService = memoryService;
        _maintenanceService = maintenanceService;

        string root = baseDirectory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(root);
        if (baseDirectory == null)
            AppPaths.MigrateLegacyFileIfNeeded(root, "game-profiles.json");
        _profilesPath = Path.Combine(root, "game-profiles.json");
    }

    public List<GameProfile> LoadProfiles()
    {
        if (!File.Exists(_profilesPath))
            return new List<GameProfile>();

        try
        {
            string json = File.ReadAllText(_profilesPath);
            return JsonSerializer.Deserialize<List<GameProfile>>(json) ?? new List<GameProfile>();
        }
        catch
        {
            return new List<GameProfile>();
        }
    }

    public void SaveProfiles(IEnumerable<GameProfile> profiles)
    {
        string json = JsonSerializer.Serialize(profiles.ToList(), JsonOptions);
        File.WriteAllText(_profilesPath, json);
    }

    public static long BuildAffinityMask(IEnumerable<int> selectedCores, int totalLogicalCores)
    {
        int maxCores = Math.Clamp(totalLogicalCores, 1, 64);
        long mask = 0;
        foreach (int core in selectedCores)
        {
            if (core >= 0 && core < maxCores)
                mask |= 1L << core;
        }

        // Fallback seguro: se nenhum núcleo foi selecionado, habilita todos
        if (mask == 0)
            mask = maxCores == 64 ? -1L : (1L << maxCores) - 1;

        return mask;
    }

    public static IReadOnlyList<int> ExtractSelectedCores(long mask, int totalLogicalCores)
    {
        int maxCores = Math.Clamp(totalLogicalCores, 1, 64);
        var list = new List<int>();
        for (int i = 0; i < maxCores; i++)
        {
            if ((mask & (1L << i)) != 0)
                list.Add(i);
        }
        return list;
    }

    public GameProfile? ActiveRunningProfile { get; private set; }

    public async Task<string?> EvaluateRunningGamesAsync(IReadOnlyList<GameProfile> profiles)
    {
        if (profiles.Count == 0)
        {
            ActiveRunningProfile = null;
            return null;
        }

        var enabled = profiles.Where(p => p.IsEnabled && !string.IsNullOrWhiteSpace(p.ExecutableName)).ToList();
        if (enabled.Count == 0)
        {
            ActiveRunningProfile = null;
            return null;
        }

        string? lastEvent = null;
        GameProfile? detectedProfile = null;
        var runningProcesses = Process.GetProcesses();
        var activePids = new HashSet<int>(runningProcesses.Select(p => p.Id));

        // Limpa PIDs que encerraram e restaura plano de energia se necessário
        _appliedPids.RemoveWhere(pid => !activePids.Contains(pid));

        foreach (var profile in enabled)
        {
            string targetExe = Path.GetFileNameWithoutExtension(profile.ExecutableName);
            var matched = runningProcesses
                .Where(p => string.Equals(p.ProcessName, targetExe, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matched.Count == 0)
            {
                if (_previousPowerPlanByProfile.Remove(profile.Id, out Guid? prevGuid) && prevGuid.HasValue)
                {
                    await _maintenanceService.SetPowerPlanAsync(new PowerPlanInfo(prevGuid.Value, "Plano anterior", false), recordAudit: false);
                    lastEvent = $"Jogo '{profile.Name}' encerrado. Plano de energia restaurado.";
                }
                continue;
            }

            detectedProfile ??= profile;

            bool appliedNew = false;
            foreach (var proc in matched)
            {
                if (_appliedPids.Contains(proc.Id)) continue;

                try
                {
                    proc.PriorityClass = profile.Priority;
                    if (profile.AffinityMask > 0)
                        proc.ProcessorAffinity = (IntPtr)profile.AffinityMask;

                    _appliedPids.Add(proc.Id);
                    appliedNew = true;
                }
                catch
                {
                    // Alguns processos protegidos por anti-cheat podem bloquear alterações externas
                }
            }

            if (appliedNew)
            {
                if (profile.TargetPowerPlanGuid.HasValue && !_previousPowerPlanByProfile.ContainsKey(profile.Id))
                {
                    var plans = await _maintenanceService.GetPowerPlansAsync();
                    var currentActive = plans.FirstOrDefault(p => p.IsActive);
                    _previousPowerPlanByProfile[profile.Id] = currentActive?.Guid;
                    var targetPlan = plans.FirstOrDefault(p => p.Guid == profile.TargetPowerPlanGuid.Value);
                    if (targetPlan != null && !targetPlan.IsActive)
                        await _maintenanceService.SetPowerPlanAsync(targetPlan, recordAudit: false);
                }

                if (profile.PurgeStandbyOnLaunch)
                    await _memoryService.PurgeStandbyListAsync();

                _logger.RecordAction("Perfis de Jogos", $"Perfil '{profile.Name}' aplicado ({targetExe})", newValue: profile.PriorityDisplay);
                lastEvent = $"Perfil '{profile.Name}' aplicado em {targetExe}.";
            }
        }

        ActiveRunningProfile = detectedProfile;

        foreach (var proc in runningProcesses)
            proc.Dispose();

        return lastEvent;
    }
}
