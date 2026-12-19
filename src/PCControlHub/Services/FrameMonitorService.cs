using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace PCControlHub.Services;

public enum FpsCaptureState
{
    Stopped,
    WaitingForGame,
    Active,
    PermissionDenied,
    Error
}

public sealed record GameWindowBounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
}

public sealed record FrameMetricsSnapshot(
    int ProcessId,
    double Fps,
    double FrameTimeMs,
    double Low1Fps,
    double MinFps,
    double MaxFps,
    GameWindowBounds? WindowBounds = null,
    string CaptureApi = "DXGI");

/// <summary>
/// Monitora FPS, frametime, 1% low e Mín/Máx via eventos ETW (DXGI / DX12 / D3D9 / WDDM-Vulkan) sem injeção de DLL.
/// </summary>
public sealed class FrameMonitorService : IDisposable
{
    private const string SessionName = "PCControlHub-Frames";
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnlProvider = new("802EC45A-1E99-4B83-9920-87C98277A4D7");
    private const int DxgiPresentStart = 42;
    private const int D3D9PresentStart = 1;
    private const int DxgKrnlPresentHistory = 184;
    private const double HistoryMs = 5_000;
    public const double MaxSampleAgeSeconds = 2.0;

    private TraceEventSession? _session;
    private Thread? _thread;
    private bool _useTelemetryPipe;
    private int _consecutivePipeFailures;
    private readonly object _lock = new();
    private readonly Dictionary<int, Queue<double>> _presents = new();
    private readonly Dictionary<int, long> _lastSeen = new();
    private readonly Dictionary<int, string> _processApi = new();
    private readonly Dictionary<int, (double Min, double Max)> _sessionMinMax = new();

    public bool IsRunning => _useTelemetryPipe || _thread?.IsAlive == true;
    public bool IsUsingTelemetryService => _useTelemetryPipe;
    public FpsCaptureState CaptureState { get; private set; } = FpsCaptureState.Stopped;
    public string? LastError { get; private set; }

    public string DiagnosticStatusText => CaptureState switch
    {
        FpsCaptureState.Active => _useTelemetryPipe
            ? "Captura ativa (serviço em segundo plano)"
            : "Captura ativa (DXGI / DX12 / D3D9 / Vulkan)",
        FpsCaptureState.WaitingForGame => _useTelemetryPipe
            ? "Aguardando jogo em foco"
            : "Aguardando jogo em foco (sem quadros recentes)",
        FpsCaptureState.PermissionDenied => "Serviço de telemetria inativo — ative para medir FPS sem executar como administrador",
        FpsCaptureState.Error => $"Falha na captura de FPS: {LastError ?? "erro desconhecido"}",
        _ => "Monitor de FPS parado"
    };

    public void Start()
    {
        if (IsRunning) return;

        if (!ElevationHelperService.IsCurrentProcessElevated() && TelemetryServiceInstaller.IsPipeAvailable())
        {
            _useTelemetryPipe = true;
            _consecutivePipeFailures = 0;
            LastError = null;
            CaptureState = FpsCaptureState.WaitingForGame;
            return;
        }

        StartLocalEtwOnly();
    }

