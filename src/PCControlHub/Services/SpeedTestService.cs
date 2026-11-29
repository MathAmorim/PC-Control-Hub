using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;

namespace PCControlHub.Services;

public sealed record SpeedTestResult(
    double LatencyMs,
    double DownloadMbps,
    double UploadMbps,
    string Summary);

public sealed class SpeedTestService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public static double CalculateMbps(long bytesTransferred, double elapsedSeconds)
    {
        if (bytesTransferred <= 0 || elapsedSeconds <= 0) return 0;
        return Math.Round((bytesTransferred * 8.0) / (elapsedSeconds * 1_000_000.0), 1);
    }

    public async Task<SpeedTestResult> RunAsync(Action<string> onStatus, CancellationToken cancellationToken = default)
    {
        onStatus("Medindo latência base...");
        double pingMs = await MeasurePingAsync("1.1.1.1");

        onStatus("Medindo velocidade de download...");
        double downloadMbps = await MeasureDownloadMbpsAsync(cancellationToken);

        onStatus("Medindo velocidade de upload...");
        double uploadMbps = await MeasureUploadMbpsAsync(cancellationToken);

        string summary = $"Ping: {pingMs:F0} ms · Download: {downloadMbps:F1} Mbps · Upload: {uploadMbps:F1} Mbps";
        return new SpeedTestResult(pingMs, downloadMbps, uploadMbps, summary);
    }

    private static async Task<double> MeasurePingAsync(string host)
    {
        try
        {
            using var ping = new Ping();
            var r = await ping.SendPingAsync(host, 2000);
            return r.Status == IPStatus.Success ? r.RoundtripTime : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static async Task<double> MeasureDownloadMbpsAsync(CancellationToken ct)
    {
        const string url = "https://speed.cloudflare.com/__down?bytes=25000000";
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            byte[] buffer = new byte[81920];
            long totalBytes = 0;
            var sw = Stopwatch.StartNew();

            while (sw.Elapsed.TotalSeconds < 8.0)
            {
                int read = await stream.ReadAsync(buffer, ct);
                if (read <= 0) break;
                totalBytes += read;
            }

            sw.Stop();
            return CalculateMbps(totalBytes, sw.Elapsed.TotalSeconds);
        }
        catch
        {
            return 0;
        }
    }

    private static async Task<double> MeasureUploadMbpsAsync(CancellationToken ct)
    {
        const string url = "https://speed.cloudflare.com/__up";
        try
        {
            byte[] payload = new byte[4 * 1024 * 1024]; // 4 MB
            new Random(42).NextBytes(payload);
            using var content = new ByteArrayContent(payload);

            var sw = Stopwatch.StartNew();
            using var response = await Http.PostAsync(url, content, ct);
            sw.Stop();

            return response.IsSuccessStatusCode
                ? CalculateMbps(payload.Length, sw.Elapsed.TotalSeconds)
                : 0;
        }
        catch
        {
            return 0;
        }
    }
}
