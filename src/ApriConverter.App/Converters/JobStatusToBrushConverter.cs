using System.Globalization;
using System.Windows;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

public sealed class JobStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var resourceKey = value switch
        {
            JobStatus.Completed => "PrimaryBrush",
            JobStatus.Failed => "ErrorBrush",
            JobStatus.Cancelled => "OnSurfaceVariantBrush",
            JobStatus.Running => "SecondaryBrush",
            JobStatus.Paused => "TertiaryBrush",
            _ => "SurfaceVariantBrush"
        };
        return Application.Current.FindResource(resourceKey);
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
