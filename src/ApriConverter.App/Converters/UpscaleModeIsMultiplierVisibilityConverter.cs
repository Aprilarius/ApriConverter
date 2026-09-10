using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Shows the ×2/×4 segmented control only when the selected mode is Multiplier — the
/// exact inverse of UpscaleModeIsTargetResolutionVisibilityConverter, kept as its own converter
/// (rather than an InverseBoolToVisibilityConverter chain) for the same reason
/// DownloadFormatIsVideoVisibilityConverter is its own type instead of being derived from a
/// generic inverse: one direct enum-to-Visibility check per screen state, no intermediate bool.</summary>
public sealed class UpscaleModeIsMultiplierVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is UpscaleMode.Multiplier ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
