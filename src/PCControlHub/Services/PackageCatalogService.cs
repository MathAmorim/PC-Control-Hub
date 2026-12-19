using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using PCControlHub.Models;

namespace PCControlHub.Services;

public enum AppInstallOrigin
{
    Catalog,
    Search,
    External
}

public enum WingetOperationStatus
{
    Success,
    WingetNotFound,
    SourceError,
    Timeout,
    Cancelled,
    Failed
}

public sealed record WingetSearchResult(
    WingetOperationStatus Status,
    IReadOnlyList<CatalogPackageItem> Items,
    string? DiagnosticMessage = null);

public sealed record WingetBatchResult(
    int Succeeded,
    int Failed,
    bool WasCancelled,
    IReadOnlyList<string> SucceededNames,
    IReadOnlyList<string> FailedDetails);

public sealed partial class CatalogPackageItem : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Scope { get; init; } = "machine";
    public string Version { get; init; } = string.Empty;
    public string Source { get; init; } = "winget";

    public string Monogram => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();
    public string DetailMeta => string.IsNullOrWhiteSpace(Version)
        ? $"{Id} · {Source}"
        : $"{Id} · v{Version} · {Source}";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private string _statusText = "Disponível";
}

public sealed class InstalledAppRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public bool IsFromDefaultCatalog { get; set; }
    public DateTimeOffset InstalledAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? LastUpdatedAt { get; set; }
    public string? InstalledVersion { get; set; }
}

public sealed record WingetInstalledAppEntry(
    string Name,
    string Id,
    string InstalledVersion);

public sealed partial class InstalledAppHistoryItem : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public bool IsFromDefaultCatalog { get; init; }
    public AppInstallOrigin Origin { get; init; } = AppInstallOrigin.Search;
    public DateTimeOffset? InstalledAt { get; init; }

    [ObservableProperty] private DateTimeOffset? _lastUpdatedAt;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isStillInstalled = true;
    [ObservableProperty] private string _installedVersion = "—";
    [ObservableProperty] private string? _availableVersion;
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private bool _isUpdateIgnored;
    [ObservableProperty] private string _statusText = "Instalado";

    public bool IsInstalledByApp => Origin != AppInstallOrigin.External;
    public bool CanSelectForBatchUpdate => HasUpdateAvailable && !IsUpdateIgnored;
    public bool ShowUpdateAvailableHighlight => HasUpdateAvailable && !IsUpdateIgnored;
    public string IgnoreButtonText => IsUpdateIgnored ? "Reativar" : "Ignorar";
    public string Monogram => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string OriginLabel => Origin switch
    {
        AppInstallOrigin.Catalog => "Catálogo",
        AppInstallOrigin.Search => "Busca",
        _ => "No sistema"
    };

    public string FormattedSubtitle
    {
        get
        {
            if (Origin == AppInstallOrigin.External)
                return $"{Id} · Instalado fora do PC Control Hub";

            string baseText = InstalledAt.HasValue
                ? $"{Id} · Instalado em {InstalledAt.Value.LocalDateTime:dd/MM/yyyy HH:mm}"
                : Id;
            if (LastUpdatedAt.HasValue)
                baseText += $" · Atualizado em {LastUpdatedAt.Value.LocalDateTime:dd/MM/yyyy HH:mm}";
            return baseText;
        }
    }

    public string VersionBadgeText
    {
        get
        {
            if (HasUpdateAvailable && !string.IsNullOrWhiteSpace(AvailableVersion))
            {
                return IsUpdateIgnored
                    ? $"{InstalledVersion} → {AvailableVersion} (Ignorado)"
                    : $"{InstalledVersion} → {AvailableVersion}";
            }
            if (IsUpdateIgnored)
                return InstalledVersion != "—" ? $"v{InstalledVersion} · Ignorado" : "Ignorado";
            if (!string.IsNullOrWhiteSpace(InstalledVersion) && InstalledVersion != "—")
                return $"v{InstalledVersion} · {StatusText}";
            return StatusText;
        }
    }

    partial void OnLastUpdatedAtChanged(DateTimeOffset? value) => OnPropertyChanged(nameof(FormattedSubtitle));
    partial void OnInstalledVersionChanged(string value) => OnPropertyChanged(nameof(VersionBadgeText));
    partial void OnAvailableVersionChanged(string? value) => OnPropertyChanged(nameof(VersionBadgeText));
    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(VersionBadgeText));

    partial void OnHasUpdateAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(VersionBadgeText));
        OnPropertyChanged(nameof(CanSelectForBatchUpdate));
        OnPropertyChanged(nameof(ShowUpdateAvailableHighlight));
    }

    partial void OnIsUpdateIgnoredChanged(bool value)
    {
        if (value) IsSelected = false;
        OnPropertyChanged(nameof(IgnoreButtonText));
        OnPropertyChanged(nameof(VersionBadgeText));
        OnPropertyChanged(nameof(CanSelectForBatchUpdate));
        OnPropertyChanged(nameof(ShowUpdateAvailableHighlight));
    }
}

public sealed record WingetUpgradeEntry(
    string Name,
    string Id,
    string InstalledVersion,
    string AvailableVersion);

