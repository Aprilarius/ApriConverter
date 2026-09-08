using System.Globalization;
using System.Windows.Data;

namespace ApriConverter.App.Converters;

/// <summary>Labels a nullable audio-track index for the ComboBox in the Edit screen's Audio
/// section — null means "use the source's default track".</summary>
public sealed class AudioTrackIndexLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int index ? $"Дорожка {index + 1}" : "По умолчанию";

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
