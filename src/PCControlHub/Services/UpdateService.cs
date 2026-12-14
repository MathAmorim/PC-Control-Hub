using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class UpdateService
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PCControlHub", AppInfo.Version));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool includePrereleases, CancellationToken cancellationToken = default)
    {
        string current = AppInfo.Version;
        string url = $"https://api.github.com/repos/{AppInfo.GitHubOwner}/{AppInfo.GitHubRepo}/releases?per_page=15";

        try
        {
            using var response = await Http.GetAsync(url, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult(false, current, null, null, "Nenhum release publicado no GitHub até o momento.");

            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(false, current, null, null, AppErrorCatalog.FormatMessage(AppErrorCode.UpdateCheckFailed, $"HTTP {(int)response.StatusCode}"), ErrorCode: AppErrorCatalog.CodeOf(AppErrorCode.UpdateCheckFailed));

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            return EvaluateReleasesJson(json, current, includePrereleases);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, current, null, null, AppErrorCatalog.FormatMessage(AppErrorCode.UpdateCheckFailed, ex.Message), ErrorCode: AppErrorCatalog.CodeOf(AppErrorCode.UpdateCheckFailed));
        }
    }

    public static UpdateCheckResult EvaluateReleasesJson(string json, string currentVersion, bool includePrereleases)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return new UpdateCheckResult(false, currentVersion, null, null, "Nenhum release publicado no GitHub até o momento.");

        string? bestTag = null;
        string? bestUrl = null;
        string? bestInstallerUrl = null;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            bool isDraft = item.TryGetProperty("draft", out var draftEl) && draftEl.GetBoolean();
            if (isDraft) continue;

            bool isPre = item.TryGetProperty("prerelease", out var preEl) && preEl.GetBoolean();
            if (isPre && !includePrereleases) continue;

            string? tag = item.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
            string? htmlUrl = item.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag)) continue;

            string cleanTag = tag.Trim().TrimStart('v', 'V');
            if (bestTag == null || IsNewerVersion(bestTag, cleanTag))
            {
                bestTag = cleanTag;
                bestUrl = htmlUrl;
                bestInstallerUrl = ExtractSetupAssetUrl(item);
            }
        }

        if (bestTag == null)
            return new UpdateCheckResult(false, currentVersion, null, null, "Nenhum release compatível encontrado no GitHub.");

        bool newer = IsNewerVersion(currentVersion, bestTag);
        return new UpdateCheckResult(
            newer,
            currentVersion,
            bestTag,
            bestUrl,
            newer
                ? $"Nova versão disponível: v{bestTag} (atual: v{currentVersion})."
                : $"Você já está na versão mais recente (v{currentVersion}).",
            bestInstallerUrl);
    }

    public async Task<CommandExecutionResult> DownloadAndInstallUpdateAsync(
        string installerDownloadUrl,
        Action<string> onProgress,
        CancellationToken cancellationToken = default)
    {
        try
        {
            string tempInstaller = Path.Combine(Path.GetTempPath(), $"PCControlHub-Setup-Update-{Guid.NewGuid():N}.exe");
            using var downloadClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            downloadClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PCControlHub", AppInfo.Version));

            onProgress("Baixando instalador da atualização...");
            using var response = await downloadClient.GetAsync(installerDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            long? totalBytes = response.Content.Headers.ContentLength;
            await using (var src = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var dst = File.Create(tempInstaller))
            {
                byte[] buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    double mb = received / 1024d / 1024d;
                    if (totalBytes.HasValue && totalBytes.Value > 0)
                    {
                        double totalMb = totalBytes.Value / 1024d / 1024d;
                        onProgress($"Baixando atualização: {mb:F1} / {totalMb:F1} MB...");
                    }
                    else
                    {
                        onProgress($"Baixando atualização: {mb:F1} MB...");
                    }
                }
            }

            onProgress("Iniciando instalador silencioso...");
            var psi = new ProcessStartInfo
            {
                FileName = tempInstaller,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                UseShellExecute = true
            };
            Process.Start(psi);
            return new CommandExecutionResult(0, true, "Instalador iniciado. O aplicativo será reiniciado automaticamente.");
        }
        catch (Exception ex)
        {
            return new CommandExecutionResult(-1, false, AppErrorCatalog.FormatMessage(AppErrorCode.UpdateInstallFailed, ex.Message), AppErrorCatalog.CodeOf(AppErrorCode.UpdateInstallFailed));
        }
    }

    private static string? ExtractSetupAssetUrl(JsonElement releaseItem)
    {
        if (!releaseItem.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var asset in assetsEl.EnumerateArray())
        {
            string? name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            string? dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(dl)
                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
            {
                return dl;
            }
        }
        return null;
    }

    public static bool IsNewerVersion(string current, string latest)
    {
        static (Version Ver, bool IsPrerelease, string Prerelease) Parse(string raw)
        {
            string noBuild = raw.Split('+')[0];
            int dashIdx = noBuild.IndexOf('-');
            string basePart = dashIdx >= 0 ? noBuild[..dashIdx] : noBuild;
            string pre = dashIdx >= 0 ? noBuild[(dashIdx + 1)..] : string.Empty;
            var ver = Version.TryParse(basePart, out var parsed) ? parsed : new Version(0, 0, 0);
            return (ver, !string.IsNullOrEmpty(pre), pre);
        }

        var c = Parse(current);
        var l = Parse(latest);

        if (l.Ver != c.Ver)
            return l.Ver > c.Ver;

        if (c.IsPrerelease != l.IsPrerelease)
            return c.IsPrerelease && !l.IsPrerelease;

        return string.Compare(l.Prerelease, c.Prerelease, StringComparison.OrdinalIgnoreCase) > 0;
    }
}