public sealed class PackageCatalogService
{
    private readonly AuditLoggerService _logger;
    private readonly AppDataStore _store;

    private static readonly IReadOnlyList<(string Name, string Id, string Category, string Scope)> DefaultCatalog = new[]
    {
        ("Google Chrome", "Google.Chrome", "Navegadores", "machine"),
        ("Mozilla Firefox ESR (pt-BR)", "Mozilla.Firefox.ESR.pt-BR", "Navegadores", "machine"),
        ("Valve Steam", "Valve.Steam", "Gaming", "machine"),
        ("Epic Games Launcher", "EpicGames.EpicGamesLauncher", "Gaming", "machine"),
        ("Discord", "Discord.Discord", "Comunicação", "user"),
        ("OBS Studio", "OBSProject.OBSStudio", "Mídia", "machine"),
        ("VLC Media Player", "VideoLAN.VLC", "Mídia", "machine"),
        ("Spotify", "Spotify.Spotify", "Mídia", "user"),
        ("K-Lite Codec Pack Standard", "CodecGuide.K-LiteCodecPack.Standard", "Mídia", "machine"),
        ("7-Zip", "7zip.7zip", "Utilitários", "machine"),
        ("WinRAR", "RARLab.WinRAR", "Utilitários", "machine"),
        ("WinSCP", "WinSCP.WinSCP", "Utilitários", "machine"),
        ("HWiNFO", "REALiX.HWiNFO", "Hardware", "machine"),
        ("MSI Afterburner", "Guru3D.Afterburner", "Hardware", "machine"),
        ("Visual Studio Code", "Microsoft.VisualStudioCode", "Desenvolvimento", "user"),
        ("Git", "Git.Git", "Desenvolvimento", "machine")
    };

    public PackageCatalogService(AuditLoggerService logger, AppDataStore store)
    {
        _logger = logger;
        _store = store;
    }

    public PackageCatalogService(AuditLoggerService logger, string? baseDirectory = null)
        : this(logger, new AppDataStore(baseDirectory))
    {
    }

    public static bool IsInDefaultCatalog(string packageId) =>
        DefaultCatalog.Any(d => string.Equals(d.Id, packageId, StringComparison.OrdinalIgnoreCase));

    public List<InstalledAppRecord> LoadInstalledHistory()
    {
        var current = _store.Read(vault => vault.InstalledApps?.ToList() ?? new List<InstalledAppRecord>());
        if (current.Count > 0)
            return current;

        var seeded = SeedHistoryFromAuditLog();
        if (seeded.Count > 0)
            SaveInstalledHistory(seeded);
        return seeded;
    }

    public void SaveInstalledHistory(IEnumerable<InstalledAppRecord> records)
    {
        var ordered = records.OrderByDescending(r => r.InstalledAt).ToList();
        _store.Update(vault => vault.InstalledApps = ordered);
    }

    public HashSet<string> GetIgnoredUpdateAppIds()
    {
        var list = _store.Read(vault => vault.IgnoredUpdateAppIds?.ToList() ?? new List<string>());
        return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
    }

    public void SetIgnoredUpdateAppIds(IEnumerable<string> ids)
    {
        var clean = ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _store.Update(vault => vault.IgnoredUpdateAppIds = clean);
    }

    public void SetUpdateIgnored(string packageId, bool ignored)
    {
        if (string.IsNullOrWhiteSpace(packageId)) return;

        var set = GetIgnoredUpdateAppIds();
        if (ignored)
            set.Add(packageId.Trim());
        else
            set.Remove(packageId.Trim());

        SetIgnoredUpdateAppIds(set);
    }

    public InstalledAppRecord RecordInstalledPackage(CatalogPackageItem pkg, string? installedVersion = null)
    {
        var history = LoadInstalledHistory();
        var existing = history.FirstOrDefault(r => string.Equals(r.Id, pkg.Id, StringComparison.OrdinalIgnoreCase));
        bool isDefault = IsInDefaultCatalog(pkg.Id);

        if (existing != null)
        {
            existing.Name = string.IsNullOrWhiteSpace(pkg.Name) ? existing.Name : pkg.Name;
            existing.Category = string.IsNullOrWhiteSpace(pkg.Category) ? existing.Category : pkg.Category;
            existing.IsFromDefaultCatalog = isDefault;
            existing.LastUpdatedAt = DateTimeOffset.Now;
            if (!string.IsNullOrWhiteSpace(installedVersion))
                existing.InstalledVersion = installedVersion;
            SaveInstalledHistory(history);
            return existing;
        }

        var record = new InstalledAppRecord
        {
            Id = pkg.Id,
            Name = pkg.Name,
            Category = string.IsNullOrWhiteSpace(pkg.Category) ? (isDefault ? "Catálogo" : "Busca") : pkg.Category,
            IsFromDefaultCatalog = isDefault,
            InstalledAt = DateTimeOffset.Now,
            InstalledVersion = installedVersion
        };

        history.Insert(0, record);
        SaveInstalledHistory(history);
        return record;
    }

