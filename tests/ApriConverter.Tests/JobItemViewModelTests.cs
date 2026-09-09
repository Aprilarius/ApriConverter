using ApriConverter.App.ViewModels;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class JobItemViewModelTests
{
    private static ConversionJob MakeJob() => new()
    {
        Source = new MediaFile
        {
            FilePath = "C:\\video.mp4",
            Duration = TimeSpan.FromSeconds(30),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 5_000_000,
            FileSizeBytes = 20_000_000
        },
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

    [Fact]
    public void EncodingStatsLabel_Running_WithFpsAndSpeed_CombinesBoth()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        var vm = new JobItemViewModel(job) { Fps = 29.97, Speed = 2.3 };

        vm.EncodingStatsLabel.Should().Be("30.0 fps · 2.3x");
    }

    [Fact]
    public void EncodingStatsLabel_NotRunning_IsEmptyEvenWithStoredStats()
    {
        var job = MakeJob();
        job.Status = JobStatus.Completed;
        var vm = new JobItemViewModel(job) { Fps = 30, Speed = 2.0 };

        vm.EncodingStatsLabel.Should().BeEmpty();
    }

    [Fact]
    public void EncodingStatsLabel_Running_NoFpsYet_OmitsFpsButKeepsSpeed()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        var vm = new JobItemViewModel(job) { Fps = 0, Speed = 1.5 };

        vm.EncodingStatsLabel.Should().Be("1.5x");
    }

    [Fact]
    public void EncodingStatsLabel_Running_NoStatsAtAll_IsEmpty()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        var vm = new JobItemViewModel(job);

        vm.EncodingStatsLabel.Should().BeEmpty();
    }

    [Fact]
    public void RefreshFromJob_CopiesFpsAndSpeedFromTheJob()
    {
        var job = MakeJob();
        job.Fps = 24.0;
        job.Speed = 0.8;
        var vm = new JobItemViewModel(job);

        vm.Fps.Should().Be(24.0);
        vm.Speed.Should().Be(0.8);
    }
}
