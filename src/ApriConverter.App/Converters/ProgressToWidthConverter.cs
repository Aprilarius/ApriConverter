using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

public sealed class ProgressToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 3) return 0.0;
        if (values[0] is not double value || values[1] is not double maximum || values[2] is not double totalWidth)
            return 0.0;
        if (maximum <= 0) return 0.0;
        return totalWidth * Math.Clamp(value / maximum, 0, 1);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
