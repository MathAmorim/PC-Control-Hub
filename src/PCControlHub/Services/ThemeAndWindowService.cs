using System.Windows;
using System.Windows.Media;

namespace PCControlHub.Services;

public enum AppThemeMode
{
    Dark = 0,
    Light = 1
}

public sealed record ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

public sealed class WindowPlacementData
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 820;
    public bool IsMaximized { get; set; }
}

/// <summary>
/// Valida posição/tamanho da janela entre múltiplos monitores e gerencia alternância de tema (Escuro/Claro).
/// </summary>
public static class ThemeAndWindowService
{
    public const double MinWindowWidth = 960;
    public const double MinWindowHeight = 640;

    public static WindowPlacementData EnsureVisibleOnScreens(
        WindowPlacementData? saved,
        IReadOnlyList<ScreenRect> screens)
    {
        var primary = screens.Count > 0 ? screens[0] : new ScreenRect(0, 0, 1920, 1080);
        if (saved == null)
        {
            return CenterOnScreen(primary, 1280, 820, false);
        }

        double width = double.IsNaN(saved.Width) || saved.Width < MinWindowWidth
            ? Math.Min(1280, primary.Width)
            : Math.Min(saved.Width, primary.Width);
        double height = double.IsNaN(saved.Height) || saved.Height < MinWindowHeight
            ? Math.Min(820, primary.Height)
            : Math.Min(saved.Height, primary.Height);

        if (!saved.Left.HasValue || !saved.Top.HasValue || double.IsNaN(saved.Left.Value) || double.IsNaN(saved.Top.Value))
            return CenterOnScreen(primary, width, height, saved.IsMaximized);

        // Verifica se pelo menos a barra de título (faixa superior de 80x40px) está dentro de algum monitor conectado
        double probeLeft = saved.Left.Value + 40;
        double probeTop = saved.Top.Value + 20;
        bool visibleOnAnyScreen = screens.Any(s =>
            probeLeft >= s.Left && probeLeft <= s.Right - 40 &&
            probeTop >= s.Top && probeTop <= s.Bottom - 40);

        if (!visibleOnAnyScreen)
            return CenterOnScreen(primary, width, height, saved.IsMaximized);

        return new WindowPlacementData
        {
            Left = saved.Left,
            Top = saved.Top,
            Width = width,
            Height = height,
            IsMaximized = saved.IsMaximized
        };
    }

    private static WindowPlacementData CenterOnScreen(ScreenRect screen, double width, double height, bool maximized)
    {
        double w = Math.Min(width, screen.Width);
        double h = Math.Min(height, screen.Height);
        return new WindowPlacementData
        {
            Left = screen.Left + Math.Max(0, (screen.Width - w) / 2.0),
            Top = screen.Top + Math.Max(0, (screen.Height - h) / 2.0),
            Width = w,
            Height = h,
            IsMaximized = maximized
        };
    }

    public static void ApplyTheme(AppThemeMode mode)
    {
        var app = Application.Current;
        if (app == null) return;

        bool light = mode == AppThemeMode.Light;
        SetBrush(app.Resources, "BaseBgBrush", light ? "#F3F5F8" : "#101216");
        SetBrush(app.Resources, "SidebarBgBrush", light ? "#E9EDF2" : "#13161A");
        SetBrush(app.Resources, "PanelBgBrush", light ? "#FFFFFF" : "#181B20");
        SetBrush(app.Resources, "RaisedBgBrush", light ? "#EEF1F6" : "#20242B");
        SetBrush(app.Resources, "LineBrush", light ? "#D0D7E2" : "#2B3038");
        SetBrush(app.Resources, "InkBrush", light ? "#111827" : "#EDF0F4");
        SetBrush(app.Resources, "MutedBrush", light ? "#4B5563" : "#A2AAB7");
        SetBrush(app.Resources, "AccentBrush", light ? "#1D4ED8" : "#A8C7FA");
        SetBrush(app.Resources, "AccentHoverBrush", light ? "#1E40AF" : "#BFDBFE");
        SetBrush(app.Resources, "SuccessBrush", light ? "#15803D" : "#82C99B");
        SetBrush(app.Resources, "WarningBrush", light ? "#B45309" : "#E4BD76");
        SetBrush(app.Resources, "DangerBrush", light ? "#B91C1C" : "#E38B8B");
        SetBrush(app.Resources, "AccentSoftBrush", light ? "#181D4ED8" : "#14A8C7FA");
        SetBrush(app.Resources, "AccentBorderBrush", light ? "#551D4ED8" : "#55A8C7FA");
        SetBrush(app.Resources, "SuccessSoftBrush", light ? "#1415803D" : "#1082C99B");
        SetBrush(app.Resources, "SuccessBorderBrush", light ? "#4015803D" : "#3382C99B");
        SetBrush(app.Resources, "WarningSoftBrush", light ? "#14B45309" : "#10E4BD76");
        SetBrush(app.Resources, "WarningBorderBrush", light ? "#40B45309" : "#40E4BD76");
        SetBrush(app.Resources, "DangerSoftBrush", light ? "#14B91C1C" : "#10E38B8B");
        SetBrush(app.Resources, "DangerBorderBrush", light ? "#40B91C1C" : "#40E38B8B");
    }

    private static void SetBrush(ResourceDictionary resources, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
            brush.Color = color;
        else
            resources[key] = new SolidColorBrush(color);
    }
}
