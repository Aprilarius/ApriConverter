using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>MultiBinding: values[0] = this card's Preset, values[1] = the currently selected
/// Preset. Returns the accent brush when they're the same preset, transparent otherwise —
/// drives the 2px "selected" border on the output-settings dialog's quality-preset cards.</summary>
public sealed class PresetSelectedBorderConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not Preset card) return Brushes.Transparent;
        var selected = values[1] as Preset;
        return ReferenceEquals(card, selected)
            ? Application.Current.TryFindResource("AccentBrush") ?? Brushes.Transparent
            : Brushes.Transparent;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
