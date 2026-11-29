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

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        string current = AppInfo.Version;
        string url = $"https://api.github.com/repos/{AppInfo.GitHubOwner}/{AppInfo.GitHubRepo}/releases/latest";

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

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            string? tagName = doc.RootElement.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
            string? htmlUrl = doc.RootElement.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : null;

            if (string.IsNullOrWhiteSpace(tagName))
            {
                return new UpdateCheckResult(false, current, null, null, "Resposta de release sem tag de versão.");
            }

            string cleanLatest = tagName.Trim().TrimStart('v', 'V');
            bool newer = IsNewerVersion(current, cleanLatest);

            return new UpdateCheckResult(
                newer,
                current,
                cleanLatest,
                htmlUrl,
                newer
                    ? $"Nova versão disponível: v{cleanLatest} (atual: v{current})."
                    : $"Você já está na versão mais recente (v{current}).");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, current, null, null, $"Erro ao verificar atualizações: {ex.Message}");
        }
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
