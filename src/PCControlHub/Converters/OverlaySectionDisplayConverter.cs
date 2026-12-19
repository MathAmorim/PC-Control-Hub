using System.Globalization;
using System.Windows.Data;
using PCControlHub.Models;

namespace PCControlHub.Converters;

public sealed class OverlaySectionDisplayConverter : IValueConverter
{
    public static string FormatSectionName(OverlaySectionId id) => id switch
    {
        OverlaySectionId.Fps => "FPS",
        OverlaySectionId.Cpu => "CPU",
        OverlaySectionId.Gpu => "GPU",
        OverlaySectionId.Ram => "RAM",
        _ => id.ToString().ToUpperInvariant()
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is OverlaySectionId id)
            return FormatSectionName(id);
        return value?.ToString()?.ToUpperInvariant() ?? string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
