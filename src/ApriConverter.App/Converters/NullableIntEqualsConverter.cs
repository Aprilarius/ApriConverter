using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Like IntEqualsConverter, but for int? properties where the parameter "0" means
/// null ("Auto" / unlimited) rather than the literal integer zero.</summary>
public sealed class NullableIntEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (parameter is not string paramText || !int.TryParse(paramText, out var paramValue)) return false;
        var current = value as int?;
        return paramValue == 0 ? current is null : current == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter is not string paramText || !int.TryParse(paramText, out var paramValue))
            return Binding.DoNothing;
        return paramValue == 0 ? (int?)null : paramValue;
    }
}
