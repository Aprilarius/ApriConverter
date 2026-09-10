using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FixedVideo2xService : IVideo2xService
{
    public bool AvailableResult { get; set; }
    public Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(AvailableResult);
    public Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised in this test");
}

public class Video2xCapabilitiesTests
{
    [Fact]
    public async Task DetectAsync_ServiceReportsAvailable_SetsIsAvailableTrueAndRaisesDetected()
    {
        var capabilities = new Video2xCapabilities();
        var raised = false;
        capabilities.Detected += (_, _) => raised = true;
        var service = new FixedVideo2xService { AvailableResult = true };

        await capabilities.DetectAsync(service);

        capabilities.IsAvailable.Should().BeTrue();
        raised.Should().BeTrue();
    }

    [Fact]
    public async Task DetectAsync_ServiceReportsUnavailable_SetsIsAvailableFalse()
    {
        var capabilities = new Video2xCapabilities();
        var service = new FixedVideo2xService { AvailableResult = false };

        await capabilities.DetectAsync(service);

        capabilities.IsAvailable.Should().BeFalse();
    }
}
