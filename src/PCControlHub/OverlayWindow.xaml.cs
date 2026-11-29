using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace PCControlHub;

public enum OverlayCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public partial class OverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, monospace");
    private static readonly Brush Accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A8C7FA"));
    private static readonly Brush Success = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#82C99B"));
    private static readonly Brush Ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EDF0F4"));

    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    public void UpdateMetrics(IReadOnlyList<(string Label, string Value, bool Highlight)> rows, OverlayCorner corner)
    {
        MetricsPanel.Children.Clear();

        foreach (var (label, value, highlight) in rows)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), MinWidth = 148 };
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = Mono,
                FontSize = 12,
                Foreground = Ink,
                Margin = new Thickness(0, 0, 14, 0)
            });

            var valText = new TextBlock
            {
                Text = value,
                FontFamily = Mono,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = highlight ? Success : Accent,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(valText, Dock.Right);
            row.Children.Add(valText);
            MetricsPanel.Children.Add(row);
        }

        UpdateLayout();
        PositionAtCorner(corner);
    }

    private void PositionAtCorner(OverlayCorner corner)
    {
        var workArea = SystemParameters.WorkArea;
        const double margin = 18;

        Left = corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft
            ? workArea.Left + margin
            : workArea.Right - ActualWidth - margin;

        Top = corner is OverlayCorner.TopLeft or OverlayCorner.TopRight
            ? workArea.Top + margin
            : workArea.Bottom - ActualHeight - margin;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
