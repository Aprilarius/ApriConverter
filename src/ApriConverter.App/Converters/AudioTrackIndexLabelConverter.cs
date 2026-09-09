using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Resources;

namespace ApriConverter.App.Converters;

/// <summary>Labels a nullable audio-track index for the ComboBox in the Edit screen's Audio
/// section — null means "use the source's default track".</summary>
public sealed class AudioTrackIndexLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int index ? string.Format(culture, Strings.Edit_AudioTrackFormat, index + 1) : Strings.Edit_AudioTrackDefault;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
