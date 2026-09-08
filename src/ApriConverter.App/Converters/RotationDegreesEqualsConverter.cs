using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the rotation segmented control bound to EditViewModel.Rotation.</summary>
public sealed class RotationDegreesEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not RotationDegrees rotation || parameter is not string paramText) return false;
        return Enum.TryParse<RotationDegrees>(paramText, out var paramValue) && rotation == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<RotationDegrees>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
