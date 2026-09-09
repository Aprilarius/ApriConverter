using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Resources;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Maps a JobStatus enum value to its localized display label. Binding {Binding Status}
/// directly (no converter) rendered the raw enum member name — always in English, regardless of
/// the selected UI language — since WPF's default enum-to-string fallback is just ToString().</summary>
public sealed class JobStatusLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            JobStatus.Queued => Strings.JobStatus_Queued,
            JobStatus.Running => Strings.JobStatus_Running,
            JobStatus.Paused => Strings.JobStatus_Paused,
            JobStatus.Completed => Strings.JobStatus_Completed,
            JobStatus.Failed => Strings.JobStatus_Failed,
            JobStatus.Cancelled => Strings.JobStatus_Cancelled,
            _ => value?.ToString() ?? string.Empty
        };

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
