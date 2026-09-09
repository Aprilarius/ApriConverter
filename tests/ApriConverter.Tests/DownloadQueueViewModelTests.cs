using ApriConverter.App.ViewModels;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

internal sealed class ControllableYtDlpService : IYtDlpService
{
    public VideoInfo InfoToReturn { get; set; } = new("Fake Video", TimeSpan.FromSeconds(30), null, false, Array.Empty<PlaylistEntry>());
    public Exception? ThrowOnFetch { get; set; }
    public Exception? ThrowOnDownload { get; set; }
    public List<DownloadJob> DownloadedJobs { get; } = new();
    public TaskCompletionSource<bool>? BlockDownloadUntil { get; set; }

    public Task<VideoInfo> FetchInfoAsync(string url, CancellationToken cancellationToken = default)
    {
        if (ThrowOnFetch is not null) throw ThrowOnFetch;
        return Task.FromResult(InfoToReturn);
    }

    public DownloadProgress? ProgressToReportBeforeCompleting { get; set; }

    public async Task DownloadAsync(DownloadJob job, IProgress<DownloadProgress> progress, CancellationToken cancellationToken = default)
    {
        DownloadedJobs.Add(job);
        if (ThrowOnDownload is not null) throw ThrowOnDownload;
        if (ProgressToReportBeforeCompleting is not null)
            progress.Report(ProgressToReportBeforeCompleting);
        if (BlockDownloadUntil is not null)
        {
            using var registration = cancellationToken.Register(() => BlockDownloadUntil.TrySetCanceled(cancellationToken));
            await BlockDownloadUntil.Task;
        }
        progress.Report(new DownloadProgress(100, 1000, 1000, 0, TimeSpan.Zero));
    }
}

public class DownloadQueueViewModelTests
{
    private static DownloadQueueViewModel MakeViewModel(ControllableYtDlpService service, string outputFolder)
    {
        var vm = new DownloadQueueViewModel(service) { OutputFolder = outputFolder };
        vm.Configure(1);
        return vm;
    }

