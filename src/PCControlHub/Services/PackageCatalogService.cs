using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed partial class CatalogPackageItem : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Scope { get; init; } = "machine";

    public string Monogram => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private string _statusText = "Disponível";
}

public sealed class PackageCatalogService
{
    private readonly AuditLoggerService _logger;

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

    public PackageCatalogService(AuditLoggerService logger)
    {
        _logger = logger;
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

    public async Task<(int Installed, int Failed)> InstallSelectedAsync(
        IEnumerable<CatalogPackageItem> packages,
        Action<string> onProgress)
    {
        var queue = packages.Where(p => p.IsSelected).ToList();
        int ok = 0;
        int fail = 0;

        foreach (var pkg in queue)
        {
            pkg.StatusText = "Instalando...";
            onProgress($"Instalando {pkg.Name} ({pkg.Id})...");

            string args = $"install --id {pkg.Id} --exact --silent --accept-package-agreements --accept-source-agreements";
            int exitCode = await RunWingetAsync(args);

            if (exitCode == 0)
            {
                pkg.IsInstalled = true;
                pkg.IsSelected = false;
                pkg.StatusText = "Instalado";
                ok++;
                _logger.RecordAction("Apps (winget)", $"Instalado {pkg.Name}", newValue: pkg.Id);
            }
            else
            {
                pkg.StatusText = $"Falha ({exitCode})";
                fail++;
            }
        }

        return (ok, fail);
    }

    public async Task<IReadOnlyList<CatalogPackageItem>> SearchWingetAsync(string query)
    {
        string sanitized = new string(query.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '.' || c == '_').ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(sanitized))
            return Array.Empty<CatalogPackageItem>();

        var installedTask = QueryInstalledWingetIdsAsync();
        var searchTask = RunWingetCaptureAsync($"search \"{sanitized}\" --accept-source-agreements");
        await Task.WhenAll(installedTask, searchTask);

        return ParseWingetSearchResults(await searchTask, await installedTask);
    }

    public static IReadOnlyList<CatalogPackageItem> ParseWingetSearchResults(string output, HashSet<string> installedIds)
    {
        var results = new List<CatalogPackageItem>();
        if (string.IsNullOrWhiteSpace(output)) return results;

        bool passedSeparator = false;
        foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("---", StringComparison.Ordinal))
            {
                passedSeparator = true;
                continue;
            }
            if (!passedSeparator || line.Length < 5) continue;

            // Separa colunas por 2+ espaços (formato padrão da tabela do winget search)
            var cols = System.Text.RegularExpressions.Regex.Split(line, @"\s{2,}");
            if (cols.Length < 2) continue;

            string name = cols[0].Trim();
            string id = cols[1].Trim();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || !id.Contains('.'))
                continue;

            bool installed = installedIds.Contains(id);
            results.Add(new CatalogPackageItem
            {
                Name = name,
                Id = id,
                Category = "winget",
                Scope = "machine",
                IsInstalled = installed,
                StatusText = installed ? "Instalado" : "Disponível"
            });

            if (results.Count >= 30) break;
        }

        return results;
    }

    private static async Task<string> RunWingetCaptureAsync(string arguments)
    {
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
                StandardOutputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return string.Empty;
            string output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return output;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<HashSet<string>> QueryInstalledWingetIdsAsync()
    {
        string output = await RunWingetCaptureAsync("list --accept-source-agreements");
        return ParseWingetInstalledIds(output);
    }

    private static async Task<int> RunWingetAsync(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget",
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
