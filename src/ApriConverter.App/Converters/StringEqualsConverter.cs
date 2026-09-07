using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Backs a segmented-control RadioButton bound to a string property: checked when the
/// property equals the RadioButton's ConverterParameter; checking it writes that parameter back.</summary>
public sealed class StringEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value as string, parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter! : Binding.DoNothing;
}
