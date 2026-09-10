using System.IO;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeSettingsStoreForHistoryTests : ISettingsStore
{
    public AppSettings CurrentSettings { get; set; } = new();
    public AppSettings Load() => CurrentSettings;
    public void Save(AppSettings settings) => CurrentSettings = settings;
}

file sealed class FakeMediaProbeForHistoryTests : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath, Duration = TimeSpan.FromSeconds(20), Width = 1920, Height = 1080,
            VideoCodecName = "h264", BitrateBps = 4_000_000, FileSizeBytes = 10_000_000
        });
}

file sealed class FakeConversionEngineForHistoryTests : IConversionEngine
{
    public bool ThrowError { get; set; }

    /// <summary>When set, RunAsync writes this many bytes to job.OutputFilePath before
    /// completing — standing in for whatever ffmpeg would actually have produced, so History's
    /// "record the real output size" behavior has something real to measure.</summary>
    public int? WriteOutputBytes { get; set; }

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        await Task.Delay(1, cancellationToken);
        if (ThrowError) throw new ApriConverter.Core.Exceptions.FFmpegConversionException("boom");
        if (WriteOutputBytes is int count)
            File.WriteAllBytes(job.OutputFilePath, new byte[count]);
        progress.Report(new ConversionProgress(100, TimeSpan.Zero, 30, 1.0, TimeSpan.Zero));
    }
}

public class HistoryViewModelTests
{
    [Fact]
    public void FilteredEntries_EmptySearchText_ReturnsAllEntries()
    {
        var vm = new HistoryViewModel();
        vm.Entries.Add(new HistoryEntry("a.mp4", "MP4", 1000, true, DateTime.Now, "C:\\out\\a.mp4"));
        vm.Entries.Add(new HistoryEntry("b.mp4", "MP4", 2000, true, DateTime.Now, "C:\\out\\b.mp4"));

        vm.FilteredEntries.Should().HaveCount(2);
    }

    [Fact]
    public void FilteredEntries_SearchTextMatchesSubstring_ReturnsOnlyMatchingEntries()
    {
        var vm = new HistoryViewModel();
        vm.Entries.Add(new HistoryEntry("vacation-clip.mp4", "MP4", 1000, true, DateTime.Now, "C:\\out\\vacation-clip.mp4"));
        vm.Entries.Add(new HistoryEntry("podcast-ep14.mp3", "MP3", 2000, true, DateTime.Now, "C:\\out\\podcast-ep14.mp3"));

        vm.SearchText = "podcast";

        vm.FilteredEntries.Should().ContainSingle().Which.FileName.Should().Be("podcast-ep14.mp3");
    }

    [Fact]
    public void FilteredEntries_SearchTextIsCaseInsensitive()
    {
        var vm = new HistoryViewModel();
        vm.Entries.Add(new HistoryEntry("Vacation-Clip.mp4", "MP4", 1000, true, DateTime.Now, "C:\\out\\Vacation-Clip.mp4"));

        vm.SearchText = "VACATION";

        vm.FilteredEntries.Should().ContainSingle();
    }

    [Fact]
    public void FilteredEntries_NoMatch_ReturnsEmpty()
    {
        var vm = new HistoryViewModel();
        vm.Entries.Add(new HistoryEntry("a.mp4", "MP4", 1000, true, DateTime.Now, "C:\\out\\a.mp4"));

        vm.SearchText = "zzz-no-match";

        vm.FilteredEntries.Should().BeEmpty();
    }

