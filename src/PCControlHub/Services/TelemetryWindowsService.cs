using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using LibreHardwareMonitor.Hardware;
using PCControlHub.Models;

namespace PCControlHub.Services;

/// <summary>
/// Servidor Named Pipe somente leitura usado pelo serviço de telemetria (e testável isoladamente em testes unitários).
/// </summary>
public sealed class TelemetryPipeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly Func<TelemetryPipeCommand, int, string> _handler;
    private readonly bool _applyServiceAcl;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public TelemetryPipeServer(
        string pipeName,
        Func<TelemetryPipeCommand, int, string> handler,
        bool applyServiceAcl = true)
    {
        _pipeName = pipeName;
        _handler = handler;
        _applyServiceAcl = applyServiceAcl;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        if (_cts == null) return;
        try { _cts.Cancel(); } catch { }
        try { _loopTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
        _cts = null;
        _loopTask = null;
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServerStream();
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await HandleClientAsync(server, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(100, ct).ConfigureAwait(false); } catch { break; }
            }
            finally
            {
                if (server != null)
                {
                    try { server.Dispose(); } catch { }
                }
            }
        }
    }

    private NamedPipeServerStream CreateServerStream()
    {
        if (!_applyServiceAcl)
        {
            return new NamedPipeServerStream(
                _pipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }

        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 1024,
            outBufferSize: 4096,
            pipeSecurity: security);
    }

    private async Task HandleClientAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        string response = TelemetryPipeProtocol.TryParseRequest(line, out var cmd, out int pid)
            ? _handler(cmd, pid)
            : "ERR";

        await writer.WriteLineAsync(response.AsMemory(), ct).ConfigureAwait(false);
        try { server.WaitForPipeDrain(); } catch { }
    }

    public void Dispose() => Stop();
}

/// <summary>
/// Serviço Windows em segundo plano (Sessão 0) que coleta FPS via ETW sob demanda e entrega via Named Pipe.
/// Fica ocioso (~0% CPU) quando nenhum cliente consulta por mais de 10 segundos.
/// </summary>
public sealed class TelemetryWindowsService : ServiceBase
{
    private const double IdleShutdownSeconds = 10.0;
    private readonly object _etwLock = new();
    private readonly object _sensorLock = new();
    private FrameMonitorService? _frameMonitor;
    private Computer? _sensorComputer;
    private TelemetryPipeServer? _pipeServer;
    private System.Threading.Timer? _idleTimer;
    private long _lastQueryTimestamp;
    private long _lastSensorTimestamp;

    public TelemetryWindowsService()
    {
        ServiceName = TelemetryPipeProtocol.ServiceName;
        CanStop = true;
        CanPauseAndContinue = false;
        AutoLog = false;
    }

    public static void RunAsService()
    {
        using var service = new TelemetryWindowsService();
        Run(service);
    }

