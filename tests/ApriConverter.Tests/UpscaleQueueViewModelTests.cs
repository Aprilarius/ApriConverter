using ApriConverter.App.Resources;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class UpscaleQueueViewModelTests
{
    private static UpscaleQueueViewModel MakeViewModel(FakeVideo2xService service, string outputFolder, bool gpuAvailable = true)
    {
        service.IsAvailableResult = gpuAvailable;
        var capabilities = new Video2xCapabilities();
        capabilities.DetectAsync(service).GetAwaiter().GetResult();
        var vm = new UpscaleQueueViewModel(service, capabilities) { OutputFolder = outputFolder };
        return vm;
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"apriconverter-upscale-vm-tests-{Guid.NewGuid()}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        condition().Should().BeTrue("condition should become true within the timeout");
    }

    [Fact]
    public void ShowNoGpuState_GpuUnavailable_IsTrue()
    {
        var vm = MakeViewModel(new FakeVideo2xService(), CreateTempDir(), gpuAvailable: false);

        vm.ShowNoGpuState.Should().BeTrue();
        vm.ShowEmptyState.Should().BeFalse();
    }

    [Fact]
    public void NoGpuMessage_BinaryMissing_ReturnsNotFoundText()
    {
        // The "No such GPU was found" message is wrong when the real cause is a missing/quarantined
        // video2x binary — NoGpuMessage should swap to the not-found text in that case instead.
        var service = new FakeVideo2xService { IsAvailableResult = false, BinaryPresentResult = false };
        var capabilities = new Video2xCapabilities();
        capabilities.DetectAsync(service).GetAwaiter().GetResult();
        var vm = new UpscaleQueueViewModel(service, capabilities) { OutputFolder = CreateTempDir() };

        vm.IsBinaryMissing.Should().BeTrue();
        vm.NoGpuMessage.Should().Be(Strings.Upscale_NotFoundError);
    }

    [Fact]
    public void ShowCheckingGpu_BeforeDetectAsyncCompletes_IsTrueAndOtherStatesAreFalse()
    {
        // Detection is an async probe that spawns a process and can take a few seconds cold —
        // until it completes at least once, the VM should report "still checking", not a
        // confidently wrong no-GPU or empty state.
        var service = new FakeVideo2xService();
        var capabilities = new Video2xCapabilities(); // DetectAsync deliberately not called
        var vm = new UpscaleQueueViewModel(service, capabilities) { OutputFolder = CreateTempDir() };

        vm.ShowCheckingGpu.Should().BeTrue();
        vm.ShowNoGpuState.Should().BeFalse();
        vm.ShowEmptyState.Should().BeFalse();
    }

    [Fact]
    public void ShowEmptyState_GpuAvailable_NoItems_IsTrue()
    {
        var vm = MakeViewModel(new FakeVideo2xService(), CreateTempDir(), gpuAvailable: true);

        vm.ShowEmptyState.Should().BeTrue();
        vm.ShowNoGpuState.Should().BeFalse();
    }

    [Fact]
    public async Task AddFileAsync_AddsOneJobWithMp4OutputRegardlessOfSourceExtension()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.webm");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);

        await vm.AddFileAsync(sourceFile);

        vm.Items.Should().ContainSingle();
        vm.Items[0].OutputFilePath.Should().EndWith(".mp4");
    }

    [Fact]
    public async Task AddFileAsync_TwoFilesWithSameName_GetsUniqueOutputPaths()
    {
        var tempDir = CreateTempDir();
        var subDirA = Path.Combine(tempDir, "a"); Directory.CreateDirectory(subDirA);
        var subDirB = Path.Combine(tempDir, "b"); Directory.CreateDirectory(subDirB);
        var fileA = Path.Combine(subDirA, "clip.mp4"); File.WriteAllBytes(fileA, new byte[] { 1 });
        var fileB = Path.Combine(subDirB, "clip.mp4"); File.WriteAllBytes(fileB, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);

        await vm.AddFileAsync(fileA);
        await vm.AddFileAsync(fileB);

        vm.Items[0].OutputFilePath.Should().NotBe(vm.Items[1].OutputFilePath);
    }

    [Fact]
    public async Task StartQueueAsync_JobSucceeds_MarksCompletedAndKeepsProgressScreenUntilAcknowledged()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Completed);

        vm.Items[0].IsFinishedSuccessfully.Should().BeTrue();
        vm.ShowProgressScreen.Should().BeTrue();

        vm.AcknowledgeBatchFinished();
        vm.ShowProgressScreen.Should().BeFalse();
    }

    [Fact]
    public async Task StartQueueAsync_UpscaleThrows_MarksJobFailedWithErrorMessage()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var service = new FakeVideo2xService { ThrowOnUpscale = new Video2xUpscaleException("boom") };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Failed);

        vm.Items[0].IsFinishedWithError.Should().BeTrue();
        vm.Items[0].ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task CancelJob_UnknownJobId_DoesNotThrow()
    {
        // Regression guard: QueueViewModel.CancelJob was found and fixed this session for the
        // exact same class of bug (an ungated .First() throwing on a stale id) — don't
        // reintroduce it here.
        var vm = MakeViewModel(new FakeVideo2xService(), CreateTempDir());

        var act = () => vm.CancelJob(Guid.NewGuid());

        await Task.CompletedTask;
        act.Should().NotThrow();
    }

    [Fact]
    public async Task CancelJob_RunningJob_MarksCancelledAndStopsTheUpscale()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var block = new TaskCompletionSource<bool>();
        var service = new FakeVideo2xService { BlockUpscaleUntil = block };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Running);

        vm.CancelJob(vm.Items[0].JobId);
        await WaitUntilAsync(() => vm.Items[0].Status == JobStatus.Cancelled);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public async Task RemoveJob_QueuedJob_RemovesFromItems()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);
        await vm.AddFileAsync(sourceFile);
        var jobId = vm.Items[0].JobId;

        vm.RemoveJob(jobId);

        vm.Items.Should().BeEmpty();
        vm.HasItems.Should().BeFalse();
    }

    [Fact]
    public async Task StartQueueAsync_ProgressReport_PropagatesFpsAndEtaToTheQueueItem()
    {
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var block = new TaskCompletionSource<bool>();
        var service = new FakeVideo2xService
        {
            BlockUpscaleUntil = block,
            ProgressToReportBeforeCompleting = new UpscaleProgress(45, 9, 20, 24.5, TimeSpan.FromSeconds(30))
        };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddFileAsync(sourceFile);

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items[0].Fps == 24.5);

        vm.Items[0].Eta.Should().Be(TimeSpan.FromSeconds(30));

        block.TrySetResult(true);
    }

    [Fact]
    public async Task StartQueueAsync_ThreeJobsQueued_OnlyOneRunsAtATime()
    {
        // Upscale's concurrency is hardcoded to 1 (RealESRGAN is too GPU-memory-heavy for
        // parallel jobs) and is never configurable from Settings, unlike Convert/Compress/Download.
        var tempDir = CreateTempDir();
        var block = new TaskCompletionSource<bool>();
        var service = new FakeVideo2xService { BlockUpscaleUntil = block };
        var vm = MakeViewModel(service, tempDir);
        for (var i = 0; i < 3; i++)
        {
            var sourceFile = Path.Combine(tempDir, $"clip{i}.mp4");
            File.WriteAllBytes(sourceFile, new byte[] { 1 });
            await vm.AddFileAsync(sourceFile);
        }

        await vm.StartQueueAsync();
        await WaitUntilAsync(() => vm.Items.Count(i => i.Status == JobStatus.Running) == 1);

        vm.Items.Count(i => i.Status == JobStatus.Running).Should().Be(1);

        block.TrySetResult(true); // release the blocked job for cleanliness
    }

    [Fact]
    public async Task AddFileAsync_SourceFileDoesNotExist_DoesNotQueueJob()
    {
        // Audit finding: a path that vanished between the file dialog closing and this call (or
        // any future caller that doesn't itself verify existence, e.g. drag-and-drop) must never
        // be queued — it would sit until StartQueueAsync spawns video2x only to fail immediately.
        var tempDir = CreateTempDir();
        var missingFile = Path.Combine(tempDir, "does-not-exist.mp4");
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);

        await vm.AddFileAsync(missingFile);

        vm.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddFileAsync_OutputFolderEqualsSourceFolder_NeverProducesOutputPathEqualToSource()
    {
        // Defense-in-depth check matching QueueViewModel.IsOutputPathTaken: the "_upscaled" suffix
        // already makes source == output impossible today by construction, but the explicit guard
        // must hold even if that naming scheme changes later.
        var tempDir = CreateTempDir();
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var vm = MakeViewModel(new FakeVideo2xService(), tempDir);

        await vm.AddFileAsync(sourceFile);

        vm.Items[0].OutputFilePath.Should().NotBe(Path.GetFullPath(sourceFile));
    }
}
