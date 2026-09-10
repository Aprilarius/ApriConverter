using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleJobTests
{
    [Fact]
    public void NewJob_StartsInQueuedStatusWithZeroProgress()
    {
        var job = new UpscaleJob
        {
            SourceFilePath = "C:\\video.mp4",
            Mode = UpscaleMode.Multiplier,
            Multiplier = UpscaleMultiplier.X2,
            Resolution = UpscaleResolution.P1080,
            OutputFilePath = "C:\\video_upscaled.mp4"
        };

        job.Status.Should().Be(JobStatus.Queued);
        job.ProgressPercent.Should().Be(0);
        job.Id.Should().NotBeEmpty();
    }
}