    public void StartLocalEtwOnly()
    {
        if (_thread?.IsAlive == true) return;
        _useTelemetryPipe = false;

        try
        {
            _session = new TraceEventSession(SessionName, TraceEventSessionOptions.Create) { StopOnDispose = true };
            _session.EnableProvider(DxgiProvider, TraceEventLevel.Informational, ulong.MaxValue, null);
            _session.EnableProvider(D3D9Provider, TraceEventLevel.Informational, ulong.MaxValue, null);
            // DxgKrnl cobre caminhos de flip WDDM usados por DX12 e Vulkan em modo janela sem bordas
            _session.EnableProvider(DxgKrnlProvider, TraceEventLevel.Informational, 0x0000000000000001UL, null);
            _session.Source.AllEvents += OnEvent;

            _thread = new Thread(() =>
            {
                try { _session.Source.Process(); }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    CaptureState = FpsCaptureState.Error;
                }
            })
            {
                IsBackground = true,
                Name = "PCControlHub-ETW"
            };
            _thread.Start();
            LastError = null;
            CaptureState = FpsCaptureState.WaitingForGame;
        }
        catch (UnauthorizedAccessException ex)
        {
            LastError = ex.Message;
            CaptureState = FpsCaptureState.PermissionDenied;
            _session?.Dispose();
            _session = null;
        }
        catch (COMException ex) when ((uint)ex.HResult == 0x80070005)
        {
            LastError = ex.Message;
            CaptureState = FpsCaptureState.PermissionDenied;
            _session?.Dispose();
            _session = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            CaptureState = FpsCaptureState.Error;
            _session?.Dispose();
            _session = null;
        }
    }

    public void Stop()
    {
        _useTelemetryPipe = false;
        _consecutivePipeFailures = 0;
        try { _session?.Dispose(); }
        catch { }
        _session = null;
        _thread = null;
        CaptureState = FpsCaptureState.Stopped;
    }

    public void ResetSessionPeaks()
    {
        if (_useTelemetryPipe)
        {
            TelemetryPipeProtocol.SendRequest("RESET", connectTimeoutMs: 150);
            return;
        }

        lock (_lock)
        {
            _sessionMinMax.Clear();
        }
    }

    public static bool IsSampleFresh(double ageSeconds, double maxAgeSeconds = MaxSampleAgeSeconds) =>
        ageSeconds >= 0 && ageSeconds <= maxAgeSeconds;

    public static bool IsEligibleForegroundProcess(int processId, int selfProcessId) =>
        processId > 4 && processId != selfProcessId;

    public FrameMetricsSnapshot? GetStatsForProcess(int pid)
    {
        if (_thread?.IsAlive != true || pid <= 4)
            return null;

        double[] ts;
        string api;
        lock (_lock)
        {
            PruneExpiredLocked();
            if (!_presents.TryGetValue(pid, out var q) || q.Count < 3)
                return null;
            if (!_lastSeen.TryGetValue(pid, out long seen) || !IsSampleFresh(Stopwatch.GetElapsedTime(seen).TotalSeconds))
                return null;
            ts = q.ToArray();
            api = _processApi.TryGetValue(pid, out var detectedApi) ? detectedApi : "DXGI";
        }

        var snapshot = ComputeFrameStats(pid, ts);
        if (snapshot == null)
            return null;

        lock (_lock)
        {
            if (_sessionMinMax.TryGetValue(pid, out var mm))
            {
                double min = Math.Min(mm.Min, snapshot.Fps);
                double max = Math.Max(mm.Max, snapshot.Fps);
                _sessionMinMax[pid] = (min, max);
                return snapshot with { MinFps = min, MaxFps = max, CaptureApi = api };
            }
            else
            {
                _sessionMinMax[pid] = (snapshot.Fps, snapshot.Fps);
                return snapshot with { CaptureApi = api };
            }
        }
    }

    public FrameMetricsSnapshot? GetForegroundStats()
    {
        if (!IsRunning) return null;

        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            CaptureState = FpsCaptureState.WaitingForGame;
            return null;
        }

        _ = GetWindowThreadProcessId(hwnd, out uint rawPid);
        int pid = (int)rawPid;
        if (!IsEligibleForegroundProcess(pid, Environment.ProcessId))
        {
            CaptureState = FpsCaptureState.WaitingForGame;
            return null;
        }

        FrameMetricsSnapshot? snapshot;
        if (_useTelemetryPipe)
        {
            string? response = TelemetryPipeProtocol.SendRequest($"QUERY {pid}", connectTimeoutMs: 150);
            if (response == null)
            {
                _consecutivePipeFailures++;
                if (_consecutivePipeFailures >= 5)
                {
                    _useTelemetryPipe = false;
                    CaptureState = FpsCaptureState.PermissionDenied;
                }
                else
                {
                    CaptureState = FpsCaptureState.WaitingForGame;
                }
                return null;
            }

            _consecutivePipeFailures = 0;
            snapshot = TelemetryPipeProtocol.DeserializeSnapshot(response);
        }
        else
        {
            snapshot = GetStatsForProcess(pid);
        }

        if (snapshot == null)
        {
            CaptureState = FpsCaptureState.WaitingForGame;
            return null;
        }

        CaptureState = FpsCaptureState.Active;

        GameWindowBounds? bounds = null;
        if (GetClientRect(hwnd, out RECT clientRect) && clientRect.Right > clientRect.Left && clientRect.Bottom > clientRect.Top)
        {
            var topLeft = new POINT { X = clientRect.Left, Y = clientRect.Top };
            var bottomRight = new POINT { X = clientRect.Right, Y = clientRect.Bottom };
            if (ClientToScreen(hwnd, ref topLeft) && ClientToScreen(hwnd, ref bottomRight)
                && bottomRight.X > topLeft.X && bottomRight.Y > topLeft.Y)
            {
                bounds = new GameWindowBounds(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
            }
        }
        if (bounds == null && GetWindowRect(hwnd, out RECT rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
            bounds = new GameWindowBounds(rect.Left, rect.Top, rect.Right, rect.Bottom);

        return snapshot with { WindowBounds = bounds };
    }

    public static FrameMetricsSnapshot? ComputeFrameStats(int processId, IReadOnlyList<double> timestampsMs)
    {
        if (timestampsMs.Count < 3) return null;

        double last = timestampsMs[^1];
        int first = 0;
        for (int i = 0; i < timestampsMs.Count; i++)
        {
            if (timestampsMs[i] >= last - 1000.0)
            {
                first = i;
                break;
            }
        }

        double spanMs = last - timestampsMs[first];
        int frameCount = timestampsMs.Count - 1 - first;
        if (spanMs <= 0 || frameCount <= 0) return null;

        double fps = frameCount / (spanMs / 1000.0);
        double avgFrameTime = spanMs / frameCount;

        var deltas = new List<double>(timestampsMs.Count - 1);
        for (int i = 1; i < timestampsMs.Count; i++)
        {
            double d = timestampsMs[i] - timestampsMs[i - 1];
            if (d > 0) deltas.Add(d);
        }

        double low1Fps = fps;
        double minFps = fps;
        double maxFps = fps;

        if (deltas.Count > 0)
        {
            deltas.Sort();
            int idx99 = Math.Clamp((int)Math.Floor(deltas.Count * 0.99), 0, deltas.Count - 1);
            double p99FrameMs = deltas[idx99];
            if (p99FrameMs > 0)
                low1Fps = 1000.0 / p99FrameMs;

            double maxDelta = deltas[^1];
            double minDelta = deltas[0];
            if (maxDelta > 0) minFps = Math.Min(fps, 1000.0 / maxDelta);
            if (minDelta > 0) maxFps = Math.Max(fps, 1000.0 / minDelta);
        }

        return new FrameMetricsSnapshot(
            processId,
            Math.Round(fps, 0),
            Math.Round(avgFrameTime, 1),
            Math.Round(low1Fps, 0),
            Math.Round(minFps, 0),
            Math.Round(maxFps, 0));
    }

    private void PruneExpiredLocked()
    {
        var expired = new List<int>();
        foreach (var kv in _lastSeen)
        {
            if (Stopwatch.GetElapsedTime(kv.Value).TotalSeconds > 15.0)
                expired.Add(kv.Key);
        }

        foreach (int pid in expired)
        {
            _lastSeen.Remove(pid);
            _presents.Remove(pid);
            _processApi.Remove(pid);
            _sessionMinMax.Remove(pid);
        }
    }

    private void OnEvent(TraceEvent e)
    {
        int id = (int)e.ID;
        string? api = null;
        if (e.ProviderGuid == DxgiProvider && id == DxgiPresentStart)
            api = "DXGI/DX12";
        else if (e.ProviderGuid == D3D9Provider && id == D3D9PresentStart)
            api = "D3D9";
        else if (e.ProviderGuid == DxgKrnlProvider && id == DxgKrnlPresentHistory)
            api = "WDDM/Vulkan";

        if (api == null || e.ProcessID <= 4) return;

        double t = e.TimeStampRelativeMSec;
        lock (_lock)
        {
            if (!_presents.TryGetValue(e.ProcessID, out var q))
                _presents[e.ProcessID] = q = new Queue<double>();

            // Evita contagem dupla se o mesmo processo já emite DXGI e DxgKrnl simultaneamente
            if (api == "WDDM/Vulkan" && _processApi.TryGetValue(e.ProcessID, out var existing) && existing == "DXGI/DX12")
                return;

            q.Enqueue(t);
            while (q.Count > 0 && q.Peek() < t - HistoryMs)
                q.Dequeue();

            _lastSeen[e.ProcessID] = Stopwatch.GetTimestamp();
            _processApi[e.ProcessID] = api;
        }
    }

    public void Dispose() => Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
}
