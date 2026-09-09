using System.Globalization;
using System.Windows.Data;
using ApriConverter.App.Resources;

namespace ApriConverter.App.Converters;

/// <summary>Formats a benchmark's realtime-speed multiplier as a localized label
/// ("3.2x realtime" / "3.2x в реальном времени") — BenchmarkResult lives in
/// ApriConverter.Core, which can't reference the App project's Strings resources.</summary>
public sealed class RealtimeMultiplierLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double multiplier ? string.Format(culture, Strings.Benchmark_RealtimeFormat, multiplier) : string.Empty;

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
