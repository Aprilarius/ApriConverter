using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class ConversionJobTests
{
    [Fact]
    public void NewJob_StartsInQueuedStatusWithZeroProgress()
    {
        var mediaFile = new MediaFile
        {
            FilePath = "C:\\video.mp4",
            Duration = TimeSpan.FromSeconds(30),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 5_000_000,
            FileSizeBytes = 20_000_000
        };

        var job = new ConversionJob
        {
            Source = mediaFile,
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Aac,
                VideoBitrateKbps = 4000,
                AudioBitrateKbps = 128
            },
            OutputFilePath = "C:\\output.mp4"
        };

        job.Status.Should().Be(JobStatus.Queued);
        job.ProgressPercent.Should().Be(0);
        job.Id.Should().NotBeEmpty();
    }
}
