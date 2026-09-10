using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

public sealed class UpscaleMultiplierEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not UpscaleMultiplier multiplier || parameter is not string paramText) return false;
        return Enum.TryParse<UpscaleMultiplier>(paramText, out var paramValue) && multiplier == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<UpscaleMultiplier>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
