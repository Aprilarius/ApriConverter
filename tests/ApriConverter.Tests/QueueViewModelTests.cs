using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeMediaProbe : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath,
            Duration = TimeSpan.FromSeconds(20),
            Width = 1920,
            Height = 1080,
            VideoCodecName = "h264",
            BitrateBps = 4_000_000,
            FileSizeBytes = 10_000_000
        });
}

file sealed class FakeConversionEngine : IConversionEngine
{
    public bool ThrowConversionError { get; set; }
    public Exception? ThrowOtherException { get; set; }
    public List<ConversionJob> RanJobs { get; } = new();

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        RanJobs.Add(job);
        progress.Report(new ConversionProgress(50, TimeSpan.FromSeconds(10), 30, 1.0, TimeSpan.FromSeconds(10)));
        await Task.Delay(1, cancellationToken);
        if (ThrowOtherException is not null)
            throw ThrowOtherException;
        if (ThrowConversionError)
            throw new FFmpegConversionException("Invalid data found when processing input");
        progress.Report(new ConversionProgress(100, TimeSpan.FromSeconds(20), 30, 1.0, TimeSpan.Zero));
    }
}

public class QueueViewModelTests
{
    private static QueueViewModel MakeViewModel(IConversionEngine? engine = null)
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        return new QueueViewModel(new FakeMediaProbe(), engine ?? new FakeConversionEngine(), outputSettings);
    }

    private static (QueueViewModel Vm, OutputSettingsViewModel OutputSettings) MakeViewModelWithSettings(IConversionEngine? engine = null)
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine ?? new FakeConversionEngine(), outputSettings);
        return (vm, outputSettings);
    }

    [Fact]
    public async Task AddFileAsync_ProbesFileAndAddsQueuedItem()
    {
        var vm = MakeViewModel();

        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        vm.Items.Should().ContainSingle();
        vm.Items[0].Status.Should().Be(JobStatus.Queued);
        vm.Items[0].FileName.Should().Be("video.mp4");
    }

    [Fact]
    public async Task StartNextAsync_SuccessfulConversion_EndsInCompletedWithFullProgress()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartNextCommand.ExecuteAsync(null);

        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        vm.Items[0].ProgressPercent.Should().Be(100);
    }

    [Fact]
    public async Task StartNextAsync_FailedConversion_SetsFailedStatusWithTranslatedMessage()
    {
        var engine = new FakeConversionEngine { ThrowConversionError = true };
        var vm = MakeViewModel(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartNextCommand.ExecuteAsync(null);

        vm.Items[0].Status.Should().Be(JobStatus.Failed);
        vm.Items[0].ErrorMessage.Should().Be("Файл повреждён или формат не поддерживается.");
    }

    [Fact]
    public async Task CancelJob_QueuedJob_MarksItCancelled()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;

        vm.CancelJobCommand.Execute(jobId);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public async Task PauseJob_RunningJob_MarksItPausedAndResumeRequeuesFromZero()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        // Simulate StartNextAsync having transitioned the job to Running without
        // waiting for the fake engine's completion, by pausing mid-flight instead:
        var startTask = vm.StartNextCommand.ExecuteAsync(null);
        vm.PauseJobCommand.Execute(jobId);
        await startTask;

        vm.Items[0].Status.Should().Be(JobStatus.Paused);

        vm.ResumeJobCommand.Execute(jobId);

        vm.Items[0].Status.Should().Be(JobStatus.Queued);
        vm.Items[0].ProgressPercent.Should().Be(0);
    }

    [Fact]
    public void PauseJob_NotRunningJob_IsNoOp()
    {
        var vm = MakeViewModel();
        vm.AddFileCommand.ExecuteAsync("C:\\video.mp4").GetAwaiter().GetResult();
        var jobId = vm.Items[0].JobId;

        vm.PauseJobCommand.Execute(jobId);

        vm.Items[0].Status.Should().Be(JobStatus.Queued);
    }

    [Fact]
    public async Task AddFileAsync_PopulatesOutputSettingsSourceDurationFromProbedFile()
    {
        var (vm, outputSettings) = MakeViewModelWithSettings();

        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        outputSettings.SourceDuration.Should().Be(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task StartNextAsync_EngineThrowsUnhandledException_MarksJobFailedAndDoesNotDeadlockQueue()
    {
        var engine = new FakeConversionEngine { ThrowOtherException = new InvalidOperationException("boom") };
        var (vm, _) = MakeViewModelWithSettings(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video1.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\video2.mp4");

        await vm.StartNextCommand.ExecuteAsync(null);

        vm.Items[0].Status.Should().Be(JobStatus.Failed);
        vm.Items[0].ErrorMessage.Should().NotBeNullOrEmpty();

        // The queue must not be stuck thinking a job is still Running — a second
        // job should be able to start right after.
        engine.ThrowOtherException = null;
        await vm.StartNextCommand.ExecuteAsync(null);

        vm.Items[1].Status.Should().Be(JobStatus.Completed);
    }

    [Fact]
    public async Task StartNextAsync_UsesLiveOutputSettingsAtStartTime_NotAddTimeSnapshot()
    {
        var engine = new FakeConversionEngine();
        var (vm, outputSettings) = MakeViewModelWithSettings(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        // Change settings after the job was queued but before Start is pressed.
        outputSettings.VideoBitrateKbps = 9999;

        await vm.StartNextCommand.ExecuteAsync(null);

        engine.RanJobs.Should().ContainSingle();
        engine.RanJobs[0].Encoding.VideoBitrateKbps.Should().Be(9999);
    }
}
