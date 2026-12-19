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

    public static AppThemeMode CurrentTheme { get; private set; } = AppThemeMode.Dark;

    public static event Action<AppThemeMode>? ThemeChanged;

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

    public static IReadOnlyDictionary<string, string> GetPalette(AppThemeMode mode)
    {
        bool light = mode == AppThemeMode.Light;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BaseBgBrush"] = light ? "#F3F5F8" : "#101216",
            ["SidebarBgBrush"] = light ? "#E9EDF2" : "#13161A",
            ["PanelBgBrush"] = light ? "#FFFFFF" : "#181B20",
            ["RaisedBgBrush"] = light ? "#EEF2F7" : "#20242B",
            ["LineBrush"] = light ? "#CBD5E1" : "#2B3038",
            ["InkBrush"] = light ? "#0F172A" : "#EDF0F4",
            ["MutedBrush"] = light ? "#475569" : "#A2AAB7",
            ["AccentBrush"] = light ? "#1D4ED8" : "#A8C7FA",
            ["AccentHoverBrush"] = light ? "#1E40AF" : "#BFDBFE",
            ["OnAccentBrush"] = light ? "#FFFFFF" : "#101216",
            ["SuccessBrush"] = light ? "#15803D" : "#82C99B",
            ["WarningBrush"] = light ? "#B45309" : "#E4BD76",
            ["DangerBrush"] = light ? "#B91C1C" : "#E38B8B",
            ["AccentSoftBrush"] = light ? "#181D4ED8" : "#14A8C7FA",
            ["AccentBorderBrush"] = light ? "#551D4ED8" : "#55A8C7FA",
            ["SuccessSoftBrush"] = light ? "#1615803D" : "#1082C99B",
            ["SuccessBorderBrush"] = light ? "#4415803D" : "#3382C99B",
            ["WarningSoftBrush"] = light ? "#18B45309" : "#10E4BD76",
            ["WarningBorderBrush"] = light ? "#48B45309" : "#40E4BD76",
            ["DangerSoftBrush"] = light ? "#16B91C1C" : "#10E38B8B",
            ["DangerBorderBrush"] = light ? "#48B91C1C" : "#40E38B8B",
            ["ToastInfoBgBrush"] = light ? "#F0F6FF" : "#EE182230",
            ["ToastErrorBgBrush"] = light ? "#FEF2F2" : "#EE2A181B",
            ["ModalBackdropBrush"] = light ? "#800F172A" : "#BF000000",
            ["MouseArenaBackdropBrush"] = light ? "#CC0F172A" : "#D90B0D10",
            ["SparklineFillBrush"] = light ? "#1E1D4ED8" : "#18A8C7FA"
        };
    }

    public static void ApplyTheme(AppThemeMode mode)
    {
        CurrentTheme = mode;
        var app = Application.Current;
        if (app != null)
        {
            foreach (var pair in GetPalette(mode))
                SetBrush(app.Resources, pair.Key, pair.Value);
        }

        ThemeChanged?.Invoke(mode);
    }

    private static void SetBrush(ResourceDictionary resources, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        if (brush.CanFreeze)
            brush.Freeze();
        resources[key] = brush;
    }
}
