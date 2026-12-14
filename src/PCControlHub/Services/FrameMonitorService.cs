using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace PCControlHub.Services;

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
    GameWindowBounds? WindowBounds = null);

/// <summary>
/// Monitora FPS, frametime, 1% low e Mín/Máx via eventos ETW (DXGI / D3D9) sem injeção de DLL.
/// </summary>
public sealed class FrameMonitorService : IDisposable
{
    private const string SessionName = "PCControlHub-Frames";
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int DxgiPresentStart = 42;
    private const int D3D9PresentStart = 1;
    private const double HistoryMs = 5_000;

    private TraceEventSession? _session;
    private Thread? _thread;
    private readonly object _lock = new();
    private readonly Dictionary<int, Queue<double>> _presents = new();
    private readonly Dictionary<int, long> _lastSeen = new();
    private readonly Dictionary<int, (double Min, double Max)> _sessionMinMax = new();

    public bool IsRunning => _thread?.IsAlive == true;
    public string? LastError { get; private set; }

    public void Start()
    {
        if (IsRunning) return;

        try
        {
            _session = new TraceEventSession(SessionName, TraceEventSessionOptions.Create) { StopOnDispose = true };
            _session.EnableProvider(DxgiProvider, TraceEventLevel.Informational, ulong.MaxValue, null);
            _session.EnableProvider(D3D9Provider, TraceEventLevel.Informational, ulong.MaxValue, null);
            _session.Source.AllEvents += OnEvent;

            _thread = new Thread(() =>
            {
                try { _session.Source.Process(); }
                catch (Exception ex) { LastError = ex.Message; }
            })
            {
                IsBackground = true,
                Name = "PCControlHub-ETW"
            };
            _thread.Start();
            LastError = null;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _session?.Dispose();
            _session = null;
        }
    }

    public void Stop()
    {
        try { _session?.Dispose(); }
        catch { }
        _session = null;
        _thread = null;
    }

    public void ResetSessionPeaks()
    {
        lock (_lock)
        {
            _sessionMinMax.Clear();
        }
    }

    public FrameMetricsSnapshot? GetForegroundStats()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;

        _ = GetWindowThreadProcessId(hwnd, out uint rawPid);
        int pid = (int)rawPid;
        if (pid <= 0 || pid == Environment.ProcessId)
            return null;

        double[] ts;
        lock (_lock)
        {
            if (!_presents.TryGetValue(pid, out var q) || q.Count < 3)
                return null;
            if (!_lastSeen.TryGetValue(pid, out long seen) || Stopwatch.GetElapsedTime(seen).TotalSeconds > 2.0)
                return null;
            ts = q.ToArray();
        }

        var snapshot = ComputeFrameStats(pid, ts);
        if (snapshot == null) return null;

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

        lock (_lock)
        {
            if (_sessionMinMax.TryGetValue(pid, out var mm))
            {
                double min = Math.Min(mm.Min, snapshot.Fps);
                double max = Math.Max(mm.Max, snapshot.Fps);
                _sessionMinMax[pid] = (min, max);
                return snapshot with { MinFps = min, MaxFps = max, WindowBounds = bounds };
            }
            else
            {
                _sessionMinMax[pid] = (snapshot.Fps, snapshot.Fps);
                return snapshot with { WindowBounds = bounds };
            }
        }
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

    private void OnEvent(TraceEvent e)
    {
        int id = (int)e.ID;
        bool isPresent = (e.ProviderGuid == DxgiProvider && id == DxgiPresentStart)
                         || (e.ProviderGuid == D3D9Provider && id == D3D9PresentStart);
        if (!isPresent) return;

        double t = e.TimeStampRelativeMSec;
        lock (_lock)
        {
            if (!_presents.TryGetValue(e.ProcessID, out var q))
                _presents[e.ProcessID] = q = new Queue<double>();

            q.Enqueue(t);
            while (q.Count > 0 && q.Peek() < t - HistoryMs)
                q.Dequeue();

            _lastSeen[e.ProcessID] = Stopwatch.GetTimestamp();
        }
    }

    private static int GetForegroundProcessId()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return 0;
        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        return (int)pid;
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
