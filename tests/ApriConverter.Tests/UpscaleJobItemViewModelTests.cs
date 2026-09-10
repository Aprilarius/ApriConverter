using ApriConverter.App.ViewModels;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleJobItemViewModelTests
{
    private static UpscaleJob MakeJob(UpscaleMode mode = UpscaleMode.Multiplier, UpscaleMultiplier multiplier = UpscaleMultiplier.X2, UpscaleResolution resolution = UpscaleResolution.P1080) => new()
    {
        SourceFilePath = "C:\\videos\\clip.mp4",
        Mode = mode,
        Multiplier = multiplier,
        Resolution = resolution,
        OutputFilePath = "C:\\out\\clip_upscaled.mp4"
    };

    [Fact]
    public void FileName_ReturnsJustTheFileNameNotTheFullPath()
    {
        var vm = new UpscaleJobItemViewModel(MakeJob());

        vm.FileName.Should().Be("clip.mp4");
    }

    [Fact]
    public void MetaLabel_MultiplierMode_ShowsTheMultiplier()
    {
        var vm = new UpscaleJobItemViewModel(MakeJob(UpscaleMode.Multiplier, UpscaleMultiplier.X4));

        vm.MetaLabel.Should().Be("×4");
    }

    [Fact]
    public void MetaLabel_TargetResolutionMode_ShowsTheResolution()
    {
        var vm = new UpscaleJobItemViewModel(MakeJob(UpscaleMode.TargetResolution, resolution: UpscaleResolution.P2160));

        vm.MetaLabel.Should().Be("2160p");
    }

    [Fact]
    public void StatusLabel_Running_ReadsUpscalingNotConverting()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        var vm = new UpscaleJobItemViewModel(job);

        vm.StatusLabel.Should().NotBe("Идёт конвертация");
    }

    [Theory]
    [InlineData(JobStatus.Queued)]
    [InlineData(JobStatus.Running)]
    [InlineData(JobStatus.Paused)]
    public void CanCancel_NonTerminalStatuses_IsTrue(JobStatus status)
    {
        var job = MakeJob();
        job.Status = status;
        var vm = new UpscaleJobItemViewModel(job);

        vm.CanCancel.Should().BeTrue();
    }

    [Theory]
    [InlineData(JobStatus.Completed)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Cancelled)]
    public void CanCancel_TerminalStatuses_IsFalse(JobStatus status)
    {
        var job = MakeJob();
        job.Status = status;
        var vm = new UpscaleJobItemViewModel(job);

        vm.CanCancel.Should().BeFalse();
    }

    [Fact]
    public void EncodingStatsLabel_Running_WithFps_ShowsFps()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        job.Fps = 25.0;
        var vm = new UpscaleJobItemViewModel(job);

        vm.EncodingStatsLabel.Should().Contain("25.0");
    }

    [Fact]
    public void EncodingStatsLabel_NotRunning_IsEmpty()
    {
        var job = MakeJob();
        job.Status = JobStatus.Completed;
        job.Fps = 25.0;
        var vm = new UpscaleJobItemViewModel(job);

        vm.EncodingStatsLabel.Should().BeEmpty();
    }

    [Fact]
    public void RefreshFromJob_CopiesAllProgressFields()
    {
        var job = MakeJob();
        job.Status = JobStatus.Running;
        job.ProgressPercent = 42;
        job.Fps = 30;
        job.Eta = TimeSpan.FromSeconds(90);
        job.ErrorMessage = "boom";
        var vm = new UpscaleJobItemViewModel(job);

        vm.Status.Should().Be(JobStatus.Running);
        vm.ProgressPercent.Should().Be(42);
        vm.Fps.Should().Be(30);
        vm.Eta.Should().Be(TimeSpan.FromSeconds(90));
        vm.ErrorMessage.Should().Be("boom");
    }
}
