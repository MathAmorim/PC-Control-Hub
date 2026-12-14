using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCControlHub.Controls;

public partial class HsvColorPicker : UserControl
{
    private static readonly string[] QuickPresets =
    {
        "#E38B8B", "#E4BD76", "#82C99B", "#C084FC", "#A8C7FA", "#38BDF8", "#F97316", "#EDF0F4"
    };

    private double _hue; // 0..360
    private double _sat = 1; // 0..1
    private double _val = 1; // 0..1
    private bool _draggingSv;
    private bool _draggingHue;
    private bool _updatingText;

    public event Action<string>? ColorChanged;

    public string SelectedHex { get; private set; } = "#A8C7FA";

    public HsvColorPicker()
    {
        InitializeComponent();
        BuildPresets();
        Loaded += (_, _) => UpdateThumbPositions();
        SizeChanged += (_, _) => UpdateThumbPositions();
    }

    public void SetHex(string hex)
    {
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            RgbToHsv(c.R, c.G, c.B, out _hue, out _sat, out _val);
            ApplyColorFromHsv(notify: false);
        }
        catch { }
    }

    private void BuildPresets()
    {
        PresetsPanel.Children.Clear();
        foreach (string hex in QuickPresets)
        {
            var swatch = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 8, 6),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2B3038")),
                BorderThickness = new Thickness(1),
                ToolTip = hex
            };
            swatch.MouseLeftButtonDown += (_, _) =>
            {
                SetHex(hex);
                ColorChanged?.Invoke(SelectedHex);
            };
            PresetsPanel.Children.Add(swatch);
        }
    }

    private void OnSvMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = true;
        SvArea.CaptureMouse();
        UpdateSvFromPoint(e.GetPosition(SvArea));
    }

    private void OnSvMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingSv)
            UpdateSvFromPoint(e.GetPosition(SvArea));
    }

    private void OnSvMouseUp(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = false;
        SvArea.ReleaseMouseCapture();
    }

    private void UpdateSvFromPoint(Point pt)
    {
        if (SvArea.ActualWidth <= 0 || SvArea.ActualHeight <= 0) return;
        _sat = Math.Clamp(pt.X / SvArea.ActualWidth, 0, 1);
        _val = Math.Clamp(1.0 - (pt.Y / SvArea.ActualHeight), 0, 1);
        ApplyColorFromHsv(notify: true);
    }

    private void OnHueMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingHue = true;
        HueBar.CaptureMouse();
        UpdateHueFromPoint(e.GetPosition(HueBar));
    }

    private void OnHueMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingHue)
            UpdateHueFromPoint(e.GetPosition(HueBar));
    }

    private void OnHueMouseUp(object sender, MouseButtonEventArgs e)
    {
        _draggingHue = false;
        HueBar.ReleaseMouseCapture();
    }

    private void UpdateHueFromPoint(Point pt)
    {
        if (HueBar.ActualWidth <= 0) return;
        _hue = Math.Clamp(pt.X / HueBar.ActualWidth, 0, 1) * 360.0;
        ApplyColorFromHsv(notify: true);
    }

    private void OnHexTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText) return;
        string raw = HexInput.Text.Trim();
        if (!raw.StartsWith('#')) raw = "#" + raw;
        if (raw.Length != 7) return;

        try
        {
            var c = (Color)ColorConverter.ConvertFromString(raw);
            RgbToHsv(c.R, c.G, c.B, out _hue, out _sat, out _val);
            SelectedHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            HueBaseRect.Fill = new SolidColorBrush(HsvToRgb(_hue, 1, 1));
            PreviewSwatch.Background = new SolidColorBrush(c);
            UpdateThumbPositions();
            ColorChanged?.Invoke(SelectedHex);
        }
        catch { }
    }

    private void ApplyColorFromHsv(bool notify)
    {
        var pureHue = HsvToRgb(_hue, 1, 1);
        var finalColor = HsvToRgb(_hue, _sat, _val);
        SelectedHex = $"#{finalColor.R:X2}{finalColor.G:X2}{finalColor.B:X2}";

        HueBaseRect.Fill = new SolidColorBrush(pureHue);
        PreviewSwatch.Background = new SolidColorBrush(finalColor);

        _updatingText = true;
        HexInput.Text = SelectedHex;
        _updatingText = false;

        UpdateThumbPositions();
        if (notify)
            ColorChanged?.Invoke(SelectedHex);
    }

    private void UpdateThumbPositions()
    {
        if (SvArea.ActualWidth > 0 && SvArea.ActualHeight > 0)
        {
            Canvas.SetLeft(SvThumb, (_sat * SvArea.ActualWidth) - 7);
            Canvas.SetTop(SvThumb, ((1.0 - _val) * SvArea.ActualHeight) - 7);
        }

        if (HueBar.ActualWidth > 0)
        {
            Canvas.SetLeft(HueThumb, ((_hue / 360.0) * HueBar.ActualWidth) - 4);
        }
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        h = (h % 360 + 360) % 360;
        double c = v * s;
        double x = c * (1 - Math.Abs(((h / 60.0) % 2) - 1));
        double m = v - c;

        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return Color.FromRgb(
            (byte)Math.Round((r1 + m) * 255),
            (byte)Math.Round((g1 + m) * 255),
            (byte)Math.Round((b1 + m) * 255));
    }

    private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        double rd = r / 255.0;
        double gd = g / 255.0;
        double bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double delta = max - min;

        h = 0;
        if (delta > 0.0001)
        {
            if (max == rd) h = 60 * (((gd - bd) / delta) % 6);
            else if (max == gd) h = 60 * (((bd - rd) / delta) + 2);
            else h = 60 * (((rd - gd) / delta) + 4);
            if (h < 0) h += 360;
        }

        s = max <= 0.0001 ? 0 : delta / max;
        v = max;
    }
}