    public bool RemoveFromHistory(string packageId)
    {
        var history = LoadInstalledHistory();
        int removed = history.RemoveAll(r => string.Equals(r.Id, packageId, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            SaveInstalledHistory(history);
            return true;
        }
        return false;
    }

    public List<InstalledAppHistoryItem> GetHistoryItems()
    {
        var ignored = GetIgnoredUpdateAppIds();
        return LoadInstalledHistory()
            .OrderByDescending(r => r.InstalledAt)
            .Select(r => new InstalledAppHistoryItem
            {
                Id = r.Id,
                Name = r.Name,
                Category = r.Category,
                IsFromDefaultCatalog = r.IsFromDefaultCatalog,
                Origin = r.IsFromDefaultCatalog ? AppInstallOrigin.Catalog : AppInstallOrigin.Search,
                InstalledAt = r.InstalledAt,
                LastUpdatedAt = r.LastUpdatedAt,
                InstalledVersion = string.IsNullOrWhiteSpace(r.InstalledVersion) ? "—" : r.InstalledVersion,
                IsUpdateIgnored = ignored.Contains(r.Id),
                StatusText = ignored.Contains(r.Id) ? "Ignorado" : "Instalado"
            })
            .ToList();
    }

    public async Task<List<InstalledAppHistoryItem>> LoadAllInstalledAppsAsync()
    {
        string listOutput = await RunWingetCaptureAsync("list --accept-source-agreements");
        var systemApps = ParseWingetInstalledApps(listOutput);
        return MergeInstalledApps(LoadInstalledHistory(), systemApps, GetIgnoredUpdateAppIds());
    }

    public static List<InstalledAppHistoryItem> MergeInstalledApps(
        IReadOnlyList<InstalledAppRecord> historyRecords,
        IReadOnlyList<WingetInstalledAppEntry> systemApps,
        HashSet<string> ignoredIds)
    {
        var result = new List<InstalledAppHistoryItem>();
        var systemById = new Dictionary<string, WingetInstalledAppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in systemApps)
        {
            if (!systemById.ContainsKey(app.Id))
                systemById[app.Id] = app;
        }

        var trackedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rec in historyRecords.OrderByDescending(r => r.InstalledAt))
        {
            trackedIds.Add(rec.Id);
            bool foundInSystem = systemById.TryGetValue(rec.Id, out var sysMatch);
            if (!foundInSystem)
            {
                sysMatch = systemApps.FirstOrDefault(s =>
                    s.Id.EndsWith('…') && rec.Id.StartsWith(s.Id[..^1], StringComparison.OrdinalIgnoreCase));
                foundInSystem = sysMatch != null;
            }

            bool isIgnored = ignoredIds.Contains(rec.Id);
            string version = !string.IsNullOrWhiteSpace(sysMatch?.InstalledVersion)
                ? sysMatch.InstalledVersion
                : (string.IsNullOrWhiteSpace(rec.InstalledVersion) ? "—" : rec.InstalledVersion);

            result.Add(new InstalledAppHistoryItem
            {
                Id = rec.Id,
                Name = rec.Name,
                Category = rec.Category,
                IsFromDefaultCatalog = rec.IsFromDefaultCatalog,
                Origin = rec.IsFromDefaultCatalog ? AppInstallOrigin.Catalog : AppInstallOrigin.Search,
                InstalledAt = rec.InstalledAt,
                LastUpdatedAt = rec.LastUpdatedAt,
                InstalledVersion = version,
                IsStillInstalled = systemApps.Count == 0 || foundInSystem,
                IsUpdateIgnored = isIgnored,
                StatusText = isIgnored ? "Ignorado" : (systemApps.Count == 0 || foundInSystem ? "Instalado" : "Não instalado")
            });
        }

        foreach (var sys in systemApps.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (trackedIds.Contains(sys.Id)) continue;
            if (sys.Id.EndsWith('…') && trackedIds.Any(t => t.StartsWith(sys.Id[..^1], StringComparison.OrdinalIgnoreCase)))
                continue;

            bool isIgnored = ignoredIds.Contains(sys.Id);
            result.Add(new InstalledAppHistoryItem
            {
                Id = sys.Id,
                Name = string.IsNullOrWhiteSpace(sys.Name) ? sys.Id : sys.Name,
                Category = "No sistema",
                IsFromDefaultCatalog = IsInDefaultCatalog(sys.Id),
                Origin = AppInstallOrigin.External,
                InstalledAt = null,
                InstalledVersion = string.IsNullOrWhiteSpace(sys.InstalledVersion) ? "—" : sys.InstalledVersion,
                IsStillInstalled = true,
                IsUpdateIgnored = isIgnored,
                StatusText = isIgnored ? "Ignorado" : "Instalado"
            });
        }

