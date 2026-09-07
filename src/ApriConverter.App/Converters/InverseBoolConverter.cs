using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Backs an "Off" segmented-control option bound to the negation of a bool property.</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is false;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? false : Binding.DoNothing;
}
