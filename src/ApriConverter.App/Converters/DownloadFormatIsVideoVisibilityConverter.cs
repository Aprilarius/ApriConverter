using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Shows the resolution picker only when the selected download format is Video —
/// picking a resolution makes no sense for the audio-only (MP3) path.</summary>
public sealed class DownloadFormatIsVideoVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is DownloadFormat.Video ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
