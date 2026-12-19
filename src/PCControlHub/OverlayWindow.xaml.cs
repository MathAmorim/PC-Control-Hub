using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using PCControlHub.Models;
using PCControlHub.Services;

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
    private static readonly Brush Ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EDF0F4"));
    private static readonly Brush DividerBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#66A2AAB7"));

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

    public static Thickness ComputeBackgroundPadding(double backgroundOpacity)
        => new(1);

    public static double ClampOverallOpacity(double overallOpacity)
        => Math.Clamp(overallOpacity <= 0 ? 1.0 : overallOpacity, 0.2, 1.0);

    public static void ApplyBackgroundBoxStyle(Border border, double backgroundOpacity, double overallOpacity = 1.0)
    {
        byte alpha = (byte)Math.Clamp(Math.Round(backgroundOpacity * 255.0), 0, 255);
        border.Padding = ComputeBackgroundPadding(backgroundOpacity);
        border.BorderThickness = new Thickness(1);
        border.CornerRadius = new CornerRadius(3);
        border.Opacity = ClampOverallOpacity(overallOpacity);
        border.Background = alpha == 0
            ? Brushes.Transparent
            : new SolidColorBrush(Color.FromArgb(alpha, 16, 18, 22));
        border.BorderBrush = alpha > 15
            ? new SolidColorBrush(Color.FromArgb(Math.Min((byte)120, alpha), 43, 48, 56))
            : Brushes.Transparent;
    }

    public void Render(IReadOnlyList<OverlaySectionRenderData> sections, OverlaySettings settings, GameWindowBounds? targetBounds = null)
    {
        ApplyBackgroundBoxStyle(RootBorder, settings.BackgroundOpacity, settings.OverallOpacity);

        OverlayHost.Content = BuildVisualContent(sections, settings);
        UpdateLayout();
        PositionWindow(settings, targetBounds);
    }

    public static UIElement BuildVisualContent(IReadOnlyList<OverlaySectionRenderData> sections, OverlaySettings settings)
    {
        double fontSize = Math.Clamp(settings.FontSize, 10, 26);
        var shadow = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 3,
            ShadowDepth = 1,
            Opacity = 0.9
        };

        if (sections.Count == 0)
        {
            return new TextBlock
            {
                Text = "Nenhuma métrica ativada",
                FontFamily = Mono,
                FontSize = fontSize,
                Foreground = Ink,
                Effect = shadow
            };
        }

        if (settings.LayoutMode == OverlayLayoutMode.HorizontalStrip)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                if (i > 0)
                {
                    strip.Children.Add(new TextBlock
                    {
                        Text = " | ",
                        FontFamily = Mono,
                        FontSize = fontSize,
                        Foreground = DividerBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Effect = shadow
                    });
                }

                strip.Children.Add(new TextBlock
                {
                    Text = sec.Header + " ",
                    FontFamily = Mono,
                    FontSize = fontSize,
                    FontWeight = FontWeights.Bold,
                    Foreground = ParseBrush(sec.ColorHex),
                    VerticalAlignment = VerticalAlignment.Center,
                    Effect = shadow
                });

                strip.Children.Add(new TextBlock
                {
                    Text = sec.ValueSummary,
                    FontFamily = Mono,
                    FontSize = fontSize,
                    FontWeight = FontWeights.Medium,
                    Foreground = Ink,
                    VerticalAlignment = VerticalAlignment.Center,
                    Effect = shadow
                });
            }
            return strip;
        }
        else
        {
            var list = new StackPanel { Orientation = Orientation.Vertical };
            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                var row = new DockPanel { Margin = new Thickness(0, i > 0 ? 2 : 0, 0, 0) };
                row.Children.Add(new TextBlock
                {
                    Text = sec.Header,
                    FontFamily = Mono,
                    FontSize = fontSize,
                    FontWeight = FontWeights.Bold,
                    Foreground = ParseBrush(sec.ColorHex),
                    Margin = new Thickness(0, 0, 10, 0),
                    Effect = shadow
                });

                var val = new TextBlock
                {
                    Text = sec.ValueSummary,
                    FontFamily = Mono,
                    FontSize = fontSize,
                    FontWeight = FontWeights.Medium,
                    Foreground = Ink,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Effect = shadow
                };
                DockPanel.SetDock(val, Dock.Right);
                row.Children.Add(val);
                list.Children.Add(row);
            }
            return list;
        }
    }

    private void PositionWindow(OverlaySettings settings, GameWindowBounds? targetBounds)
    {
        Rect anchorRect = SystemParameters.WorkArea;

        if (targetBounds != null && targetBounds.Width > 100 && targetBounds.Height > 100)
        {
            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget != null)
            {
                var matrix = source.CompositionTarget.TransformFromDevice;
                var tl = matrix.Transform(new Point(targetBounds.Left, targetBounds.Top));
                var br = matrix.Transform(new Point(targetBounds.Right, targetBounds.Bottom));
                anchorRect = new Rect(tl, br);
            }
            else
            {
                anchorRect = new Rect(targetBounds.Left, targetBounds.Top, targetBounds.Width, targetBounds.Height);
            }
        }

        double mx = Math.Clamp(settings.MarginX, 0, Math.Max(0, anchorRect.Width - ActualWidth));
        double my = Math.Clamp(settings.MarginY, 0, Math.Max(0, anchorRect.Height - ActualHeight));

        Left = settings.CornerIndex is 0 or 2
            ? anchorRect.Left + mx
            : anchorRect.Right - ActualWidth - mx;

        Top = settings.CornerIndex is 0 or 1
            ? anchorRect.Top + my
            : anchorRect.Bottom - ActualHeight - my;
    }

    private static Brush ParseBrush(string hex)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch
        {
            return Ink;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
