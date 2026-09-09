using System.IO;
using ApriConverter.App.Abstractions;
using ApriConverter.App.Utilities;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeSettingsStoreForQueueViewModelTests : ISettingsStore
{
    public AppSettings CurrentSettings { get; set; } = new();
    public AppSettings Load() => CurrentSettings;
    public void Save(AppSettings settings) => CurrentSettings = settings;
}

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
        {
            // Throw-once: cleared before throwing so an auto-advanced next job (started by
            // QueueViewModel's own finally block, racing ahead of any test-code cleanup) doesn't
            // inherit the same one-shot failure meant only for this job.
            var exception = ThrowOtherException;
            ThrowOtherException = null;
            throw exception;
        }
        if (ThrowConversionError)
            throw new FFmpegConversionException("Invalid data found when processing input");
        progress.Report(new ConversionProgress(100, TimeSpan.FromSeconds(20), 30, 1.0, TimeSpan.Zero));
    }
}

// NOTE: these parallel-scheduling tests run under xUnit, which has no SynchronizationContext —
// continuations here execute on thread-pool threads, not serialized onto a single UI thread the
// way the real WPF app guarantees. These tests correctly pin the SCHEDULING LOGIC (concurrency
// limits, GPU-slot accounting, auto-advance), but they do not exercise — and cannot prove —
// the production thread-safety argument, which rests on FFmpegProcessRunner never calling
// ConfigureAwait(false) (verified separately during Task 10's review). Treat these as logic
// tests, not concurrency-safety tests.
file sealed class ControllableFakeConversionEngine : IConversionEngine
{
    private readonly Dictionary<Guid, TaskCompletionSource> _gates = new();
    public List<ConversionJob> StartedJobs { get; } = new();

    public TaskCompletionSource GateFor(Guid jobId)
    {
        if (!_gates.TryGetValue(jobId, out var tcs))
        {
            tcs = new TaskCompletionSource();
            _gates[jobId] = tcs;
        }
        return tcs;
    }

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        StartedJobs.Add(job);
        var gate = GateFor(job.Id);
        using var registration = cancellationToken.Register(() => gate.TrySetCanceled(cancellationToken));
        await gate.Task;
    }
}

file sealed class PerFileFormatJobDefaultsSource : IJobDefaultsSource
{
    public string OutputFolder { get; init; } = "C:\\Output";
    public void OnFileProbed(MediaFile mediaFile) { }

    public EncodingSettings BuildEncodingSettings(MediaFile mediaFile) => new()
    {
        Container = SourceFormatMapper.MapContainer(mediaFile.FilePath),
        VideoCodec = SourceFormatMapper.MapVideoCodec(mediaFile.VideoCodecName),
        AudioCodec = SourceFormatMapper.MapAudioCodec(mediaFile.AudioCodecName),
        VideoBitrateKbps = 4000,
        AudioBitrateKbps = 128
    };
}

file sealed class MultiFormatFakeMediaProbe : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath,
            Duration = TimeSpan.FromSeconds(10),
            Width = 1920, Height = 1080,
            VideoCodecName = filePath.EndsWith(".webm") ? "vp9" : "h264",
            BitrateBps = 4_000_000,
            FileSizeBytes = 10_000_000
        });
}

file sealed class FailOnceThenSucceedConversionEngine : IConversionEngine
{
    public int RunCount { get; private set; }

    public Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        RunCount++;
        if (RunCount == 1)
            throw new FFmpegConversionException("nvenc error output");
        return Task.CompletedTask;
    }
}

file sealed class FakeThumbnailServiceForQueueTests : IThumbnailService
{
    public List<string> RequestedSourcePaths { get; } = new();
    public bool ShouldThrow { get; set; }

    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default)
    {
        RequestedSourcePaths.Add(sourceFilePath);
        if (ShouldThrow) throw new InvalidOperationException("simulated thumbnail failure");
        File.WriteAllBytes(outputImagePath, new byte[] { 1, 2, 3 });
        return Task.CompletedTask;
    }
}