        return result;
    }

    private List<InstalledAppRecord> SeedHistoryFromAuditLog()
    {
        var seeded = new List<InstalledAppRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in _logger.GetEntries())
        {
            if (!string.Equals(entry.Category, "Apps (winget)", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(entry.NewValue) || !entry.NewValue.Contains('.'))
                continue;
            if (!entry.Action.StartsWith("Instalado ", StringComparison.OrdinalIgnoreCase))
                continue;

            string id = entry.NewValue.Trim();
            if (!seen.Add(id)) continue;

            string name = entry.Action["Instalado ".Length..].Trim();
            var defaultEntry = DefaultCatalog.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
            bool isDefault = !string.IsNullOrEmpty(defaultEntry.Id);

            seeded.Add(new InstalledAppRecord
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? (isDefault ? defaultEntry.Name : id) : name,
                Category = isDefault ? defaultEntry.Category : "Busca",
                IsFromDefaultCatalog = isDefault,
                InstalledAt = entry.Timestamp
            });
        }

        return seeded;
    }

    public async Task<IReadOnlyList<CatalogPackageItem>> LoadCatalogWithStatusAsync()
    {
        var installedIds = await QueryInstalledWingetIdsAsync();

        return DefaultCatalog.Select(entry =>
        {
            bool installed = installedIds.Contains(entry.Id);
            return new CatalogPackageItem
            {
                Name = entry.Name,
                Id = entry.Id,
                Category = entry.Category,
                Scope = entry.Scope,
                IsInstalled = installed,
                StatusText = installed ? "Instalado" : "Disponível"
            };
        }).ToList();
    }

    public static HashSet<string> ParseWingetInstalledIds(string wingetListOutput)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(wingetListOutput)) return ids;

        foreach (string rawLine in wingetListOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length < 5 || line.StartsWith("---", StringComparison.Ordinal)) continue;

            foreach (string token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Contains('.') && !token.StartsWith("v", StringComparison.OrdinalIgnoreCase) && token.Length >= 4)
                    ids.Add(token);
            }
        }

        return ids;
    }

    public static IReadOnlyList<WingetInstalledAppEntry> ParseWingetInstalledApps(string wingetListOutput)
    {
        var apps = new List<WingetInstalledAppEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(wingetListOutput)) return apps;

        var lines = NormalizeWingetLines(wingetListOutput);
        int sepIndex = FindSeparatorIndex(lines);
        if (sepIndex < 0) return apps;

        int[]? colStarts = sepIndex > 0 ? ExtractColumnStarts(lines[sepIndex - 1]) : null;

        for (int i = sepIndex + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            string name = string.Empty;
            string id = string.Empty;
            string version = string.Empty;

            if (colStarts != null && colStarts.Length >= 3)
            {
                name = SliceColumn(line, colStarts, 0);
                id = SliceColumn(line, colStarts, 1);
                version = SliceColumn(line, colStarts, 2);
            }
            else
            {
                var cols = Regex.Split(line.Trim(), @"\s{2,}");
                if (cols.Length >= 3)
                {
                    name = cols[0].Trim();
                    id = cols[1].Trim();
                    version = cols[2].Trim();
                }
            }

            // Filtra apenas pacotes com ID válido do winget (ex.: Publisher.App), ignorando entradas ARP\...
            if (string.IsNullOrWhiteSpace(id)
                || !id.Contains('.')
                || id.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("MSIX\\", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seen.Add(id)) continue;

            apps.Add(new WingetInstalledAppEntry(
                string.IsNullOrWhiteSpace(name) ? id : name,
                id,
                string.IsNullOrWhiteSpace(version) ? "—" : version));
        }

        return apps;
    }

    public static Dictionary<string, string> ParseWingetInstalledVersions(string wingetListOutput)
    {
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in ParseWingetInstalledApps(wingetListOutput))
        {
            if (app.InstalledVersion != "—")
                versions[app.Id] = app.InstalledVersion;
        }
        return versions;
    }

    public static IReadOnlyList<WingetUpgradeEntry> ParseWingetUpgradeResults(string wingetUpgradeOutput)
    {
        var results = new List<WingetUpgradeEntry>();
        if (string.IsNullOrWhiteSpace(wingetUpgradeOutput)) return results;

        var lines = NormalizeWingetLines(wingetUpgradeOutput);
        int sepIndex = FindSeparatorIndex(lines);
        if (sepIndex < 0) return results;

        int[]? colStarts = sepIndex > 0 ? ExtractColumnStarts(lines[sepIndex - 1]) : null;

        for (int i = sepIndex + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            string name = string.Empty;
            string id = string.Empty;
            string installedVersion = string.Empty;
            string availableVersion = string.Empty;

            if (colStarts != null && colStarts.Length >= 4)
            {
                name = SliceColumn(line, colStarts, 0);
                id = SliceColumn(line, colStarts, 1);
                installedVersion = SliceColumn(line, colStarts, 2);
                availableVersion = SliceColumn(line, colStarts, 3);
            }
            else
            {
                var cols = Regex.Split(line.Trim(), @"\s{2,}");
                if (cols.Length >= 4)
                {
                    name = cols[0].Trim();
                    id = cols[1].Trim();
                    installedVersion = cols[2].Trim();
                    availableVersion = cols[3].Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(id) || !id.Contains('.') || string.IsNullOrWhiteSpace(availableVersion))
                continue;

            results.Add(new WingetUpgradeEntry(name, id, installedVersion, availableVersion));
        }

        return results;
    }

    public static WingetUpgradeEntry? MatchUpgradeForPackage(string packageId, IReadOnlyList<WingetUpgradeEntry> upgrades)
    {
        if (string.IsNullOrWhiteSpace(packageId) || upgrades.Count == 0)
            return null;

        var exact = upgrades.FirstOrDefault(u => string.Equals(u.Id, packageId, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        return upgrades.FirstOrDefault(u =>
            u.Id.EndsWith('…') &&
            packageId.StartsWith(u.Id[..^1], StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<WingetUpgradeEntry> FilterIgnoredUpgrades(
        IReadOnlyList<WingetUpgradeEntry> upgrades,
        HashSet<string> ignoredIds)
    {
        if (ignoredIds.Count == 0)
            return upgrades;

        return upgrades
            .Where(u => !IsPackageIgnored(u.Id, ignoredIds))
            .ToList();
    }

    private static bool IsPackageIgnored(string packageId, HashSet<string> ignoredIds)
    {
        if (ignoredIds.Contains(packageId)) return true;
        if (packageId.EndsWith('…'))
        {
            string prefix = packageId[..^1];
            return ignoredIds.Any(id => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }

    public async Task<IReadOnlyList<WingetUpgradeEntry>> CheckSystemUpdatesForCheckupAsync()
    {
        string output = await RunWingetCaptureAsync("upgrade --accept-source-agreements");
        var allUpgrades = ParseWingetUpgradeResults(output);
        return FilterIgnoredUpgrades(allUpgrades, GetIgnoredUpdateAppIds());
    }

    public async Task<WingetBatchResult> InstallSelectedAsync(
        IEnumerable<CatalogPackageItem> packages,
        Action<string> onProgress,
        CancellationToken cancellationToken = default)
    {
        var queue = packages.Where(p => p.IsSelected).ToList();
        var succeeded = new List<string>();
        var failed = new List<string>();
        bool cancelled = false;

        foreach (var pkg in queue)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                pkg.StatusText = "Cancelado";
                break;
            }

            pkg.StatusText = "Instalando...";
            onProgress($"Instalando {pkg.Name} ({pkg.Id})...");

            string args = $"install --id {pkg.Id} --exact --silent --accept-package-agreements --accept-source-agreements";
            var (status, exitCode, diag) = await RunWingetCommandAsync(args, TimeSpan.FromMinutes(10), cancellationToken);

            if (status == WingetOperationStatus.Success)
            {
                pkg.IsInstalled = true;
                pkg.IsSelected = false;
                pkg.StatusText = "Instalado";
                succeeded.Add(pkg.Name);
                RecordInstalledPackage(pkg, string.IsNullOrWhiteSpace(pkg.Version) ? null : pkg.Version);
                _logger.RecordAction("Apps (winget)", $"Instalado {pkg.Name}", newValue: pkg.Id);
            }
            else if (status == WingetOperationStatus.Cancelled)
            {
                cancelled = true;
                pkg.StatusText = "Cancelado";
                break;
            }
            else
            {
                string reason = diag ?? $"Código {exitCode}";
                pkg.StatusText = status == WingetOperationStatus.Timeout ? "Tempo esgotado" : $"Falha ({exitCode})";
                failed.Add($"{pkg.Name}: {reason}");
            }
        }

        return new WingetBatchResult(succeeded.Count, failed.Count, cancelled, succeeded, failed);
    }

    public async Task<bool> ReinstallPackageAsync(InstalledAppHistoryItem item, Action<string> onProgress)
    {
        item.StatusText = "Reinstalando...";
        onProgress($"Reinstalando {item.Name} ({item.Id})...");

        string args = $"install --id {item.Id} --exact --force --silent --accept-package-agreements --accept-source-agreements";
        int exitCode = await RunWingetAsync(args);

        if (exitCode == 0)
        {
            item.IsStillInstalled = true;
            item.LastUpdatedAt = DateTimeOffset.Now;
            item.StatusText = item.IsUpdateIgnored ? "Ignorado" : "Instalado";
            RecordInstalledPackage(new CatalogPackageItem
            {
                Id = item.Id,
                Name = item.Name,
                Category = item.IsFromDefaultCatalog ? item.Category : "Busca"
            }, item.InstalledVersion != "—" ? item.InstalledVersion : null);
            _logger.RecordAction("Apps (winget)", $"Reinstalado {item.Name}", newValue: item.Id);
            return true;
        }

        item.StatusText = $"Falha ({exitCode})";
        return false;
    }

    public async Task<(int UpdatesAvailable, int IgnoredUpdates, int CheckedCount)> CheckHistoryUpdatesAsync(
        IList<InstalledAppHistoryItem> items)
    {
        if (items.Count == 0)
            return (0, 0, 0);

        var upgradeTask = RunWingetCaptureAsync("upgrade --accept-source-agreements");
        var listTask = RunWingetCaptureAsync("list --accept-source-agreements");
        await Task.WhenAll(upgradeTask, listTask);

        string upgradeOutput = await upgradeTask;
        string listOutput = await listTask;

        var upgrades = ParseWingetUpgradeResults(upgradeOutput);
        var installedIds = ParseWingetInstalledIds(listOutput);
        var installedVersions = ParseWingetInstalledVersions(listOutput);
        var ignoredIds = GetIgnoredUpdateAppIds();

        var persisted = LoadInstalledHistory();
        bool historyChanged = false;
        int activeUpdatesCount = 0;
        int ignoredUpdatesCount = 0;

        foreach (var item in items)
        {
            bool isIgnored = IsPackageIgnored(item.Id, ignoredIds);
            item.IsUpdateIgnored = isIgnored;

            var match = MatchUpgradeForPackage(item.Id, upgrades);
            if (match != null)
            {
                item.IsStillInstalled = true;
                item.InstalledVersion = string.IsNullOrWhiteSpace(match.InstalledVersion) ? item.InstalledVersion : match.InstalledVersion;
                item.AvailableVersion = match.AvailableVersion;
                item.HasUpdateAvailable = true;

                if (isIgnored)
                {
                    item.IsSelected = false;
                    item.StatusText = "Ignorado";
                    ignoredUpdatesCount++;
                }
                else
                {
                    item.IsSelected = true;
                    item.StatusText = "Atualização disponível";
                    activeUpdatesCount++;
                }
            }
            else
            {
                bool stillInstalled = installedIds.Contains(item.Id)
                    || installedVersions.ContainsKey(item.Id)
                    || installedVersions.Keys.Any(k => k.EndsWith('…') && item.Id.StartsWith(k[..^1], StringComparison.OrdinalIgnoreCase));

                item.HasUpdateAvailable = false;
                item.AvailableVersion = null;
                item.IsSelected = false;
                item.IsStillInstalled = stillInstalled;

                if (stillInstalled)
                {
                    if (installedVersions.TryGetValue(item.Id, out string? ver) && !string.IsNullOrWhiteSpace(ver))
                        item.InstalledVersion = ver;
                    item.StatusText = isIgnored ? "Ignorado" : "Atualizado";
                }
                else
                {
                    item.StatusText = "Não instalado";
                }
            }

            var rec = persisted.FirstOrDefault(r => string.Equals(r.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            if (rec != null && item.InstalledVersion != "—" && rec.InstalledVersion != item.InstalledVersion)
            {
                rec.InstalledVersion = item.InstalledVersion;
                historyChanged = true;
            }
        }

        // Garante que qualquer app retornado por 'winget upgrade' mas ainda ausente na lista também seja exibido
        foreach (var upg in upgrades)
        {
            bool alreadyTracked = items.Any(i =>
                string.Equals(i.Id, upg.Id, StringComparison.OrdinalIgnoreCase)
                || (upg.Id.EndsWith('…') && i.Id.StartsWith(upg.Id[..^1], StringComparison.OrdinalIgnoreCase))
                || (i.Id.EndsWith('…') && upg.Id.StartsWith(i.Id[..^1], StringComparison.OrdinalIgnoreCase)));
            if (alreadyTracked) continue;

            bool isIgnored = IsPackageIgnored(upg.Id, ignoredIds);
            var extItem = new InstalledAppHistoryItem
            {
                Id = upg.Id,
                Name = string.IsNullOrWhiteSpace(upg.Name) ? upg.Id : upg.Name,
                Category = "No sistema",
                IsFromDefaultCatalog = IsInDefaultCatalog(upg.Id),
                Origin = AppInstallOrigin.External,
                InstalledVersion = string.IsNullOrWhiteSpace(upg.InstalledVersion) ? "—" : upg.InstalledVersion,
                AvailableVersion = upg.AvailableVersion,
                HasUpdateAvailable = true,
                IsStillInstalled = true,
                IsUpdateIgnored = isIgnored,
                IsSelected = !isIgnored,
                StatusText = isIgnored ? "Ignorado" : "Atualização disponível"
            };
            items.Add(extItem);
            if (isIgnored) ignoredUpdatesCount++;
            else activeUpdatesCount++;
        }

        if (historyChanged)
            SaveInstalledHistory(persisted);

        return (activeUpdatesCount, ignoredUpdatesCount, items.Count);
    }

    public async Task<(int Updated, int Failed)> UpgradePackagesAsync(
        IEnumerable<InstalledAppHistoryItem> items,
        Action<string> onProgress)
    {
        var queue = items.ToList();
        int ok = 0;
        int fail = 0;
        var persisted = LoadInstalledHistory();
        bool historyChanged = false;

        foreach (var item in queue)
        {
            item.StatusText = "Atualizando...";
            onProgress($"Atualizando {item.Name} ({item.Id})...");

            string args = $"upgrade --id {item.Id} --exact --silent --accept-package-agreements --accept-source-agreements";
            int exitCode = await RunWingetAsync(args);

            if (exitCode == 0)
            {
                if (!string.IsNullOrWhiteSpace(item.AvailableVersion))
                    item.InstalledVersion = item.AvailableVersion;
                item.AvailableVersion = null;
                item.HasUpdateAvailable = false;
                item.IsSelected = false;
                item.IsStillInstalled = true;
                item.LastUpdatedAt = DateTimeOffset.Now;
                item.StatusText = item.IsUpdateIgnored ? "Ignorado" : "Atualizado";
                ok++;

                var rec = persisted.FirstOrDefault(r => string.Equals(r.Id, item.Id, StringComparison.OrdinalIgnoreCase));
                if (rec != null)
                {
                    rec.LastUpdatedAt = item.LastUpdatedAt;
                    if (item.InstalledVersion != "—")
                        rec.InstalledVersion = item.InstalledVersion;
                    historyChanged = true;
                }

                _logger.RecordAction("Apps (winget)", $"Atualizado {item.Name}", newValue: item.Id);
            }
            else
            {
                item.StatusText = $"Falha ({exitCode})";
                fail++;
            }
        }

        if (historyChanged)
            SaveInstalledHistory(persisted);

        return (ok, fail);
    }

    public async Task<WingetSearchResult> SearchWingetDetailedAsync(string query, CancellationToken cancellationToken = default)
    {
        string sanitized = new string(query.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '.' || c == '_').ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(sanitized))
            return new WingetSearchResult(WingetOperationStatus.Success, Array.Empty<CatalogPackageItem>());

        var timeout = TimeSpan.FromSeconds(45);
        var installedTask = RunWingetCaptureDetailedAsync("list --accept-source-agreements", timeout, cancellationToken);
        var searchTask = RunWingetCaptureDetailedAsync($"search \"{sanitized}\" --accept-source-agreements", timeout, cancellationToken);
        await Task.WhenAll(installedTask, searchTask);

        var searchRes = await searchTask;
        if (searchRes.Status != WingetOperationStatus.Success)
            return new WingetSearchResult(searchRes.Status, Array.Empty<CatalogPackageItem>(), searchRes.DiagnosticMessage);

        var installedRes = await installedTask;
        var installedIds = installedRes.Status == WingetOperationStatus.Success
            ? ParseWingetInstalledIds(installedRes.Output)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var items = ParseWingetSearchResults(searchRes.Output, installedIds);
        return new WingetSearchResult(WingetOperationStatus.Success, items);
    }

    public async Task<IReadOnlyList<CatalogPackageItem>> SearchWingetAsync(string query, CancellationToken cancellationToken = default)
    {
        var res = await SearchWingetDetailedAsync(query, cancellationToken);
        return res.Items;
    }

    public static IReadOnlyList<CatalogPackageItem> ParseWingetSearchResults(string output, HashSet<string> installedIds)
    {
        var results = new List<CatalogPackageItem>();
        if (string.IsNullOrWhiteSpace(output)) return results;

        var lines = NormalizeWingetLines(output);
        int sepIndex = FindSeparatorIndex(lines);
        if (sepIndex < 0) return results;

        int[]? colStarts = sepIndex > 0 ? ExtractColumnStarts(lines[sepIndex - 1]) : null;

        for (int i = sepIndex + 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || line.Length < 5) continue;

            string name = string.Empty;
            string id = string.Empty;
            string version = string.Empty;
            string source = "winget";

            if (colStarts != null && colStarts.Length >= 3)
            {
                name = SliceColumn(line, colStarts, 0);
                id = SliceColumn(line, colStarts, 1);
                version = SliceColumn(line, colStarts, 2);
                if (colStarts.Length >= 4)
                {
                    string src = SliceColumn(line, colStarts, 3);
                    if (!string.IsNullOrWhiteSpace(src) && !src.Contains(':'))
                        source = src;
                }
            }
            else
            {
                var cols = Regex.Split(line.Trim(), @"\s{2,}");
                if (cols.Length < 2) continue;
                name = cols[0].Trim();
                id = cols[1].Trim();
                if (cols.Length >= 3) version = cols[2].Trim();
                if (cols.Length >= 4 && !cols[3].Contains(':')) source = cols[3].Trim();
            }

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || !id.Contains('.'))
                continue;

            bool installed = installedIds.Contains(id);
            results.Add(new CatalogPackageItem
            {
                Name = name,
                Id = id,
                Category = source,
                Source = source,
                Version = version,
                Scope = "machine",
                IsInstalled = installed,
                StatusText = installed ? "Instalado" : "Disponível"
            });

            if (results.Count >= 30) break;
        }

        return results;
    }

    public static WingetOperationStatus ClassifyWingetFailure(int exitCode, string? outputOrError)
    {
        string text = outputOrError ?? string.Empty;
        if (exitCode == unchecked((int)0x8A15000F)
            || exitCode == unchecked((int)0x8A15000E)
            || text.Contains("0x8a15000f", StringComparison.OrdinalIgnoreCase)
            || text.Contains("failed when searching source", StringComparison.OrdinalIgnoreCase)
            || text.Contains("falha ao pesquisar a origem", StringComparison.OrdinalIgnoreCase))
        {
            return WingetOperationStatus.SourceError;
        }
        return WingetOperationStatus.Failed;
    }

    public static string GetDiagnosticMessage(WingetOperationStatus status, int exitCode = -1) => status switch
    {
        WingetOperationStatus.WingetNotFound => "O winget (Instalador de Aplicativo do Windows) não foi encontrado neste sistema.",
        WingetOperationStatus.SourceError => "Falha ao acessar a fonte de pacotes do winget. Verifique sua conexão ou tente atualizar as fontes.",
        WingetOperationStatus.Timeout => "A operação no winget excedeu o tempo limite. Tente novamente em instantes.",
        WingetOperationStatus.Cancelled => "Operação no winget cancelada pelo usuário.",
        _ => $"O winget retornou erro (código {exitCode})."
    };

    private static List<string> NormalizeWingetLines(string output)
    {
        var lines = new List<string>();
        foreach (string raw in output.Split('\n'))
        {
            // Remove o '\r' final típico de CRLF no Windows antes de descartar animações de spinner separadas por '\r'
            string trimmedCr = raw.TrimEnd('\r');
            string segment = trimmedCr.Contains('\r') ? trimmedCr[(trimmedCr.LastIndexOf('\r') + 1)..] : trimmedCr;
            lines.Add(segment.TrimEnd());
        }
        return lines;
    }

    private static int FindSeparatorIndex(List<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length >= 5 && trimmed.All(c => c == '-'))
                return i;
        }
        return -1;
    }

    private static int[]? ExtractColumnStarts(string headerLine)
    {
        var matches = Regex.Matches(headerLine, @"\S+");
        if (matches.Count < 3) return null;
        return matches.Select(m => m.Index).ToArray();
    }

    private static string SliceColumn(string line, int[] colStarts, int colIndex)
    {
        if (colIndex < 0 || colIndex >= colStarts.Length) return string.Empty;
        int start = colStarts[colIndex];
        if (start >= line.Length) return string.Empty;

        int end = colIndex + 1 < colStarts.Length
            ? Math.Min(colStarts[colIndex + 1], line.Length)
            : line.Length;

        return line[start..end].Trim();
    }

    private static async Task<(WingetOperationStatus Status, string Output, string? DiagnosticMessage)> RunWingetCaptureDetailedAsync(
        string arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Process? proc = null;
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            proc = Process.Start(psi);
            if (proc == null)
                return (WingetOperationStatus.WingetNotFound, string.Empty, GetDiagnosticMessage(WingetOperationStatus.WingetNotFound));

            var outTask = proc.StandardOutput.ReadToEndAsync(linkedCts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(linkedCts.Token);
            await proc.WaitForExitAsync(linkedCts.Token);

            string output = await outTask;
            string error = await errTask;

            // winget search/list pode retornar código != 0 apenas quando nenhum pacote é encontrado (0x8A150014)
            if (proc.ExitCode != 0 && proc.ExitCode != unchecked((int)0x8A150014))
            {
                var status = ClassifyWingetFailure(proc.ExitCode, output + "\n" + error);
                if (status == WingetOperationStatus.SourceError)
                    return (status, output, GetDiagnosticMessage(status, proc.ExitCode));
            }

            return (WingetOperationStatus.Success, output, null);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (WingetOperationStatus.WingetNotFound, string.Empty, GetDiagnosticMessage(WingetOperationStatus.WingetNotFound));
        }
        catch (OperationCanceledException)
        {
            TryKillProcess(proc);
            var status = cancellationToken.IsCancellationRequested
                ? WingetOperationStatus.Cancelled
                : WingetOperationStatus.Timeout;
            return (status, string.Empty, GetDiagnosticMessage(status));
        }
        catch (Exception ex)
        {
            return (WingetOperationStatus.Failed, string.Empty, ex.Message);
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static async Task<(WingetOperationStatus Status, int ExitCode, string? DiagnosticMessage)> RunWingetCommandAsync(
        string arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Process? proc = null;
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            proc = Process.Start(psi);
            if (proc == null)
                return (WingetOperationStatus.WingetNotFound, -1, GetDiagnosticMessage(WingetOperationStatus.WingetNotFound));

            var outTask = proc.StandardOutput.ReadToEndAsync(linkedCts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(linkedCts.Token);
            await proc.WaitForExitAsync(linkedCts.Token);

            if (proc.ExitCode == 0)
                return (WingetOperationStatus.Success, 0, null);

            string combined = (await outTask) + "\n" + (await errTask);
            var status = ClassifyWingetFailure(proc.ExitCode, combined);
            return (status, proc.ExitCode, GetDiagnosticMessage(status, proc.ExitCode));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (WingetOperationStatus.WingetNotFound, -1, GetDiagnosticMessage(WingetOperationStatus.WingetNotFound));
        }
        catch (OperationCanceledException)
        {
            TryKillProcess(proc);
            var status = cancellationToken.IsCancellationRequested
                ? WingetOperationStatus.Cancelled
                : WingetOperationStatus.Timeout;
            return (status, -1, GetDiagnosticMessage(status));
        }
        catch (Exception ex)
        {
            return (WingetOperationStatus.Failed, -1, ex.Message);
        }
        finally
        {
            proc?.Dispose();
        }
    }

    private static void TryKillProcess(Process? proc)
    {
        try
        {
            if (proc != null && !proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch { }
    }

    private static async Task<string> RunWingetCaptureAsync(string arguments, CancellationToken cancellationToken = default)
    {
        var res = await RunWingetCaptureDetailedAsync(arguments, TimeSpan.FromSeconds(45), cancellationToken);
        return res.Output;
    }

    private static async Task<HashSet<string>> QueryInstalledWingetIdsAsync(CancellationToken cancellationToken = default)
    {
        string output = await RunWingetCaptureAsync("list --accept-source-agreements", cancellationToken);
        return ParseWingetInstalledIds(output);
    }

    private static async Task<int> RunWingetAsync(string arguments, CancellationToken cancellationToken = default)
    {
        var res = await RunWingetCommandAsync(arguments, TimeSpan.FromMinutes(10), cancellationToken);
        return res.ExitCode;
    }
}
