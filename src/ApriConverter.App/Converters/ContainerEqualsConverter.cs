using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the output-format segmented control bound to OutputSettingsViewModel.Container.</summary>
public sealed class ContainerEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not ContainerFormat container || parameter is not string paramText) return false;
        return Enum.TryParse<ContainerFormat>(paramText, out var paramValue) && container == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<ContainerFormat>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
