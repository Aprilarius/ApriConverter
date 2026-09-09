using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the Low/Medium/High/Original quality-level segmented control. Returns false
/// for every segment when the bound value is Custom — by design, none of the four buttons show
/// as checked in that state (Custom is reached, never picked).</summary>
public sealed class QualityLevelEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not QualityLevel level || parameter is not string paramText) return false;
        return Enum.TryParse<QualityLevel>(paramText, out var paramValue) && level == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<QualityLevel>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