    protected override void OnStart(string[] args)
    {
        _lastQueryTimestamp = 0;
        _lastSensorTimestamp = 0;
        _pipeServer = new TelemetryPipeServer(TelemetryPipeProtocol.PipeName, HandlePipeCommand, applyServiceAcl: true);
        _pipeServer.Start();
        _idleTimer = new System.Threading.Timer(OnIdleCheck, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    protected override void OnStop()
    {
        try { _idleTimer?.Dispose(); } catch { }
        _idleTimer = null;

        try { _pipeServer?.Dispose(); } catch { }
        _pipeServer = null;

        StopEtwIfRunning();
        StopSensorsIfRunning();
    }

    private string HandlePipeCommand(TelemetryPipeCommand command, int processId)
    {
        switch (command)
        {
            case TelemetryPipeCommand.Ping:
                return "PONG";

            case TelemetryPipeCommand.Reset:
                lock (_etwLock)
                {
                    _frameMonitor?.ResetSessionPeaks();
                }
                return "OK";

            case TelemetryPipeCommand.Query:
                FrameMetricsSnapshot? snapshot;
                lock (_etwLock)
                {
                    _lastQueryTimestamp = Stopwatch.GetTimestamp();
                    if (_frameMonitor == null)
                    {
                        _frameMonitor = new FrameMonitorService();
                        _frameMonitor.StartLocalEtwOnly();
                    }
                    else if (!_frameMonitor.IsRunning)
                    {
                        _frameMonitor.StartLocalEtwOnly();
                    }

                    snapshot = _frameMonitor.GetStatsForProcess(processId);
                }
                return TelemetryPipeProtocol.SerializeSnapshot(snapshot);

            case TelemetryPipeCommand.Sensors:
                HardwareTelemetrySnapshot? hwSnapshot = null;
                lock (_sensorLock)
                {
                    _lastSensorTimestamp = Stopwatch.GetTimestamp();
                    try
                    {
                        if (_sensorComputer == null)
                        {
                            _sensorComputer = HardwareSensorService.CreateConfiguredComputer();
                            _sensorComputer.Open();
                        }

                        hwSnapshot = HardwareSensorService.CollectSnapshot(_sensorComputer);
                    }
                    catch
                    {
                        try { _sensorComputer?.Close(); } catch { }
                        _sensorComputer = null;
                    }
                }
                return TelemetryPipeProtocol.SerializeHardwareSnapshot(hwSnapshot);

            default:
                return "ERR";
        }
    }

    private void OnIdleCheck(object? state)
    {
        lock (_etwLock)
        {
            if (_frameMonitor != null && _lastQueryTimestamp != 0
                && Stopwatch.GetElapsedTime(_lastQueryTimestamp).TotalSeconds >= IdleShutdownSeconds)
            {
                try { _frameMonitor.Dispose(); } catch { }
                _frameMonitor = null;
                _lastQueryTimestamp = 0;
            }
        }

        lock (_sensorLock)
        {
            if (_sensorComputer != null && _lastSensorTimestamp != 0
                && Stopwatch.GetElapsedTime(_lastSensorTimestamp).TotalSeconds >= IdleShutdownSeconds)
            {
                try { _sensorComputer.Close(); } catch { }
                _sensorComputer = null;
                _lastSensorTimestamp = 0;
            }
        }
    }

    private void StopEtwIfRunning()
    {
        lock (_etwLock)
        {
            try { _frameMonitor?.Dispose(); } catch { }
            _frameMonitor = null;
        }
    }

    private void StopSensorsIfRunning()
    {
        lock (_sensorLock)
        {
            try { _sensorComputer?.Close(); } catch { }
            _sensorComputer = null;
        }
    }
}

/// <summary>
/// Instala, atualiza e inicia o serviço de telemetria PCControlHubTelemetry via sc.exe (requer privilégios elevados).
/// </summary>
public static class TelemetryServiceInstaller
{
    public static bool IsPipeAvailable() =>
        string.Equals(TelemetryPipeProtocol.SendRequest("PING", connectTimeoutMs: 180), "PONG", StringComparison.Ordinal);

    public static async Task<CommandExecutionResult> InstallOrUpdateAndStartAsync(string? executablePathOverride = null)
    {
        string? exePath = string.IsNullOrWhiteSpace(executablePathOverride)
            ? Environment.ProcessPath
            : executablePathOverride;

        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return new CommandExecutionResult(-1, false, "Executável do PC Control Hub não localizado.");

        string binPath = $"\\\"{exePath}\\\" --telemetry-service";

        // Para o serviço se já estiver em execução
        await RunScAsync($"stop {TelemetryPipeProtocol.ServiceName}");
        await Task.Delay(500);

        // Tenta atualizar configuração se já existir; caso contrário cria
        var query = await RunScAsync($"query {TelemetryPipeProtocol.ServiceName}");
        if (query.ExitCode == 0)
        {
            var cfg = await RunScAsync($"config {TelemetryPipeProtocol.ServiceName} binPath= \"{binPath}\" start= delayed-auto DisplayName= \"{TelemetryPipeProtocol.ServiceDisplayName}\"");
            if (cfg.ExitCode != 0)
                return new CommandExecutionResult(cfg.ExitCode, false, $"Falha ao atualizar serviço de telemetria: {cfg.Output}");
        }
        else
        {
            var create = await RunScAsync($"create {TelemetryPipeProtocol.ServiceName} binPath= \"{binPath}\" start= delayed-auto DisplayName= \"{TelemetryPipeProtocol.ServiceDisplayName}\"");
            if (create.ExitCode != 0)
                return new CommandExecutionResult(create.ExitCode, false, $"Falha ao registrar serviço de telemetria: {create.Output}");
        }

        await RunScAsync($"description {TelemetryPipeProtocol.ServiceName} \"{TelemetryPipeProtocol.ServiceDescription}\"");
        await RunScAsync($"failure {TelemetryPipeProtocol.ServiceName} reset= 86400 actions= restart/5000/restart/10000/\"\"/0");

        var start = await RunScAsync($"start {TelemetryPipeProtocol.ServiceName}");
        if (start.ExitCode != 0 && start.ExitCode != 1056) // 1056 = já está em execução
            return new CommandExecutionResult(start.ExitCode, false, $"Serviço registrado, mas não pôde ser iniciado: {start.Output}");

        // Aguarda até 3s o pipe responder
        for (int i = 0; i < 15; i++)
        {
            if (IsPipeAvailable())
                return new CommandExecutionResult(0, true, "Serviço de telemetria ativado com sucesso. O Monitor de Desempenho já funciona sem UAC.");
            await Task.Delay(200);
        }

        return new CommandExecutionResult(0, true, "Serviço de telemetria instalado e iniciado.");
    }

    private static async Task<(int ExitCode, string Output)> RunScAsync(string arguments)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            p.Start();
            string stdout = await p.StandardOutput.ReadToEndAsync();
            string stderr = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            return (p.ExitCode, (stdout + " " + stderr).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
