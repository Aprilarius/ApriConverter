using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the watermark-position segmented control bound to EditViewModel.WatermarkPosition.</summary>
public sealed class WatermarkPositionEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not WatermarkPosition position || parameter is not string paramText) return false;
        return Enum.TryParse<WatermarkPosition>(paramText, out var paramValue) && position == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<WatermarkPosition>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
