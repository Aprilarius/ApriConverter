using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Mirrors NullToCollapsedConverter but with the polarity flipped: used for the fallback
/// file-icon Path in a queue row, which must be visible exactly when ThumbnailPath is null/empty.</summary>
public sealed class ThumbnailFallbackVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
