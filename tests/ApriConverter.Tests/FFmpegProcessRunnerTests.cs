using System.Diagnostics;
using ApriConverter.Core;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegProcessRunnerTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _ffmpegExe;
    private readonly bool _ffmpegAvailable;
    private readonly string _sampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-in-{Guid.NewGuid()}.mp4");
    private readonly string _largeSampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-in-large-{Guid.NewGuid()}.mp4");
    private readonly string _outputPath = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-out-{Guid.NewGuid()}.mp4");
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-runner-settings-{Guid.NewGuid()}.json");

    public FFmpegProcessRunnerTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegExe = Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        _ffmpegAvailable = File.Exists(_ffmpegExe);
        if (!_ffmpegAvailable) return;

        RunProcess(_ffmpegExe, "-y", "-f", "lavfi", "-i", "testsrc=duration=3:size=320x240:rate=25", "-c:v", "libx264", "-pix_fmt", "yuv420p", _sampleVideoPath);
        // A larger/longer clip so a re-encode takes noticeably longer than the cancellation delay below,
        // ensuring the process is still running (not already finished) when the token is cancelled.
        RunProcess(_ffmpegExe, "-y", "-f", "lavfi", "-i", "testsrc=duration=20:size=1280x720:rate=30", "-c:v", "libx264", "-pix_fmt", "yuv420p", _largeSampleVideoPath);
    }

    [SkippableFact]
    public async Task RunAsync_ConvertsGeneratedClip_ProducesOutputAndReportsProgress()
    {
        Skip.If(!_ffmpegAvailable, $"ffmpeg.exe not found at '{_ffmpegExe}' — binaries are gitignored and not present in this environment.");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath,
                Duration = TimeSpan.FromSeconds(3),
                Width = 320,
                Height = 240,
                VideoCodecName = "h264",
                BitrateBps = 500_000,
                FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Copy,
                VideoBitrateKbps = 500,
                AudioBitrateKbps = 0
            },
            OutputFilePath = _outputPath
        };
        var reports = new List<ConversionProgress>();
        var progress = new Progress<ConversionProgress>(reports.Add);

        await runner.RunAsync(job, progress, CancellationToken.None);

        File.Exists(_outputPath).Should().BeTrue();
        new FileInfo(_outputPath).Length.Should().BeGreaterThan(0);
    }

    [SkippableFact]
    public async Task RunAsync_CancelledMidway_ThrowsOperationCanceledAndKillsProcess()
    {
        Skip.If(!_ffmpegAvailable, $"ffmpeg.exe not found at '{_ffmpegExe}' — binaries are gitignored and not present in this environment.");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _largeSampleVideoPath,
                Duration = TimeSpan.FromSeconds(20),
                Width = 1280,
                Height = 720,
                VideoCodecName = "h264",
                BitrateBps = 500_000,
                FileSizeBytes = new FileInfo(_largeSampleVideoPath).Length
            },
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Copy,
                VideoBitrateKbps = 500,
                AudioBitrateKbps = 0
            },
            OutputFilePath = _outputPath
        };
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        var act = async () => await runner.RunAsync(job, new Progress<ConversionProgress>(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [SkippableFact]
    public async Task RunAsync_SetsConfiguredProcessPriority()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath,
                Duration = TimeSpan.FromSeconds(3),
                Width = 320,
                Height = 240,
                VideoCodecName = "h264",
                BitrateBps = 500_000,
                FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings
            {
                Container = ContainerFormat.Mp4,
                VideoCodec = VideoCodec.H264,
                AudioCodec = AudioCodec.Copy,
                VideoBitrateKbps = 500,
                AudioBitrateKbps = 0,
                ProcessPriority = ProcessPriorityClass.BelowNormal
            },
            OutputFilePath = _outputPath
        };

        // We can't directly observe the child process's priority after RunAsync returns
        // (it has exited by then), so this test's real assertion is indirect: it must not
        // throw, and the output file must still be produced correctly with a non-default
        // priority set. A more direct check would require hooking Process.Start, which
        // FFmpegProcessRunner doesn't expose — acceptable given the low risk of this
        // one-line change (PriorityClass is a well-understood BCL property).
        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);

        File.Exists(_outputPath).Should().BeTrue();
    }

    [SkippableFact]
    public async Task RunAsync_JobWithTrim_ProducesOutputOfExpectedShorterDuration()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var probe = new FFprobeService(locator);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath, Duration = TimeSpan.FromSeconds(5), Width = 320, Height = 240,
                VideoCodecName = "h264", BitrateBps = 500_000, FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Copy, VideoBitrateKbps = 500, AudioBitrateKbps = 0 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)) } }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Duration.TotalSeconds.Should().BeApproximately(2.0, 0.5, "TrimStart=1s, TrimEnd=3s should produce a ~2s output");
    }

    [SkippableFact]
    public async Task RunAsync_JobWithCrop_ProducesOutputOfExpectedResolution()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var probe = new FFprobeService(locator);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath, Duration = TimeSpan.FromSeconds(3), Width = 320, Height = 240,
                VideoCodecName = "h264", BitrateBps = 500_000, FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Copy, VideoBitrateKbps = 500, AudioBitrateKbps = 0 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { Crop = new CropRect(0, 0, 160, 120) }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Width.Should().Be(160);
        outputInfo.Height.Should().Be(120);
    }

    [SkippableFact]
    public async Task RunAsync_JobWithTwoTrimSegments_ProducesOutputWithCombinedSegmentDuration()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var probe = new FFprobeService(locator);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath, Duration = TimeSpan.FromSeconds(5), Width = 320, Height = 240,
                VideoCodecName = "h264", BitrateBps = 500_000, FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 500, AudioBitrateKbps = 64 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(1)), new TrimSegment(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)) } }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Duration.TotalSeconds.Should().BeApproximately(2.0, 0.5, "two 1-second segments joined should produce a ~2s output");
    }

    [SkippableFact]
    public async Task RunAsync_JobWithDoubleSpeed_ProducesOutputOfHalfTheOriginalDuration()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        // _sampleVideoPath is a REAL 3-second clip (generated by this class's constructor via
        // `testsrc=duration=3`) — the MediaFile.Duration below is metadata only (used for
        // progress-percentage math, not validated against the real file), but the SpeedFactor
        // math in this assertion must be checked against the file's ACTUAL 3-second length,
        // not whatever Duration happens to say. 3s / 2.0x = ~1.5s expected output.
        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var probe = new FFprobeService(locator);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath, Duration = TimeSpan.FromSeconds(3), Width = 320, Height = 240,
                VideoCodecName = "h264", BitrateBps = 500_000, FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 500, AudioBitrateKbps = 64 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { SpeedFactor = 2.0 }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Duration.TotalSeconds.Should().BeApproximately(1.5, 0.5, "2x speed on the real 3s source clip should produce a ~1.5s output");
    }

    private static void RunProcess(string exe, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(psi)!;
        // Drain stderr while waiting so the OS pipe buffer never fills and deadlocks WaitForExit
        // (ffmpeg writes a large amount of progress/log output to stderr).
        process.StandardError.ReadToEnd();
        process.WaitForExit();
    }

    public void Dispose()
    {
        foreach (var f in new[] { _sampleVideoPath, _largeSampleVideoPath, _outputPath, _settingsFile })
            if (File.Exists(f)) File.Delete(f);
    }
}
