using System.Globalization;
using ApriConverter.App.Converters;
using ApriConverter.App.Resources;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

/// <summary>Guards against {Binding Status} reverting to WPF's default enum-to-string fallback
/// (the raw member name, always in whatever culture-independent form .NET prints an enum in) —
/// the bug this converter exists to fix. Each case must resolve through the resource system,
/// not just happen to print something.</summary>
public class JobStatusLabelConverterTests
{
    private readonly JobStatusLabelConverter _converter = new();

    [Theory]
    [InlineData(JobStatus.Queued)]
    [InlineData(JobStatus.Running)]
    [InlineData(JobStatus.Paused)]
    [InlineData(JobStatus.Completed)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Cancelled)]
    public void Convert_EveryJobStatus_ResolvesThroughTheResourceSystem(JobStatus status)
    {
        var expected = status switch
        {
            JobStatus.Queued => Strings.JobStatus_Queued,
            JobStatus.Running => Strings.JobStatus_Running,
            JobStatus.Paused => Strings.JobStatus_Paused,
            JobStatus.Completed => Strings.JobStatus_Completed,
            JobStatus.Failed => Strings.JobStatus_Failed,
            JobStatus.Cancelled => Strings.JobStatus_Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };

        var result = _converter.Convert(status, typeof(string), null, CultureInfo.InvariantCulture);

        result.Should().Be(expected);
        expected.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Convert_UnrecognizedValue_FallsBackToToStringInsteadOfThrowing()
    {
        var result = _converter.Convert("not-a-job-status", typeof(string), null, CultureInfo.InvariantCulture);

        result.Should().Be("not-a-job-status");
    }
}