public class QueueViewModelTests
{
    private static QueueViewModel MakeViewModel(IConversionEngine? engine = null)
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        return new QueueViewModel(new FakeMediaProbe(), engine ?? new FakeConversionEngine(), outputSettings);
    }

    private static (QueueViewModel Vm, OutputSettingsViewModel OutputSettings) MakeViewModelWithSettings(IConversionEngine? engine = null)
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine ?? new FakeConversionEngine(), outputSettings);
        return (vm, outputSettings);
    }

    /// <summary>StartQueueCommand now fires jobs off without waiting for them to finish (that's
    /// the whole point of parallel scheduling), so tests against the non-controllable
    /// FakeConversionEngine — which resolves on its own after a short internal delay — must poll
    /// briefly for the terminal status instead of assuming ExecuteAsync itself blocks until done.</summary>
    private static async Task WaitForTerminalStatusAsync(JobItemViewModel item)
    {
        for (var i = 0; i < 100 && item.Status is JobStatus.Running or JobStatus.Queued; i++)
            await Task.Delay(10);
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
    public async Task StartQueueAsync_SuccessfulConversion_EndsInCompletedWithFullProgress()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        vm.Items[0].ProgressPercent.Should().Be(100);
    }

    [Fact]
    public async Task StartQueueAsync_LastJobFinishes_ProgressScreenStaysUpUntilAcknowledged()
    {
        // Previously ShowProgress was driven directly by IsConverting, which goes false the
        // instant the last running job finishes — the screen snapped back to the plain queue
        // table in the same frame the result appeared, with no way to see it succeeded (or
        // failed) at all for a single-job batch.
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        vm.ShowProgress.Should().BeTrue("the finished result should still be visible until acknowledged");
        vm.ShowQueueTable.Should().BeFalse();

        vm.AcknowledgeBatchFinished();

        vm.ShowProgress.Should().BeFalse();
        vm.ShowQueueTable.Should().BeTrue();
    }

    [Fact]
    public async Task StartQueueAsync_JobFinishes_QueueTableTagReflectsOutcomeOnceAcknowledged()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);
        vm.AcknowledgeBatchFinished();

        vm.Items[0].IsFinishedSuccessfully.Should().BeTrue();
        vm.Items[0].IsFinishedWithError.Should().BeFalse();
    }

    [Fact]
    public void CancelJob_UnknownJobId_DoesNotThrow()
    {
        // Regression test: CancelJob previously used .First()/.First() with no prior existence
        // check, so an id that isn't in the queue (a stale CommandParameter from a row removed a
        // moment earlier, e.g. by a race with RemoveJob) threw InvalidOperationException straight
        // out of a fire-and-forget RelayCommand execution instead of silently no-op'ing.
        var vm = MakeViewModel();

        var act = () => vm.CancelJob(Guid.NewGuid());

        act.Should().NotThrow();
    }

    [Fact]
    public async Task StartQueueAsync_ProgressReport_PropagatesFpsAndSpeedToTheQueueItem()
    {
        // FakeConversionEngine reports fps=30/speed=1.0 on its final ConversionProgress before
        // completing — RefreshFromJob copies those onto the item regardless of the job's terminal
        // status, so they should still be readable after the job finishes (EncodingStatsLabel
        // itself gates display on Status == Running, tested separately in JobItemViewModelTests).
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.Items[0].Fps.Should().Be(30);
        vm.Items[0].Speed.Should().Be(1.0);
    }

    [Fact]
    public async Task StartQueueAsync_FailedConversion_SetsFailedStatusWithTranslatedMessage()
    {
        var engine = new FakeConversionEngine { ThrowConversionError = true };
        var vm = MakeViewModel(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.Items[0].Status.Should().Be(JobStatus.Failed);
        vm.Items[0].ErrorMessage.Should().Be(FFmpegErrorMessages.For(FFmpegErrorKind.CorruptedData));
    }

    [Fact]
    public async Task RemoveJob_QueuedJob_RemovesItFromItemsAndQueue()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;

        vm.RemoveJobCommand.Execute(jobId);

        vm.Items.Should().BeEmpty();
        vm.GetJob(jobId).Should().BeNull();
    }

    [Fact]
    public async Task RemoveJob_LeavesOtherQueuedJobsIntact()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");
        var firstJobId = vm.Items[0].JobId;

        vm.RemoveJobCommand.Execute(firstJobId);

        vm.Items.Should().ContainSingle();
        vm.Items[0].FileName.Should().Be("b.mp4");
    }

    [Fact]
    public async Task RemoveJob_RunningJob_DoesNotRemoveIt()
    {
        var engine = new ControllableFakeConversionEngine();
        var vm = MakeViewModel(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        await vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        vm.RemoveJobCommand.Execute(jobId);

        vm.Items.Should().ContainSingle();
        engine.GateFor(jobId).SetResult();
    }

    [Fact]
    public void RemoveJob_UnknownJobId_DoesNotThrow()
    {
        var vm = MakeViewModel();

        var act = () => vm.RemoveJobCommand.Execute(Guid.NewGuid());

        act.Should().NotThrow();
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

    [Theory]
    [InlineData(JobStatus.Queued, true)]
    [InlineData(JobStatus.Running, true)]
    [InlineData(JobStatus.Paused, true)]
    [InlineData(JobStatus.Completed, false)]
    [InlineData(JobStatus.Failed, false)]
    [InlineData(JobStatus.Cancelled, false)]
    public async Task JobItem_CanCancel_OnlyForNonTerminalStatuses(JobStatus status, bool expected)
    {
        // Backs the per-row cancel button on the Progress screen — previously CancelJobCommand
        // existed and was fully tested but wired to no button anywhere in the UI at all.
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var item = vm.Items[0];

        item.Status = status;

        item.CanCancel.Should().Be(expected);
    }

    [Fact]
    public async Task PauseJob_RunningJob_MarksItPausedAndResumeRequeuesFromZero()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        // Simulate StartQueueAsync having transitioned the job to Running without
        // waiting for the fake engine's completion, by pausing mid-flight instead:
        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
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
    public async Task StartQueueAsync_EngineThrowsUnhandledException_MarksJobFailedAndDoesNotDeadlockQueue()
    {
        var engine = new FakeConversionEngine { ThrowOtherException = new InvalidOperationException("boom") };
        var (vm, _) = MakeViewModelWithSettings(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video1.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\video2.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.Items[0].Status.Should().Be(JobStatus.Failed);
        vm.Items[0].ErrorMessage.Should().NotBeNullOrEmpty();

        // The queue must not be stuck thinking a job is still Running — auto-advance (the
        // finally block's own recursive StartQueueAsync call) should already have started the
        // second job on its own, with no further action from the test. FakeConversionEngine's
        // ThrowOtherException is throw-once (cleared at the moment it's thrown), so this second
        // job does not inherit the first job's one-shot failure and succeeds.
        await WaitForTerminalStatusAsync(vm.Items[1]);
        vm.Items[1].Status.Should().Be(JobStatus.Completed);
    }

    [Fact]
    public async Task StartQueueAsync_UsesLiveOutputSettingsAtStartTime_NotAddTimeSnapshot()
    {
        var engine = new FakeConversionEngine();
        var (vm, outputSettings) = MakeViewModelWithSettings(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        // Change settings after the job was queued but before Start is pressed.
        outputSettings.VideoBitrateKbps = 9999;

        await vm.StartQueueCommand.ExecuteAsync(null);

        engine.RanJobs.Should().ContainSingle();
        engine.RanJobs[0].Encoding.VideoBitrateKbps.Should().Be(9999);
    }

    [Fact]
    public async Task StartQueueAsync_ConcurrencyTwo_StartsTwoJobsSimultaneously()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\c.mp4");

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20); // let the synchronous prefix of both jobs run

        engine.StartedJobs.Should().HaveCount(2);
        vm.Items.Count(i => i.Status == JobStatus.Running).Should().Be(2);
        vm.Items.Count(i => i.Status == JobStatus.Queued).Should().Be(1);

        // Clean up: release both started jobs so the test doesn't hang.
        foreach (var job in engine.StartedJobs.ToList())
            engine.GateFor(job.Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task StartQueueAsync_JobFinishes_AutomaticallyStartsNextQueuedJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 1, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);
        engine.StartedJobs.Should().HaveCount(1);

        engine.GateFor(engine.StartedJobs[0].Id).TrySetResult();
        await Task.Delay(20); // let the finally-block's auto-advance run

        engine.StartedJobs.Should().HaveCount(2);
        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        vm.Items[1].Status.Should().Be(JobStatus.Running);

        engine.GateFor(engine.StartedJobs[1].Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task StartQueueAsync_GpuJobLimitReached_SkipsToNextCpuJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests())
        {
            OutputFolder = "C:\\Output",
            HardwareAccel = HardwareEncoderKind.NvencH264
        };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\gpu-a.mp4"); // added while HardwareAccel is set -> GPU job
        outputSettings.HardwareAccel = null;
        await vm.AddFileCommand.ExecuteAsync("C:\\cpu-b.mp4"); // added after clearing -> CPU job
        outputSettings.HardwareAccel = HardwareEncoderKind.NvencH264;
        await vm.AddFileCommand.ExecuteAsync("C:\\gpu-c.mp4"); // GPU job again

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        // With maxConcurrency=2 but maxSimultaneousGpuJobs=1: exactly one GPU job (gpu-a)
        // and the one CPU job (cpu-b) should be running — gpu-c must wait, even though a
        // concurrency slot is technically free, because the GPU slot isn't.
        vm.Items[0].Status.Should().Be(JobStatus.Running); // gpu-a
        vm.Items[1].Status.Should().Be(JobStatus.Running); // cpu-b
        vm.Items[2].Status.Should().Be(JobStatus.Queued);  // gpu-c, waiting for a GPU slot

        foreach (var job in engine.StartedJobs.ToList())
            engine.GateFor(job.Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task RunJobAsync_LivePanelHardwareAccelChangedAfterAdd_DoesNotOverrideJobsOriginalChoice()
    {
        // Regression test for the re-materialization/GPU-limit conflict found during this
        // plan's self-review: a job added as "CPU" must still run as "CPU" even if the live
        // settings panel now says "GPU" by the time it actually starts — otherwise the GPU
        // concurrency limit could be silently exceeded. Bitrate, meanwhile, SHOULD still pick
        // up live changes (that's the Phase 1 behavior this must not regress).
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 1, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4"); // added with HardwareAccel = null (default)

        outputSettings.HardwareAccel = HardwareEncoderKind.NvencH264; // changed AFTER add, before start
        outputSettings.VideoBitrateKbps = 9999; // also changed after add — this one SHOULD apply

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        engine.StartedJobs.Should().ContainSingle();
        engine.StartedJobs[0].Encoding.HardwareAccel.Should().BeNull("the job was scheduled as CPU and must not silently become a GPU job at run time");
        engine.StartedJobs[0].Encoding.VideoBitrateKbps.Should().Be(9999, "non-scheduling fields still pick up live settings changes, per the Phase 1 fix");

        engine.GateFor(engine.StartedJobs[0].Id).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task CancelJob_OneOfSeveralRunningJobs_CancelsOnlyThatJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");
        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        vm.CancelJobCommand.Execute(vm.Items[0].JobId);
        await Task.Delay(20);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
        vm.Items[1].Status.Should().Be(JobStatus.Running); // untouched

        engine.GateFor(vm.Items[1].JobId).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task RunJobAsync_HardwareEncodeFails_FallsBackToSoftwareAndFiresJobFinishedOnce()
    {
        var engine = new FailOnceThenSucceedConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests())
        {
            OutputFolder = "C:\\Output",
            HardwareAccel = HardwareEncoderKind.NvencH264
        };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 1, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        var finishedCount = 0;
        vm.JobFinished += (_, _) => finishedCount++;

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.Items[0].Status.Should().Be(JobStatus.Completed);
        engine.RunCount.Should().Be(2, "the first run fails on GPU, the second succeeds on CPU");
        finishedCount.Should().Be(1, "JobFinished must fire exactly once even though RunJobAsync recursed");
    }

    [Fact]
    public async Task PauseAll_ThreeQueuedTwoRunning_DoesNotAutoStartAThirdJob()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\c.mp4");
        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        vm.PauseAllCommand.Execute(null);
        await Task.Delay(20);

        vm.Items[0].Status.Should().Be(JobStatus.Paused);
        vm.Items[1].Status.Should().Be(JobStatus.Paused);
        vm.Items[2].Status.Should().Be(JobStatus.Queued, "the queue must stay paused, not auto-advance into the freed slots");

        await startTask; // both original jobs' cancellation lets the awaited task complete
    }

    [Fact]
    public async Task GetJob_ExistingJobId_ReturnsTheJob()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");

        var job = vm.GetJob(vm.Items[0].JobId);

        job.Should().NotBeNull();
        job!.Source.FilePath.Should().Be("C:\\a.mp4");
    }

    [Fact]
    public async Task GetJob_UnknownJobId_ReturnsNull()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);

        vm.GetJob(Guid.NewGuid()).Should().BeNull();
    }

    [Fact]
    public async Task SetJobEdit_ExistingJob_UpdatesJobAndRefreshesItemViewModel()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        var jobId = vm.Items[0].JobId;
        var edit = new EditSettings { MuteAudio = true };

        vm.SetJobEdit(jobId, edit);

        vm.GetJob(jobId)!.Edit.Should().Be(edit);
        vm.Items[0].HasEdit.Should().BeTrue();
    }

    [Fact]
    public async Task RunJobAsync_CompletedWithDeleteOriginalsEnabled_DeletesSourceFile()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"apriconverter-delete-test-{Guid.NewGuid()}.mp4");
        File.WriteAllBytes(sourcePath, new byte[] { 1, 2, 3 });
        try
        {
            var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = Path.GetTempPath() };
            var settingsStore = new FakeSettingsStoreForQueueViewModelTests { CurrentSettings = new AppSettings { DeleteOriginalsAfterConversion = true } };
            var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, settingsStore: settingsStore);
            await vm.AddFileCommand.ExecuteAsync(sourcePath);

            await vm.StartQueueCommand.ExecuteAsync(null);
            await WaitForTerminalStatusAsync(vm.Items[0]);

            File.Exists(sourcePath).Should().BeFalse();
        }
        finally
        {
            if (File.Exists(sourcePath)) File.Delete(sourcePath);
        }
    }

    [Fact]
    public async Task RunJobAsync_CompletedWithDeleteOriginalsDisabled_KeepsSourceFile()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"apriconverter-keep-test-{Guid.NewGuid()}.mp4");
        File.WriteAllBytes(sourcePath, new byte[] { 1, 2, 3 });
        try
        {
            var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = Path.GetTempPath() };
            var settingsStore = new FakeSettingsStoreForQueueViewModelTests { CurrentSettings = new AppSettings { DeleteOriginalsAfterConversion = false } };
            var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, settingsStore: settingsStore);
            await vm.AddFileCommand.ExecuteAsync(sourcePath);

            await vm.StartQueueCommand.ExecuteAsync(null);
            await WaitForTerminalStatusAsync(vm.Items[0]);

            File.Exists(sourcePath).Should().BeTrue();
        }
        finally
        {
            if (File.Exists(sourcePath)) File.Delete(sourcePath);
        }
    }

    [Fact]
    public async Task RunJobAsync_FailedJob_DoesNotDeleteSourceFileEvenIfEnabled()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"apriconverter-failkeep-test-{Guid.NewGuid()}.mp4");
        File.WriteAllBytes(sourcePath, new byte[] { 1, 2, 3 });
        try
        {
            var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = Path.GetTempPath() };
            var settingsStore = new FakeSettingsStoreForQueueViewModelTests { CurrentSettings = new AppSettings { DeleteOriginalsAfterConversion = true } };
            var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine { ThrowConversionError = true }, outputSettings, settingsStore: settingsStore);
            await vm.AddFileCommand.ExecuteAsync(sourcePath);

            await vm.StartQueueCommand.ExecuteAsync(null);
            await WaitForTerminalStatusAsync(vm.Items[0]);

            File.Exists(sourcePath).Should().BeTrue();
        }
        finally
        {
            if (File.Exists(sourcePath)) File.Delete(sourcePath);
        }
    }

    [Fact]
    public async Task RunJobAsync_QueueDrainsWithNotifyEnabled_InvokesNotifyBatchFinished()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var settingsStore = new FakeSettingsStoreForQueueViewModelTests { CurrentSettings = new AppSettings { NotifyWhenBatchFinishes = true } };
        var notifications = new List<string>();
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, settingsStore: settingsStore, notifyBatchFinished: notifications.Add);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        notifications.Should().ContainSingle();
    }

    [Fact]
    public async Task RunJobAsync_QueueDrainsWithNotifyDisabled_DoesNotInvokeNotifyBatchFinished()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var settingsStore = new FakeSettingsStoreForQueueViewModelTests { CurrentSettings = new AppSettings { NotifyWhenBatchFinishes = false } };
        var notifications = new List<string>();
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, settingsStore: settingsStore, notifyBatchFinished: notifications.Add);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task RunJobAsync_TwoJobsOneStillRunning_DoesNotNotifyUntilBothFinish()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var settingsStore = new FakeSettingsStoreForQueueViewModelTests { CurrentSettings = new AppSettings { NotifyWhenBatchFinishes = true } };
        var notifications = new List<string>();
        var engine = new ControllableFakeConversionEngine();
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings, settingsStore: settingsStore, notifyBatchFinished: notifications.Add);
        vm.Configure(maxConcurrency: 2, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.mp4");

        await vm.StartQueueCommand.ExecuteAsync(null);
        var firstJobId = vm.Items[0].JobId;
        engine.GateFor(firstJobId).SetResult();
        await Task.Delay(50);

        notifications.Should().BeEmpty("the second job is still running");
    }

    [Fact]
    public async Task SetJobEncoding_ExistingJob_UpdatesJobEncoding()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        var jobId = vm.Items[0].JobId;
        var newEncoding = vm.GetJob(jobId)!.Encoding with { VideoBitrateKbps = 9000 };

        vm.SetJobEncoding(jobId, newEncoding);

        vm.GetJob(jobId)!.Encoding.VideoBitrateKbps.Should().Be(9000);
    }

    [Fact]
    public async Task AddFileAsync_TwoFilesWithDifferentSourceFormats_EachJobKeepsItsOwnFormat()
    {
        var jobDefaults = new PerFileFormatJobDefaultsSource();
        var vm = new QueueViewModel(new MultiFormatFakeMediaProbe(), new FakeConversionEngine(), jobDefaults);

        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.webm");

        vm.GetJob(vm.Items[0].JobId)!.Encoding.Container.Should().Be(ContainerFormat.Mp4);
        vm.GetJob(vm.Items[0].JobId)!.Encoding.VideoCodec.Should().Be(VideoCodec.H264);
        vm.GetJob(vm.Items[1].JobId)!.Encoding.Container.Should().Be(ContainerFormat.WebM);
        vm.GetJob(vm.Items[1].JobId)!.Encoding.VideoCodec.Should().Be(VideoCodec.Vp9);
    }

    [Fact]
    public async Task RunJobAsync_ResyncsEncodingFromThisJobsOwnSourceNotAnotherJobs()
    {
        var jobDefaults = new PerFileFormatJobDefaultsSource();
        var vm = new QueueViewModel(new MultiFormatFakeMediaProbe(), new FakeConversionEngine(), jobDefaults);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        await vm.AddFileCommand.ExecuteAsync("C:\\b.webm");

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);
        await WaitForTerminalStatusAsync(vm.Items[1]);

        vm.GetJob(vm.Items[0].JobId)!.Encoding.Container.Should().Be(ContainerFormat.Mp4);
        vm.GetJob(vm.Items[1].JobId)!.Encoding.Container.Should().Be(ContainerFormat.WebM);
    }

    [Fact]
    public async Task SetJobEncoding_UnknownJobId_DoesNotThrow()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);

        var act = () => vm.SetJobEncoding(Guid.NewGuid(), new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 });

        act.Should().NotThrow();
    }

    [Fact]
    public async Task SetJobEdit_NullEdit_ClearsHasEdit()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        var jobId = vm.Items[0].JobId;
        vm.SetJobEdit(jobId, new EditSettings { MuteAudio = true });

        vm.SetJobEdit(jobId, null);

        vm.Items[0].HasEdit.Should().BeFalse();
    }

    [Fact]
    public async Task JobItemViewModel_CanEdit_FalseOnceJobIsRunning()
    {
        var engine = new ControllableFakeConversionEngine();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
        vm.Configure(maxConcurrency: 1, maxSimultaneousGpuJobs: 1);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        vm.Items[0].CanEdit.Should().BeTrue();

        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);

        vm.Items[0].CanEdit.Should().BeFalse();

        engine.GateFor(vm.Items[0].JobId).TrySetResult();
        await startTask;
    }

    [Fact]
    public async Task AddFileAsync_OutputWouldEqualSourcePath_PicksADifferentOutputPath()
    {
        // FakeMediaProbe/FakeConversionEngine's naming convention ("<name>_converted<ext>") means
        // re-adding a file the app itself already produced from the SAME folder the output goes
        // to (the common default — output folder starts equal to wherever the user's files live)
        // would otherwise make the computed output path identical to the source path.
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);

        await vm.AddFileCommand.ExecuteAsync("C:\\Output\\clip_converted.mp4");

        var job = vm.GetJob(vm.Items[0].JobId)!;
        job.OutputFilePath.Should().NotBe(job.Source.FilePath, "overwriting the source with its own output is silent data loss");
    }

    [Fact]
    public async Task AddFileAsync_TwoSourcesWithSameBaseNameDifferentFolders_GetDistinctOutputPaths()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);

        await vm.AddFileCommand.ExecuteAsync("C:\\A\\holiday.mov");
        await vm.AddFileCommand.ExecuteAsync("C:\\B\\holiday.mp4");

        var firstOutput = vm.GetJob(vm.Items[0].JobId)!.OutputFilePath;
        var secondOutput = vm.GetJob(vm.Items[1].JobId)!.OutputFilePath;
        firstOutput.Should().NotBe(secondOutput, "the second job must not silently overwrite the first job's completed output");
    }

    [Fact]
    public async Task AddFileAsync_OutputPathAlreadyExistsOnDisk_PicksADifferentOutputPath()
    {
        var outputFolder = Path.Combine(Path.GetTempPath(), $"apriconverter-collision-test-{Guid.NewGuid()}");
        Directory.CreateDirectory(outputFolder);
        var existingOutputPath = Path.Combine(outputFolder, "video_converted.mp4");
        File.WriteAllBytes(existingOutputPath, new byte[] { 1 });
        try
        {
            var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = outputFolder };
            var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);

            await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

            var job = vm.GetJob(vm.Items[0].JobId)!;
            job.OutputFilePath.Should().NotBe(existingOutputPath);
            job.OutputFilePath.Should().Be(Path.Combine(outputFolder, "video_converted (1).mp4"));
        }
        finally
        {
            Directory.Delete(outputFolder, recursive: true);
        }
    }

    [Fact]
    public async Task RunJobAsync_ResyncDoesNotTreatAJobAsCollidingWithItself()
    {
        // The resync in RunJobAsync recomputes the output path for the SAME job on every run —
        // without excluding the job's own previous path from the collision check, it would keep
        // appending a new " (N)" suffix on every resync instead of keeping a stable path.
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        var pathAfterAdd = vm.GetJob(jobId)!.OutputFilePath;

        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.GetJob(jobId)!.OutputFilePath.Should().Be(pathAfterAdd);
    }

    [Fact]
    public async Task RunJobAsync_Cancelled_DeletesThePartialOutputFile()
    {
        var outputFolder = Path.Combine(Path.GetTempPath(), $"apriconverter-cancel-partial-test-{Guid.NewGuid()}");
        Directory.CreateDirectory(outputFolder);
        try
        {
            var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = outputFolder };
            var engine = new ControllableFakeConversionEngine();
            var vm = new QueueViewModel(new FakeMediaProbe(), engine, outputSettings);
            await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
            var jobId = vm.Items[0].JobId;

            var startTask = vm.StartQueueCommand.ExecuteAsync(null);
            await Task.Delay(20); // let RunJobAsync's synchronous prologue (incl. the resync) run
            var outputPath = vm.GetJob(jobId)!.OutputFilePath; // the path AFTER resync, matching what a real run would actually write to
            File.WriteAllBytes(outputPath, new byte[] { 1, 2, 3 }); // simulates ffmpeg's partial write

            vm.CancelJobCommand.Execute(jobId);
            engine.GateFor(jobId).TrySetCanceled();
            await startTask;
            // CancelJob sets Status=Cancelled SYNCHRONOUSLY (before cts.Cancel() even runs), so
            // WaitForTerminalStatusAsync's "status is no longer Running/Queued" check would pass
            // immediately — before RunJobAsync's async catch block actually gets to delete the
            // file. Give that async cleanup a moment to actually run.
            await Task.Delay(50);

            File.Exists(outputPath).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(outputFolder, recursive: true);
        }
    }

    [Fact]
    public async Task AddFileAsync_WithThumbnailService_SetsThumbnailPathOnceGenerated()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var thumbnailService = new FakeThumbnailServiceForQueueTests();
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, thumbnailService: thumbnailService);

        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        for (var i = 0; i < 50 && vm.Items[0].ThumbnailPath is null; i++)
            await Task.Delay(10);

        vm.Items[0].ThumbnailPath.Should().NotBeNull();
        File.Exists(vm.Items[0].ThumbnailPath).Should().BeTrue();
        thumbnailService.RequestedSourcePaths.Should().ContainSingle().Which.Should().Be("C:\\video.mp4");

        if (vm.Items[0].ThumbnailPath is string path && File.Exists(path)) File.Delete(path);
    }

    [Fact]
    public async Task AddFileAsync_WithoutThumbnailService_DoesNotThrowAndThumbnailPathStaysNull()
    {
        var vm = MakeViewModel(); // no thumbnailService argument — the default null must be safe

        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        vm.Items[0].ThumbnailPath.Should().BeNull();
    }

    [Fact]
    public async Task AddFileAsync_ThumbnailServiceThrows_DoesNotFailTheAddOrCrash()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var thumbnailService = new FakeThumbnailServiceForQueueTests { ShouldThrow = true };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings, thumbnailService: thumbnailService);

        var act = async () => await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");

        await act.Should().NotThrowAsync();
        vm.Items[0].ThumbnailPath.Should().BeNull();
    }

    [Fact]
    public async Task ResumeAllAsync_MovesEveryPausedJobOutOfPausedStatusAndClearsIsQueuePaused()
    {
        // Before this fix, "Pause all" was a one-way door: nothing in the UI ever bound
        // ResumeJobCommand, so every paused job sat stuck forever. This proves the queue-level
        // ResumeAllAsync actually gets every paused job moving again (the fake conversion
        // engine's gate is keyed by job Guid and stays canceled once tripped, so a full second
        // successful run isn't observable through it here — the property under test is that
        // nothing is left in Paused status and the queue-paused flag clears, not which exact
        // status the resumed run lands in).
        var engine = new ControllableFakeConversionEngine();
        var vm = MakeViewModel(engine);
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        var startTask = vm.StartQueueCommand.ExecuteAsync(null);
        await Task.Delay(20);
        vm.PauseAllCommand.Execute(null);
        engine.GateFor(jobId).TrySetCanceled();
        await startTask;
        await Task.Delay(20);
        vm.Items[0].Status.Should().Be(JobStatus.Paused);
        vm.IsQueuePaused.Should().BeTrue();

        await vm.ResumeAllCommand.ExecuteAsync(null);

        vm.IsQueuePaused.Should().BeFalse();
        vm.Items[0].Status.Should().NotBe(JobStatus.Paused);
    }

    [Fact]
    public async Task RunJobAsync_JobWithEncodingOverride_KeepsOverriddenEncodingThroughTheRun()
    {
        var vm = MakeViewModel();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;
        var overriddenEncoding = new EncodingSettings
        {
            Container = ContainerFormat.Mkv, VideoCodec = VideoCodec.H265, AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 9000, AudioBitrateKbps = 192
        };

        vm.SetJobEncoding(jobId, overriddenEncoding);
        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.GetJob(jobId)!.Encoding.Container.Should().Be(ContainerFormat.Mkv);
        vm.GetJob(jobId)!.Encoding.VideoBitrateKbps.Should().Be(9000);
    }

    [Fact]
    public async Task RunJobAsync_JobWithoutEncodingOverride_StillPicksUpLaterGlobalSettingsChanges()
    {
        // Regression guard for the Phase 1 behavior this fix must NOT break: a job added before
        // a global settings change still reflects that change when it actually starts running.
        var (vm, outputSettings) = MakeViewModelWithSettings();
        await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
        var jobId = vm.Items[0].JobId;

        outputSettings.Container = ContainerFormat.WebM;
        await vm.StartQueueCommand.ExecuteAsync(null);
        await WaitForTerminalStatusAsync(vm.Items[0]);

        vm.GetJob(jobId)!.Encoding.Container.Should().Be(ContainerFormat.WebM);
    }

    [Fact]
    public async Task RemoveJob_JobHasAThumbnail_DeletesTheThumbnailFile()
    {
        var thumbnailPath = Path.Combine(Path.GetTempPath(), $"apriconverter-removetest-thumb-{Guid.NewGuid()}.jpg");
        File.WriteAllBytes(thumbnailPath, new byte[] { 1 });
        try
        {
            var vm = MakeViewModel();
            await vm.AddFileCommand.ExecuteAsync("C:\\video.mp4");
            var jobId = vm.Items[0].JobId;
            vm.Items[0].ThumbnailPath = thumbnailPath; // simulate the fire-and-forget generation having already completed

            vm.RemoveJobCommand.Execute(jobId);

            File.Exists(thumbnailPath).Should().BeFalse();
        }
        finally
        {
            if (File.Exists(thumbnailPath)) File.Delete(thumbnailPath);
        }
    }
}
