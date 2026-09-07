using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>An int count of 0, or an empty ICollection, becomes Visible; anything else Collapsed.
/// Used for empty-state placeholders (e.g. the "Drag &amp; drop media here" dropzone).</summary>
public sealed class EmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isEmpty = value switch
        {
            int count => count == 0,
            ICollection collection => collection.Count == 0,
            null => true,
            _ => false
        };
        return isEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
