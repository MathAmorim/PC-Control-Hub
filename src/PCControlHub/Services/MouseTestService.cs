using System.Diagnostics;

namespace PCControlHub.Services;

public sealed class MouseTestService
{
    private long _lastMoveTicks;
    private long _lastClickTicks;
    private readonly Queue<double> _recentHz = new();

    public int CurrentPollingHz { get; private set; }
    public int PeakPollingHz { get; private set; }
    public int TotalClicks { get; private set; }
    public int DoubleClickFaults { get; private set; }
    public double LastClickDeltaMs { get; private set; }

    public void RecordMove()
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastMoveTicks > 0)
        {
            double dt = (double)(now - _lastMoveTicks) / Stopwatch.Frequency;
            if (dt > 0.00005 && dt < 0.25)
            {
                double hz = 1.0 / dt;
                _recentHz.Enqueue(hz);
                while (_recentHz.Count > 20)
                    _recentHz.Dequeue();

                CurrentPollingHz = (int)Math.Round(_recentHz.Average());
                if (CurrentPollingHz > PeakPollingHz)
                    PeakPollingHz = CurrentPollingHz;
            }
        }

        _lastMoveTicks = now;
    }

    public void RecordClick()
    {
        long now = Stopwatch.GetTimestamp();
        TotalClicks++;

        if (_lastClickTicks > 0)
        {
            double deltaMs = (double)(now - _lastClickTicks) * 1000.0 / Stopwatch.Frequency;
            LastClickDeltaMs = Math.Round(deltaMs, 1);
            if (deltaMs < 80.0)
                DoubleClickFaults++;
        }

        _lastClickTicks = now;
    }

    public void Reset()
    {
        _lastMoveTicks = 0;
        _lastClickTicks = 0;
        _recentHz.Clear();
        CurrentPollingHz = 0;
        PeakPollingHz = 0;
        TotalClicks = 0;
        DoubleClickFaults = 0;
        LastClickDeltaMs = 0;
    }
}
