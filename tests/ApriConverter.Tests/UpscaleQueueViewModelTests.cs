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
}
