using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Shows the resolution ComboBox only when the selected mode is TargetResolution.</summary>
public sealed class UpscaleModeIsTargetResolutionVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is UpscaleMode.TargetResolution ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
