using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCControlHub.Controls;

public sealed class SparklineChart : Canvas
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(IEnumerable),
        typeof(SparklineChart),
        new PropertyMetadata(null, OnValuesChanged));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush),
        typeof(Brush),
        typeof(SparklineChart),
        new PropertyMetadata(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A8C7FA")), OnVisualPropertyChanged));

    public IEnumerable? Values
    {
        get => (IEnumerable?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush StrokeBrush
    {
        get => (Brush)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public SparklineChart()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => Redraw();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (SparklineChart)d;
        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= chart.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += chart.OnCollectionChanged;

        chart.Redraw();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((SparklineChart)d).Redraw();

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        Children.Clear();

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 2 || h <= 2) return;

        var gridBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2B3038"));
        foreach (double ratio in new[] { 0.3, 0.6, 0.9 })
        {
            Children.Add(new Line
            {
                X1 = 0,
                X2 = w,
                Y1 = h * ratio,
                Y2 = h * ratio,
                Stroke = gridBrush,
                StrokeThickness = 0.6
            });
        }

        if (Values == null) return;

        var pts = new List<double>();
        foreach (var item in Values)
        {
            if (item is double dv) pts.Add(Math.Clamp(dv, 0, 100));
            else if (item is int iv) pts.Add(Math.Clamp(iv, 0, 100));
        }

        if (pts.Count < 2) return;

        var polyPoints = new PointCollection(pts.Count);
        var fillPoints = new PointCollection(pts.Count + 2) { new Point(0, h) };

        double stepX = w / (pts.Count - 1);
        double usableH = h * 0.9;

        for (int i = 0; i < pts.Count; i++)
        {
            double x = i * stepX;
            double y = h - (pts[i] / 100.0 * usableH);
            var pt = new Point(x, y);
            polyPoints.Add(pt);
            fillPoints.Add(pt);
        }

        fillPoints.Add(new Point(w, h));

        var fillBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0CA8C7FA"));
        Children.Add(new Polygon
        {
            Points = fillPoints,
            Fill = fillBrush
        });

        Children.Add(new Polyline
        {
            Points = polyPoints,
            Stroke = StrokeBrush,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round
        });
    }
}