    [Fact]
    public async Task AddUrlAsync_SingleVideo_AddsOneJobWithFetchedTitle()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { InfoToReturn = new VideoInfo("My Video", TimeSpan.FromSeconds(10), null, false, Array.Empty<PlaylistEntry>()) };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items.Should().ContainSingle();
        vm.Items[0].Title.Should().Be("My Video");
        vm.HasItems.Should().BeTrue();
        vm.UrlInput.Should().BeEmpty();
    }

    [Fact]
    public async Task AddUrlAsync_Playlist_ExpandsIntoOneJobPerEntry()
    {
        var tempDir = CreateTempDir();
        var entries = new[]
        {
            new PlaylistEntry("https://www.youtube.com/watch?v=1", "Video One"),
            new PlaylistEntry("https://www.youtube.com/watch?v=2", "Video Two"),
            new PlaylistEntry("https://www.youtube.com/watch?v=3", "Video Three")
        };
        var service = new ControllableYtDlpService { InfoToReturn = new VideoInfo("Playlist", TimeSpan.Zero, null, true, entries) };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/playlist?list=xyz");

        vm.Items.Should().HaveCount(3);
        vm.Items.Select(i => i.Title).Should().BeEquivalentTo("Video One", "Video Two", "Video Three");
    }

    [Fact]
    public async Task AddUrlAsync_AudioOnlyFormat_OutputPathHasMp3Extension()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService();
        var vm = MakeViewModel(service, tempDir);
        vm.SelectedFormat = DownloadFormat.AudioOnly;

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items[0].OutputFilePath.Should().EndWith(".mp3");
    }

    [Fact]
    public async Task AddUrlAsync_VideoFormat_OutputPathHasMp4Extension()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService();
        var vm = MakeViewModel(service, tempDir);
        vm.SelectedFormat = DownloadFormat.Video;

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items[0].OutputFilePath.Should().EndWith(".mp4");
    }

    [Fact]
    public async Task AddUrlAsync_SingleVideo_PropagatesDurationToTheQueueItem()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { InfoToReturn = new VideoInfo("Timed Video", TimeSpan.FromSeconds(90), null, false, Array.Empty<PlaylistEntry>()) };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items[0].Duration.Should().Be(TimeSpan.FromSeconds(90));
    }

    [Fact]
    public async Task AddUrlAsync_PlaylistEntryWithoutDuration_DefaultsToZero()
    {
        var tempDir = CreateTempDir();
        var entries = new[] { new PlaylistEntry("https://www.youtube.com/watch?v=1", "No Duration Entry") };
        var service = new ControllableYtDlpService { InfoToReturn = new VideoInfo("Playlist", TimeSpan.Zero, null, true, entries) };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/playlist?list=xyz");

        vm.Items[0].Duration.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public async Task AddUrlAsync_NoThumbnailUrl_LeavesThumbnailPathNull()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { InfoToReturn = new VideoInfo("No Thumb", TimeSpan.Zero, null, false, Array.Empty<PlaylistEntry>()) };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items[0].ThumbnailPath.Should().BeNull();
    }

    [Fact]
    public async Task AddUrlAsync_TwoVideosWithSameTitle_GetsUniqueOutputPaths()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { InfoToReturn = new VideoInfo("Duplicate Title", TimeSpan.Zero, null, false, Array.Empty<PlaylistEntry>()) };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=1");
        await vm.AddUrlAsync("https://www.youtube.com/watch?v=2");

        vm.Items[0].OutputFilePath.Should().NotBe(vm.Items[1].OutputFilePath);
    }

    [Fact]
    public async Task AddUrlAsync_YtDlpNotFound_SetsFetchErrorAndAddsNoJob()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { ThrowOnFetch = new YtDlpNotFoundException() };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items.Should().BeEmpty();
        vm.FetchErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task AddUrlAsync_FetchFails_SetsFetchErrorAndAddsNoJob()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { ThrowOnFetch = new YtDlpDownloadException("boom") };
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        vm.Items.Should().BeEmpty();
        vm.FetchErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task AddUrlAsync_BlankUrl_DoesNothing()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService();
        var vm = MakeViewModel(service, tempDir);

        await vm.AddUrlAsync("   ");

        vm.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task StartQueueAsync_JobSucceeds_MarksCompletedAndShowsProgressScreenUntilAcknowledged()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService();
        var vm = MakeViewModel(service, tempDir);
        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        await vm.StartQueueAsync();
        await WaitUntil(() => vm.Items[0].Status == JobStatus.Completed);

        vm.Items[0].IsFinishedSuccessfully.Should().BeTrue();
        vm.ShowProgressScreen.Should().BeTrue();

        vm.AcknowledgeBatchFinished();
        vm.ShowProgressScreen.Should().BeFalse();
    }

    [Fact]
    public async Task StartQueueAsync_DownloadThrows_MarksJobFailedWithErrorMessage()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService { ThrowOnDownload = new YtDlpDownloadException("network error") };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        await vm.StartQueueAsync();
        await WaitUntil(() => vm.Items[0].Status == JobStatus.Failed);

        vm.Items[0].IsFinishedWithError.Should().BeTrue();
        vm.Items[0].ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task CancelJob_RunningJob_MarksCancelledAndStopsTheDownload()
    {
        var tempDir = CreateTempDir();
        var block = new TaskCompletionSource<bool>();
        var service = new ControllableYtDlpService { BlockDownloadUntil = block };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        await vm.StartQueueAsync();
        await WaitUntil(() => vm.Items[0].Status == JobStatus.Running);

        vm.CancelJob(vm.Items[0].JobId);
        await WaitUntil(() => vm.Items[0].Status == JobStatus.Cancelled);

        vm.Items[0].Status.Should().Be(JobStatus.Cancelled);
    }

    [Fact]
    public async Task StartQueueAsync_ProgressReport_PropagatesBytesAndSpeedToTheQueueItem()
    {
        var tempDir = CreateTempDir();
        var block = new TaskCompletionSource<bool>();
        var service = new ControllableYtDlpService
        {
            BlockDownloadUntil = block,
            ProgressToReportBeforeCompleting = new DownloadProgress(45, 12_000_000, 27_000_000, 3_000_000, TimeSpan.FromSeconds(30))
        };
        var vm = MakeViewModel(service, tempDir);
        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");

        await vm.StartQueueAsync();
        await WaitUntil(() => vm.Items[0].DownloadedBytes == 12_000_000);

        vm.Items[0].TotalBytes.Should().Be(27_000_000);
        vm.Items[0].SpeedBytesPerSecond.Should().Be(3_000_000);
        vm.Items[0].TransferStatsLabel.Should().NotBeEmpty();

        block.TrySetResult(true);
    }

    [Fact]
    public async Task RemoveJob_QueuedJob_RemovesFromItems()
    {
        var tempDir = CreateTempDir();
        var service = new ControllableYtDlpService();
        var vm = MakeViewModel(service, tempDir);
        await vm.AddUrlAsync("https://www.youtube.com/watch?v=abc");
        var jobId = vm.Items[0].JobId;

        vm.RemoveJob(jobId);

        vm.Items.Should().BeEmpty();
        vm.HasItems.Should().BeFalse();
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"apriconverter-download-vm-tests-{Guid.NewGuid()}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        condition().Should().BeTrue("condition should become true within the timeout");
    }
}
