using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCControlHub.Controls;

public sealed class MonitorTestCanvas : Canvas
{
    public static readonly DependencyProperty IsRunningProperty = DependencyProperty.Register(
        nameof(IsRunning),
        typeof(bool),
        typeof(MonitorTestCanvas),
        new PropertyMetadata(false, OnIsRunningChanged));

    public static readonly DependencyProperty MeasuredHzProperty = DependencyProperty.Register(
        nameof(MeasuredHz),
        typeof(double),
        typeof(MonitorTestCanvas),
        new PropertyMetadata(0.0));

    public static readonly DependencyProperty FrameTimeMsProperty = DependencyProperty.Register(
        nameof(FrameTimeMs),
        typeof(double),
        typeof(MonitorTestCanvas),
        new PropertyMetadata(0.0));

    public bool IsRunning
    {
        get => (bool)GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    public double MeasuredHz
    {
        get => (double)GetValue(MeasuredHzProperty);
        set => SetValue(MeasuredHzProperty, value);
    }

    public double FrameTimeMs
    {
        get => (double)GetValue(FrameTimeMsProperty);
        set => SetValue(FrameTimeMsProperty, value);
    }

    private readonly Stopwatch _clock = new();
    private readonly Rectangle _nativeBlock;
    private readonly Rectangle _sixtyHzBlock;
    private long _lastTicks;
    private int _frameCounter;
    private double _elapsedForHz;
    private double _lastSixtySnap;

    public MonitorTestCanvas()
    {
        ClipToBounds = true;
        Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#101216"));

        var accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A8C7FA"));
        var muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A2AAB7"));

        _nativeBlock = new Rectangle { Width = 44, Height = 26, RadiusX = 4, RadiusY = 4, Fill = accent };
        _sixtyHzBlock = new Rectangle { Width = 44, Height = 26, RadiusX = 4, RadiusY = 4, Fill = muted };

        Children.Add(_nativeBlock);
        Children.Add(_sixtyHzBlock);

        SetTop(_nativeBlock, 22);
        SetTop(_sixtyHzBlock, 74);
        Unloaded += (_, _) => Stop();
    }

    private static void OnIsRunningChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (MonitorTestCanvas)d;
        if ((bool)e.NewValue) canvas.Start();
        else canvas.Stop();
    }

    private void Start()
    {
        _clock.Restart();
        _lastTicks = _clock.ElapsedTicks;
        _frameCounter = 0;
        _elapsedForHz = 0;
        CompositionTarget.Rendering -= OnRenderFrame;
        CompositionTarget.Rendering += OnRenderFrame;
    }

    private void Stop()
    {
        CompositionTarget.Rendering -= OnRenderFrame;
        _clock.Stop();
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        double w = ActualWidth;
        if (w <= 60) return;

        long now = _clock.ElapsedTicks;
        double dt = (double)(now - _lastTicks) / Stopwatch.Frequency;
        _lastTicks = now;

        if (dt <= 0 || dt > 0.5) return;

        _frameCounter++;
        _elapsedForHz += dt;
        if (_elapsedForHz >= 0.5)
        {
            double hz = _frameCounter / _elapsedForHz;
            MeasuredHz = Math.Round(hz, 1);
            FrameTimeMs = Math.Round(1000.0 / hz, 2);
            _frameCounter = 0;
            _elapsedForHz = 0;
        }

        double totalSec = _clock.Elapsed.TotalSeconds;
        double trackWidth = w - 44;

        // Faixa superior: taxa nativa sincronizada ao VSync
        double nativeX = (totalSec * 360.0) % trackWidth;
        SetLeft(_nativeBlock, nativeX);

        // Faixa inferior: cadência de 60 Hz para comparação visual de ghosting
        double snappedSec = Math.Floor(totalSec * 60.0) / 60.0;
        if (Math.Abs(snappedSec - _lastSixtySnap) > 0.0001)
        {
            _lastSixtySnap = snappedSec;
            double sixtyX = (snappedSec * 360.0) % trackWidth;
            SetLeft(_sixtyHzBlock, sixtyX);
        }
    }
}
