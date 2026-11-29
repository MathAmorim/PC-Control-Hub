using System.Net.NetworkInformation;

namespace PCControlHub.Services;

public sealed record NetworkDiagnosticsStats(
    int SentCount,
    int ReceivedCount,
    double AveragePingMs,
    double JitterMs,
    double PacketLossPercent,
    long? LastPingMs);

public sealed class NetworkDiagnosticsService
{
    public async Task RunContinuousPingAsync(
        string host,
        int count,
        Action<NetworkDiagnosticsStats> onUpdate,
        CancellationToken cancellationToken = default)
    {
        var samples = new List<long?>();
        using var ping = new Ping();

        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            long? rtt = null;
            try
            {
                var reply = await ping.SendPingAsync(host, 1500);
                if (reply.Status == IPStatus.Success)
                    rtt = reply.RoundtripTime;
            }
            catch
            {
                rtt = null;
            }

            samples.Add(rtt);
            onUpdate(ComputeStats(samples));

            if (i < count - 1)
                await Task.Delay(350, cancellationToken);
        }
    }

    public static NetworkDiagnosticsStats ComputeStats(IReadOnlyList<long?> samples)
    {
        int sent = samples.Count;
        if (sent == 0)
            return new NetworkDiagnosticsStats(0, 0, 0, 0, 0, null);

        var valid = samples.Where(s => s.HasValue).Select(s => s!.Value).ToList();
        int received = valid.Count;
        double loss = (double)(sent - received) / sent * 100.0;

        if (received == 0)
            return new NetworkDiagnosticsStats(sent, 0, 0, 0, Math.Round(loss, 1), null);

        double avg = valid.Average();
        double jitter = 0;
        if (valid.Count > 1)
        {
            double sumDiff = 0;
            for (int i = 1; i < valid.Count; i++)
                sumDiff += Math.Abs(valid[i] - valid[i - 1]);
            jitter = sumDiff / (valid.Count - 1);
        }

        return new NetworkDiagnosticsStats(
            sent,
            received,
            Math.Round(avg, 1),
            Math.Round(jitter, 1),
            Math.Round(loss, 1),
            samples[^1]);
    }
}