    [Fact]
    public void TrackQueue_SuccessfulJob_RecordsSucceededEntryWithOutputPath()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForHistoryTests()) { OutputFolder = "C:\\Output" };
        var queue = new QueueViewModel(new FakeMediaProbeForHistoryTests(), new FakeConversionEngineForHistoryTests(), outputSettings);
        var history = new HistoryViewModel();
        history.TrackQueue(queue);

        queue.AddFileCommand.Execute("C:\\a.mp4");
        queue.StartQueueCommand.Execute(null);

        SpinWaitForEntry(history);

        history.Entries.Should().ContainSingle();
        history.Entries[0].Succeeded.Should().BeTrue();
        history.Entries[0].OutputFilePath.Should().Be(queue.GetJob(queue.Items[0].JobId)!.OutputFilePath);
    }

    [Fact]
    public void TrackQueue_FailedJob_RecordsUnsucceededEntry()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForHistoryTests()) { OutputFolder = "C:\\Output" };
        var queue = new QueueViewModel(new FakeMediaProbeForHistoryTests(), new FakeConversionEngineForHistoryTests { ThrowError = true }, outputSettings);
        var history = new HistoryViewModel();
        history.TrackQueue(queue);

        queue.AddFileCommand.Execute("C:\\a.mp4");
        queue.StartQueueCommand.Execute(null);

        SpinWaitForEntry(history);

        history.Entries.Should().ContainSingle();
        history.Entries[0].Succeeded.Should().BeFalse();
    }

    [Fact]
    public void TrackQueue_FailedJob_CapturesErrorMessageForDisplay()
    {
        // Previously HistoryEntry had no ErrorMessage field at all — a failed job's "Failed" tag
        // in History carried no indication of why, unlike the same tag everywhere else in the app.
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForHistoryTests()) { OutputFolder = "C:\\Output" };
        var queue = new QueueViewModel(new FakeMediaProbeForHistoryTests(), new FakeConversionEngineForHistoryTests { ThrowError = true }, outputSettings);
        var history = new HistoryViewModel();
        history.TrackQueue(queue);

        queue.AddFileCommand.Execute("C:\\a.mp4");
        queue.StartQueueCommand.Execute(null);

        SpinWaitForEntry(history);

        history.Entries[0].ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void TrackQueue_SuccessfulJob_RecordsTheActualOutputFileSize_NotTheSourceSize()
    {
        // Previously this recorded item.SourceSizeBytes — for Compress specifically (the whole
        // point of which is a smaller file) every History row showed the size the file was
        // BEFORE compressing, making it impossible to tell whether compression did anything.
        var tempFolder = Path.Combine(Path.GetTempPath(), $"apriconverter-history-test-{Guid.NewGuid()}");
        Directory.CreateDirectory(tempFolder);
        try
        {
            var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForHistoryTests())
                { OutputFolder = tempFolder };
            var engine = new FakeConversionEngineForHistoryTests { WriteOutputBytes = 12_345 }; // far from the 10_000_000-byte source
            var queue = new QueueViewModel(new FakeMediaProbeForHistoryTests(), engine, outputSettings);
            var history = new HistoryViewModel();
            history.TrackQueue(queue);
            queue.AddFileCommand.Execute("C:\\a.mp4");

            queue.StartQueueCommand.Execute(null);
            SpinWaitForEntry(history);

            history.Entries[0].SizeBytes.Should().Be(12_345);
        }
        finally
        {
            if (Directory.Exists(tempFolder)) Directory.Delete(tempFolder, recursive: true);
        }
    }

    [Fact]
    public void TrackQueue_SuccessfulJob_OutputFileMissing_FallsBackToSourceSize()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForHistoryTests()) { OutputFolder = "C:\\Output" };
        var queue = new QueueViewModel(new FakeMediaProbeForHistoryTests(), new FakeConversionEngineForHistoryTests(), outputSettings);
        var history = new HistoryViewModel();
        history.TrackQueue(queue);

        queue.AddFileCommand.Execute("C:\\a.mp4");
        queue.StartQueueCommand.Execute(null);
        SpinWaitForEntry(history);

        // FakeConversionEngineForHistoryTests never actually writes a file at OutputFilePath.
        history.Entries[0].SizeBytes.Should().Be(10_000_000);
    }

    private static void SpinWaitForEntry(HistoryViewModel history)
    {
        for (var i = 0; i < 200 && history.Entries.Count == 0; i++)
            Thread.Sleep(10);
    }

    [Fact]
    public void OpenOutputFolderCommand_FileExists_InvokesRevealInExplorer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"apriconverter-history-test-{Guid.NewGuid()}.mp4");
        File.WriteAllBytes(path, new byte[] { 1 });
        try
        {
            string? revealed = null;
            var vm = new HistoryViewModel(p => revealed = p);
            var entry = new HistoryEntry("a.mp4", "MP4", 1000, true, DateTime.Now, path);

            vm.OpenOutputFolderCommand.Execute(entry);

            revealed.Should().Be(path);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void OpenOutputFolderCommand_FileMissing_DoesNotInvokeRevealInExplorer()
    {
        string? revealed = null;
        var vm = new HistoryViewModel(p => revealed = p);
        var entry = new HistoryEntry("a.mp4", "MP4", 1000, true, DateTime.Now, "C:\\definitely\\does\\not\\exist.mp4");

        vm.OpenOutputFolderCommand.Execute(entry);

        revealed.Should().BeNull();
    }

    [Fact]
    public async Task TrackDownloadQueue_SuccessfulDownload_RecordsAnEntry()
    {
        // Regression test: DownloadQueueViewModel previously had no JobFinished event at all, and
        // nothing ever called a method like this — a finished download never appeared in History
        // no matter how many videos were downloaded.
        var tempDir = Path.Combine(Path.GetTempPath(), $"apriconverter-history-download-test-{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);
        var service = new ControllableYtDlpService();
        var download = new DownloadQueueViewModel(service) { OutputFolder = tempDir };
        download.Configure(1);
        var history = new HistoryViewModel();
        history.TrackDownloadQueue(download);

        await download.AddUrlAsync("https://www.youtube.com/watch?v=abc");
        await download.StartQueueAsync();
        await WaitUntilAsync(() => download.Items[0].Status == JobStatus.Completed);

        history.Entries.Should().ContainSingle();
        history.Entries[0].FileName.Should().Be(download.Items[0].Title);
        history.Entries[0].Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task TrackUpscaleQueue_SuccessfulUpscale_RecordsAnEntry()
    {
        // Test gap found in code review: TrackUpscaleQueue existed from the Upscale feature's
        // very first commit, but nothing verified the JobFinished -> History wiring actually
        // works end-to-end — only TrackDownloadQueue had this coverage.
        var tempDir = Path.Combine(Path.GetTempPath(), $"apriconverter-history-upscale-test-{Guid.NewGuid()}");
        Directory.CreateDirectory(tempDir);
        var sourceFile = Path.Combine(tempDir, "clip.mp4");
        File.WriteAllBytes(sourceFile, new byte[] { 1 });
        var service = new FakeVideo2xService();
        var capabilities = new Video2xCapabilities();
        await capabilities.DetectAsync(service);
        var upscale = new UpscaleQueueViewModel(service, capabilities) { OutputFolder = tempDir };
        var history = new HistoryViewModel();
        history.TrackUpscaleQueue(upscale);

        await upscale.AddFileAsync(sourceFile);
        await upscale.StartQueueAsync();
        await WaitUntilAsync(() => upscale.Items[0].Status == JobStatus.Completed);

        history.Entries.Should().ContainSingle();
        history.Entries[0].FileName.Should().Be(upscale.Items[0].FileName);
        history.Entries[0].Succeeded.Should().BeTrue();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        condition().Should().BeTrue("condition should become true within the timeout");
    }
}
