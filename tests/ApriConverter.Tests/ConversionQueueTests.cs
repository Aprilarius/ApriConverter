using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class ConversionQueueTests
{
    private static ConversionJob MakeJob(string name = "a.mp4") => new()
    {
        Source = new MediaFile
        {
            FilePath = name,
            Duration = TimeSpan.FromSeconds(10),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 1_000_000,
            FileSizeBytes = 1_000_000
        },
        Encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        },
        OutputFilePath = $"out_{name}"
    };

    [Fact]
    public void Add_AppendsJobToQueue()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();

        queue.Add(job);

        queue.Jobs.Should().ContainSingle().Which.Should().BeSameAs(job);
    }

    [Fact]
    public void Remove_QueuedJob_RemovesIt()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        var removed = queue.Remove(job.Id);

        removed.Should().BeTrue();
        queue.Jobs.Should().BeEmpty();
    }

    [Fact]
    public void Remove_RunningJob_ReturnsFalseAndKeepsIt()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        job.Status = JobStatus.Running;
        queue.Add(job);

        var removed = queue.Remove(job.Id);

        removed.Should().BeFalse();
        queue.Jobs.Should().ContainSingle();
    }

    [Fact]
    public void MoveUp_SecondJob_SwapsWithFirst()
    {
        var queue = new ConversionQueue();
        var first = MakeJob("first.mp4");
        var second = MakeJob("second.mp4");
        queue.Add(first);
        queue.Add(second);

        queue.MoveUp(second.Id).Should().BeTrue();

        queue.Jobs[0].Should().BeSameAs(second);
        queue.Jobs[1].Should().BeSameAs(first);
    }

    [Fact]
    public void MoveUp_FirstJob_ReturnsFalse()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        queue.MoveUp(job.Id).Should().BeFalse();
    }

    [Fact]
    public void Cancel_QueuedJob_SetsCancelledStatus()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        queue.Cancel(job.Id);

        job.Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public void GetNextQueued_ReturnsFirstJobWithQueuedStatus()
    {
        var queue = new ConversionQueue();
        var running = MakeJob("running.mp4");
        running.Status = JobStatus.Running;
        var queued = MakeJob("queued.mp4");
        queue.Add(running);
        queue.Add(queued);

        queue.GetNextQueued().Should().BeSameAs(queued);
    }

    [Fact]
    public void IsAnyRunning_ReflectsRunningJobs()
    {
        var queue = new ConversionQueue();
        var job = MakeJob();
        queue.Add(job);

        queue.IsAnyRunning().Should().BeFalse();

        job.Status = JobStatus.Running;
        queue.IsAnyRunning().Should().BeTrue();
    }
}
