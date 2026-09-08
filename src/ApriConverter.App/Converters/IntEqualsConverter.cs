using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Backs a segmented-control RadioButton bound to an int property: checked when the
/// property equals the RadioButton's ConverterParameter (parsed as int); checking it writes
/// that parameter back.</summary>
public sealed class IntEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not int intValue || parameter is not string paramText) return false;
        return int.TryParse(paramText, out var paramValue) && intValue == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && int.TryParse(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
