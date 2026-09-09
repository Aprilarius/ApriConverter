using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Utilities;

namespace ApriConverter.App.Converters;

/// <summary>A byte count (long) to a human-readable "842 MB" / "1.2 GB" / "340 KB" string.</summary>
public sealed class BytesToSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long bytes ? FileSizeFormatter.Format(bytes) : string.Empty;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
