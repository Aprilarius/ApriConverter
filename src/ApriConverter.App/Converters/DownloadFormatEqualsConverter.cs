using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the Video/Audio-only segmented control on the Download screen — same pattern
/// as QualityLevelEqualsConverter for the Compress quality-level segments.</summary>
public sealed class DownloadFormatEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DownloadFormat format || parameter is not string paramText) return false;
        return Enum.TryParse<DownloadFormat>(paramText, out var paramValue) && format == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<DownloadFormat>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
