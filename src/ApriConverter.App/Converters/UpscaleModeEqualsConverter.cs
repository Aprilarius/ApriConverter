using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the Multiplier/Target-resolution segmented control on the Upscale screen —
/// same pattern as DownloadFormatEqualsConverter.</summary>
public sealed class UpscaleModeEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not UpscaleMode mode || parameter is not string paramText) return false;
        return Enum.TryParse<UpscaleMode>(paramText, out var paramValue) && mode == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<UpscaleMode>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
