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
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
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
            {
                return new UpdateCheckResult(false, current, null, null, "Nenhum release publicado no GitHub até o momento.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, current, null, null, $"Não foi possível verificar atualizações (HTTP {(int)response.StatusCode}).");
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            return EvaluateReleasesJson(json, current, includePrereleases);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, current, null, null, $"Erro ao verificar atualizações: {ex.Message}");
        }
    }

    public static UpdateCheckResult EvaluateReleasesJson(string json, string currentVersion, bool includePrereleases)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            return new UpdateCheckResult(false, currentVersion, null, null, "Nenhum release publicado no GitHub até o momento.");
        }

        string? bestTag = null;
        string? bestUrl = null;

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
            }
        }

        if (bestTag == null)
        {
            return new UpdateCheckResult(false, currentVersion, null, null, "Nenhum release compatível encontrado no GitHub.");
        }

        bool newer = IsNewerVersion(currentVersion, bestTag);
        return new UpdateCheckResult(
            newer,
            currentVersion,
            bestTag,
            bestUrl,
            newer
                ? $"Nova versão disponível: v{bestTag} (atual: v{currentVersion})."
                : $"Você já está na versão mais recente (v{currentVersion}).");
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

        // Versão estável (sem prerelease) é mais recente que prerelease de mesmo número
        if (c.IsPrerelease != l.IsPrerelease)
            return c.IsPrerelease && !l.IsPrerelease;

        return string.Compare(l.Prerelease, c.Prerelease, StringComparison.OrdinalIgnoreCase) > 0;
    }
}
