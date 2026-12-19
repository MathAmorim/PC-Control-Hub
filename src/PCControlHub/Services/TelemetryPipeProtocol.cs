using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public enum TelemetryPipeCommand
{
    Unknown = 0,
    Ping,
    Query,
    Reset,
    Sensors
}

public sealed record HardwareTelemetrySnapshot(
    string? CpuName,
    double? CpuLoadPercent,
    double? CpuTemperatureCelsius,
    double? CpuClockMhz,
    List<GpuAdapterSnapshot> GpuAdapters);

/// <summary>
/// Protocolo local somente leitura (Named Pipe) entre o serviço de telemetria e a interface em modo usuário padrão.
/// </summary>
public static class TelemetryPipeProtocol
{
    public const string ServiceName = "PCControlHubTelemetry";
    public const string ServiceDisplayName = "PC Control Hub - Telemetria de Desempenho";
    public const string ServiceDescription = "Coleta métricas de FPS e frametime via ETW em segundo plano sob demanda para o Monitor de Desempenho sem exigir privilégios de administrador na interface.";
    public const string PipeName = "PCControlHub.Telemetry.v1";
    public const int MaxRequestLength = 128;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static bool TryParseRequest(string? raw, out TelemetryPipeCommand command, out int processId)
    {
        command = TelemetryPipeCommand.Unknown;
        processId = 0;

        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxRequestLength)
            return false;

        string trimmed = raw.Trim();
        if (string.Equals(trimmed, "PING", StringComparison.Ordinal))
        {
            command = TelemetryPipeCommand.Ping;
            return true;
        }

        if (string.Equals(trimmed, "RESET", StringComparison.Ordinal))
        {
            command = TelemetryPipeCommand.Reset;
            return true;
        }

        if (string.Equals(trimmed, "SENSORS", StringComparison.Ordinal))
        {
            command = TelemetryPipeCommand.Sensors;
            return true;
        }

        if (trimmed.StartsWith("QUERY ", StringComparison.Ordinal))
        {
            string pidText = trimmed[6..].Trim();
            if (int.TryParse(pidText, out int pid) && pid > 4)
            {
                command = TelemetryPipeCommand.Query;
                processId = pid;
                return true;
            }
        }

        return false;
    }

    public static string SerializeSnapshot(FrameMetricsSnapshot? snapshot)
    {
        if (snapshot == null)
            return "NONE";
        return JsonSerializer.Serialize(snapshot, JsonOptions);
    }

    public static FrameMetricsSnapshot? DeserializeSnapshot(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return null;

        string trimmed = response.Trim();
        if (string.Equals(trimmed, "NONE", StringComparison.Ordinal) || string.Equals(trimmed, "ERR", StringComparison.Ordinal))
            return null;

        try
        {
            return JsonSerializer.Deserialize<FrameMetricsSnapshot>(trimmed, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static string SerializeHardwareSnapshot(HardwareTelemetrySnapshot? snapshot)
    {
        if (snapshot == null)
            return "NONE";
        return JsonSerializer.Serialize(snapshot, JsonOptions);
    }

    public static HardwareTelemetrySnapshot? DeserializeHardwareSnapshot(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return null;

        string trimmed = response.Trim();
        if (string.Equals(trimmed, "NONE", StringComparison.Ordinal) || string.Equals(trimmed, "ERR", StringComparison.Ordinal))
            return null;

        try
        {
            return JsonSerializer.Deserialize<HardwareTelemetrySnapshot>(trimmed, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static string? SendRequest(string request, string pipeName = PipeName, int connectTimeoutMs = 200)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None);
            client.Connect(connectTimeoutMs);

            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);

            writer.WriteLine(request);
            return reader.ReadLine();
        }
        catch
        {
            return null;
        }
    }
}
