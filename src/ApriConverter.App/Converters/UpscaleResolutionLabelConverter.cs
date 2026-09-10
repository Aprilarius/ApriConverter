using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Resources;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Maps UpscaleResolution to its localized combo-box label — same reasoning as
/// VideoQualityLabelConverter: Core stays free of Strings.</summary>
public sealed class UpscaleResolutionLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            UpscaleResolution.P2160 => Strings.Upscale_Resolution2160,
            UpscaleResolution.P1440 => Strings.Upscale_Resolution1440,
            UpscaleResolution.P1080 => Strings.Upscale_Resolution1080,
            UpscaleResolution.P720 => Strings.Upscale_Resolution720,
            _ => value?.ToString() ?? string.Empty
        };

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
