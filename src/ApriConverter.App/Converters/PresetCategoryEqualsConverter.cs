using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the preset-category tab segmented control bound to OutputSettingsViewModel.SelectedPresetCategory.</summary>
public sealed class PresetCategoryEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not PresetCategory category || parameter is not string paramText) return false;
        return Enum.TryParse<PresetCategory>(paramText, out var paramValue) && category == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<PresetCategory>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
