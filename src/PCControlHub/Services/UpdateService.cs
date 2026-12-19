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
        string? bestInstallerName = null;
        string? bestChecksumUrl = null;
        string? bestNotes = null;
        bool bestIsPre = false;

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
                bestIsPre = isPre;
                bestNotes = item.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;
                (bestInstallerUrl, bestInstallerName) = ExtractSetupAsset(item);
                bestChecksumUrl = ExtractChecksumAssetUrl(item);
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
            bestInstallerUrl,
            ChecksumDownloadUrl: bestChecksumUrl,
            InstallerFileName: bestInstallerName,
            ReleaseNotes: bestNotes,
            IsPrerelease: bestIsPre);
    }

    public async Task<CommandExecutionResult> DownloadAndInstallUpdateAsync(
        string installerDownloadUrl,
        string? checksumDownloadUrl,
        string? installerFileName,
        Action<string> onProgress,
        AuditLoggerService? auditLogger = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(checksumDownloadUrl))
        {
            const string reason = "A release não fornece arquivo de verificação SHA-256 (SHA256SUMS.txt). Execução bloqueada por segurança.";
            auditLogger?.LogDiagnostic($"[PCH-5003] Atualização bloqueada: {reason}");
            return new CommandExecutionResult(
                -1,
                false,
                AppErrorCatalog.FormatMessage(AppErrorCode.UpdateInstallFailed, reason),
                AppErrorCatalog.CodeOf(AppErrorCode.UpdateInstallFailed));
        }

        string effectiveFileName = !string.IsNullOrWhiteSpace(installerFileName)
            ? installerFileName
            : Path.GetFileName(new Uri(installerDownloadUrl).AbsolutePath);

        string tempInstaller = Path.Combine(Path.GetTempPath(), $"PCControlHub-Setup-Update-{Guid.NewGuid():N}.exe");
        bool launchSucceeded = false;

        try
        {
            using var downloadClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            downloadClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PCControlHub", AppInfo.Version));

            onProgress("Baixando manifesto de verificação (SHA-256)...");
            string checksumsContent = await downloadClient.GetStringAsync(checksumDownloadUrl, cancellationToken);
            if (InstallerVerificationService.ParseExpectedSha256(checksumsContent, effectiveFileName) == null)
            {
                const string reason = "Hash SHA-256 do instalador não encontrado no manifesto da release. Execução bloqueada.";
                auditLogger?.LogDiagnostic($"[PCH-5003] Atualização bloqueada para {effectiveFileName}: hash ausente no manifesto.");
                return new CommandExecutionResult(
                    -1,
                    false,
                    AppErrorCatalog.FormatMessage(AppErrorCode.UpdateInstallFailed, reason),
                    AppErrorCatalog.CodeOf(AppErrorCode.UpdateInstallFailed));
            }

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

            onProgress("Validando integridade e autenticidade do instalador...");
            var verification = InstallerVerificationService.VerifyInstaller(
                tempInstaller,
                effectiveFileName,
                checksumsContent);

            if (!verification.IsValid)
            {
                auditLogger?.LogDiagnostic($"[PCH-5003] Validação do instalador rejeitada ({effectiveFileName}): {verification.Message}");
                return new CommandExecutionResult(
                    -1,
                    false,
                    AppErrorCatalog.FormatMessage(AppErrorCode.UpdateInstallFailed, verification.Message),
                    AppErrorCatalog.CodeOf(AppErrorCode.UpdateInstallFailed));
            }

            onProgress("Iniciando instalador silencioso...");
            var psi = new ProcessStartInfo
            {
                FileName = tempInstaller,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                UseShellExecute = true
            };
            Process.Start(psi);
            launchSucceeded = true;
            auditLogger?.RecordAction("Atualização", $"Instalador validado e iniciado ({effectiveFileName})", newValue: verification.ComputedSha256?[..16]);
            return new CommandExecutionResult(0, true, "Instalador validado e iniciado. O aplicativo será reiniciado automaticamente.");
        }
        catch (OperationCanceledException)
        {
            auditLogger?.LogDiagnostic("[PCH-5003] Download/instalação de atualização cancelado pelo usuário.");
            return new CommandExecutionResult(
                -1,
                false,
                "Download da atualização cancelado.",
                AppErrorCatalog.CodeOf(AppErrorCode.UpdateInstallFailed));
        }
        catch (Exception ex)
        {
            auditLogger?.LogDiagnostic($"[PCH-5003] Falha ao baixar/validar atualização: {ex.GetType().Name}: {ex.Message}");
            return new CommandExecutionResult(
                -1,
                false,
                AppErrorCatalog.FormatMessage(AppErrorCode.UpdateInstallFailed, ex.Message),
                AppErrorCatalog.CodeOf(AppErrorCode.UpdateInstallFailed));
        }
        finally
        {
            if (!launchSucceeded)
                TryDeleteTempFile(tempInstaller);
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignora se o arquivo temporário já foi removido ou está bloqueado
        }
    }

    private static (string? Url, string? FileName) ExtractSetupAsset(JsonElement releaseItem)
    {
        if (!releaseItem.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
            return (null, null);

        foreach (var asset in assetsEl.EnumerateArray())
        {
            string? name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            string? dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(dl)
                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
            {
                return (dl, name);
            }
        }
        return (null, null);
    }

    private static string? ExtractChecksumAssetUrl(JsonElement releaseItem)
    {
        if (!releaseItem.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var asset in assetsEl.EnumerateArray())
        {
            string? name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            string? dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(dl)
                && (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)))
            {
                return dl;
            }
        }
        return null;
    }

    public static string FormatReleaseNotesForDisplay(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return "Sem notas adicionais para esta versão.";

        var outputLines = new List<string>();
        foreach (string rawLine in markdown.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            string line = rawLine.Trim();

            if (string.IsNullOrEmpty(line))
            {
                if (outputLines.Count > 0 && !string.IsNullOrEmpty(outputLines[^1]))
                    outputLines.Add(string.Empty);
                continue;
            }

            // Ignora linha de cabeçalho redundante ("## Novidades da v...") e link de comparação
            if (line.StartsWith("## ", StringComparison.Ordinal)
                || line.StartsWith("**Full Changelog**", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Full Changelog:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Remove links Markdown [texto](url) -> texto
            line = System.Text.RegularExpressions.Regex.Replace(line, @"\[([^\]]+)\]\([^)]+\)", "$1");
            // Remove marcações inline de negrito, itálico e código
            line = System.Text.RegularExpressions.Regex.Replace(line, @"\*\*([^*]+)\*\*", "$1");
            line = System.Text.RegularExpressions.Regex.Replace(line, @"\*([^*]+)\*", "$1");
            line = line.Replace("`", string.Empty);

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                string heading = line[4..].Trim();
                if (outputLines.Count > 0 && !string.IsNullOrEmpty(outputLines[^1]))
                    outputLines.Add(string.Empty);
                outputLines.Add(heading);
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                outputLines.Add("• " + line[2..].Trim());
            }
            else
            {
                outputLines.Add(line);
            }
        }

        while (outputLines.Count > 0 && string.IsNullOrEmpty(outputLines[^1]))
            outputLines.RemoveAt(outputLines.Count - 1);

        return outputLines.Count > 0
            ? string.Join(Environment.NewLine, outputLines)
            : "Sem notas adicionais para esta versão.";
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
