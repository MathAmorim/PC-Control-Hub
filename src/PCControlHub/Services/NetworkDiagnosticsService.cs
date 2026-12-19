using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PCControlHub.Services;

public sealed record NetworkDiagnosticsStats(
    int SentCount,
    int ReceivedCount,
    double AveragePingMs,
    double JitterMs,
    double PacketLossPercent,
    long? LastPingMs);

public sealed record NetworkDiagnosticStepResult(
    string StepName,
    bool Success,
    string Detail,
    double? LatencyMs = null);

public sealed record FullNetworkDiagnosticReport(
    string TargetHost,
    DateTimeOffset TestedAt,
    IReadOnlyList<NetworkDiagnosticStepResult> Steps,
    string Conclusion)
{
    public string FormattedHeader => $"Destino: {TargetHost} · Testado em {TestedAt.LocalDateTime:dd/MM/yyyy HH:mm:ss}";
}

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

    public async Task<FullNetworkDiagnosticReport> RunFullDiagnosticAsync(
        string host,
        Action<string> onProgress,
        CancellationToken cancellationToken = default)
    {
        string target = string.IsNullOrWhiteSpace(host) ? "1.1.1.1" : host.Trim();
        var testedAt = DateTimeOffset.Now;
        var steps = new List<NetworkDiagnosticStepResult>();

        // 1. Resolução DNS
        onProgress($"Resolvendo DNS para {target}...");
        IPAddress? resolvedIp = null;
        bool dnsOk = false;
        if (IPAddress.TryParse(target, out var literalIp))
        {
            resolvedIp = literalIp;
            dnsOk = true;
            steps.Add(new NetworkDiagnosticStepResult("Resolução DNS", true, $"Endereço IP direto ({literalIp}).", 0));
        }
        else
        {
            var dnsSw = Stopwatch.StartNew();
            try
            {
                using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                dnsCts.CancelAfter(TimeSpan.FromSeconds(5));
                var addresses = await Dns.GetHostAddressesAsync(target, dnsCts.Token);
                dnsSw.Stop();
                resolvedIp = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
                if (resolvedIp != null)
                {
                    dnsOk = true;
                    steps.Add(new NetworkDiagnosticStepResult("Resolução DNS", true, $"Resolvido para {resolvedIp} em {dnsSw.ElapsedMilliseconds} ms.", dnsSw.ElapsedMilliseconds));
                }
                else
                {
                    steps.Add(new NetworkDiagnosticStepResult("Resolução DNS", false, "Nenhum endereço IP retornado pelo servidor DNS."));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                steps.Add(new NetworkDiagnosticStepResult("Resolução DNS", false, $"Falha na resolução DNS ({ex.Message}). Verifique seu servidor DNS ou conexão local."));
            }
        }

        if (!dnsOk || resolvedIp == null)
        {
            return new FullNetworkDiagnosticReport(
                target,
                testedAt,
                steps,
                BuildConclusion(dnsOk: false, icmpOk: false, tcpOk: false));
        }

        // 2. ICMP Ping (4 amostras)
        onProgress($"Testando ICMP (Ping) até {resolvedIp}...");
        var pingSamples = new List<long?>();
        using (var ping = new Ping())
        {
            for (int i = 0; i < 4; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var reply = await ping.SendPingAsync(resolvedIp, 1500);
                    pingSamples.Add(reply.Status == IPStatus.Success ? reply.RoundtripTime : null);
                }
                catch
                {
                    pingSamples.Add(null);
                }
            }
        }
        var pingStats = ComputeStats(pingSamples);
        bool icmpOk = pingStats.ReceivedCount > 0;
        steps.Add(new NetworkDiagnosticStepResult(
            "ICMP (Ping)",
            icmpOk,
            icmpOk
                ? $"Média {pingStats.AveragePingMs:F1} ms · Jitter {pingStats.JitterMs:F1} ms · Perda {pingStats.PacketLossPercent:F0}% ({pingStats.ReceivedCount}/{pingStats.SentCount})."
                : "Sem resposta ICMP (100% perda). Pode haver bloqueio de ICMP por firewall, roteador ou VPN.",
            icmpOk ? pingStats.AveragePingMs : null));

        // 3. Conectividade TCP/HTTPS (porta 443) — alternativa quando ICMP é bloqueado
        onProgress($"Testando conectividade TCP/HTTPS (443) em {target}...");
        bool tcpOk = false;
        var tcpSw = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient();
            using var tcpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            tcpCts.CancelAfter(TimeSpan.FromSeconds(4));
            await tcp.ConnectAsync(resolvedIp, 443, tcpCts.Token);
            tcpSw.Stop();
            tcpOk = true;
            steps.Add(new NetworkDiagnosticStepResult("TCP/HTTPS (443)", true, $"Conexão estabelecida em {tcpSw.ElapsedMilliseconds} ms.", tcpSw.ElapsedMilliseconds));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            steps.Add(new NetworkDiagnosticStepResult("TCP/HTTPS (443)", false, $"Não conectou na porta 443 ({ex.Message})."));
        }

        // 4. Rota simplificada (até 10 saltos, cancelável)
        onProgress($"Verificando rota até {resolvedIp}...");
        var hops = new List<string>();
        bool reachedDest = false;
        using (var tracePing = new Ping())
        {
            byte[] payload = new byte[32];
            for (int ttl = 1; ttl <= 10; ttl++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var opts = new PingOptions(ttl, dontFragment: true);
                    var reply = await tracePing.SendPingAsync(resolvedIp, 900, payload, opts);
                    if (reply.Status == IPStatus.TtlExpired || reply.Status == IPStatus.Success)
                    {
                        hops.Add($"{ttl}: {reply.Address} ({reply.RoundtripTime} ms)");
                        if (reply.Status == IPStatus.Success)
                        {
                            reachedDest = true;
                            break;
                        }
                    }
                    else
                    {
                        hops.Add($"{ttl}: *");
                    }
                }
                catch
                {
                    hops.Add($"{ttl}: *");
                }
            }
        }

        int respondingHops = hops.Count(h => !h.EndsWith("*"));
        steps.Add(new NetworkDiagnosticStepResult(
            "Rota (Traceroute)",
            reachedDest || respondingHops > 0,
            reachedDest
                ? $"Destino alcançado em {hops.Count} salto(s): {string.Join(" → ", hops.Take(5))}"
                : respondingHops > 0
                    ? $"{respondingHops} salto(s) responderam (firewalls/VPNs podem ocultar saltos intermediários): {string.Join(" → ", hops.Take(4))}"
                    : "Nenhum salto respondeu ao traceroute (comum em redes com VPN ou firewall bloqueando ICMP)."));

        return new FullNetworkDiagnosticReport(
            target,
            testedAt,
            steps,
            BuildConclusion(dnsOk, icmpOk, tcpOk));
    }

    public static string BuildConclusion(bool dnsOk, bool icmpOk, bool tcpOk)
    {
        if (!dnsOk)
            return "Falha de DNS: o domínio não pôde ser resolvido. Verifique seu DNS local, roteador ou VPN.";
        if (icmpOk && tcpOk)
            return "Conectividade saudável: DNS, ICMP e TCP/HTTPS (443) responderam normalmente.";
        if (!icmpOk && tcpOk)
            return "Serviço acessível via TCP/HTTPS (443), mas ICMP (Ping) está bloqueado por firewall, provedor ou VPN.";
        if (icmpOk && !tcpOk)
            return "Host alcançável via Ping, porém a porta 443 (HTTPS) não respondeu — o serviço remoto pode estar indisponível ou filtrado.";
        return "Falha de rota ou destino inacessível: DNS resolveu, mas nem ICMP nem TCP/HTTPS (443) responderam.";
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
