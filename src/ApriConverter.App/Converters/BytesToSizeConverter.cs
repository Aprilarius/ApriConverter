using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>A byte count (long) to a human-readable "842 MB" / "1.2 GB" string.</summary>
public sealed class BytesToSizeConverter : IValueConverter
{
    private const double Mb = 1024.0 * 1024.0;
    private const double Gb = Mb * 1024.0;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes) return string.Empty;
        return bytes >= Gb
            ? $"{(bytes / Gb).ToString("F1", CultureInfo.InvariantCulture)} GB"
            : $"{(bytes / Mb).ToString("F0", CultureInfo.InvariantCulture)} MB";
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
