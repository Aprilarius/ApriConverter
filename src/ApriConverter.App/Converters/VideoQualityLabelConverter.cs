using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Resources;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Maps VideoQuality to its localized combo-box label — same reasoning as
/// AudioTrackIndexLabelConverter: Core stays free of Strings, so the App layer is the only
/// place display text for a Core enum is allowed to exist.</summary>
public sealed class VideoQualityLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            VideoQuality.Best => Strings.Download_QualityBest,
            VideoQuality.P2160 => Strings.Download_Quality2160,
            VideoQuality.P1440 => Strings.Download_Quality1440,
            VideoQuality.P1080 => Strings.Download_Quality1080,
            VideoQuality.P720 => Strings.Download_Quality720,
            VideoQuality.P480 => Strings.Download_Quality480,
            VideoQuality.P360 => Strings.Download_Quality360,
            _ => value?.ToString() ?? string.Empty
        };

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
