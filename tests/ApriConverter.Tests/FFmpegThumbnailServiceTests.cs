using ApriConverter.Core;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegThumbnailServiceTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-thumb-{Guid.NewGuid()}.json");
    private readonly string _outputPath = Path.Combine(Path.GetTempPath(), $"apriconverter-thumb-{Guid.NewGuid()}.jpg");
    private readonly bool _ffmpegAvailable;
    private readonly string _sampleVideoPath;

    public FFmpegThumbnailServiceTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegAvailable = File.Exists(Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe"));
        _sampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-thumbsrc-{Guid.NewGuid()}.mp4");
    }

    [SkippableFact]
    public async Task GenerateThumbnailAsync_RealFFmpeg_ProducesNonEmptyJpegFile()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        // Generate a tiny 2-second source clip via ffmpeg's own testsrc so this test needs no
        // checked-in binary sample video, matching the pattern already used by FFmpegHardwareEncoderProbeTests.
        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var paths = locator.Locate()!;
        var generatePsi = new System.Diagnostics.ProcessStartInfo(paths.FFmpegExePath) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-y", "-f", "lavfi", "-i", "testsrc=duration=2:size=320x240:rate=25", _sampleVideoPath })
            generatePsi.ArgumentList.Add(arg);
        using (var generateProcess = System.Diagnostics.Process.Start(generatePsi)!)
            await generateProcess.WaitForExitAsync();

        var service = new FFmpegThumbnailService(locator);

        await service.GenerateThumbnailAsync(_sampleVideoPath, TimeSpan.FromSeconds(1), _outputPath);

        File.Exists(_outputPath).Should().BeTrue();
        new FileInfo(_outputPath).Length.Should().BeGreaterThan(0);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
        if (File.Exists(_outputPath)) File.Delete(_outputPath);
        if (File.Exists(_sampleVideoPath)) File.Delete(_sampleVideoPath);
    }
}
