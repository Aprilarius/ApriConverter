using ApriConverter.Core;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFprobeServiceIntegrationTests : IDisposable
{
    private readonly string _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    private readonly string _ffmpegExe;
    private readonly bool _ffmpegAvailable;
    private readonly string _sampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-sample-{Guid.NewGuid()}.mp4");
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-settings-{Guid.NewGuid()}.json");

    public FFprobeServiceIntegrationTests()
    {
        // Repo root is 3 levels above tests/ApriConverter.Tests/bin/Debug/net8.0
        _ffmpegExe = Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe");
        _ffmpegAvailable = File.Exists(_ffmpegExe);
        if (!_ffmpegAvailable) return;

        var psi = new System.Diagnostics.ProcessStartInfo(_ffmpegExe)
        {
            UseShellExecute = false,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "-y", "-f", "lavfi", "-i", "testsrc=duration=2:size=320x240:rate=25", "-c:v", "libx264", "-pix_fmt", "yuv420p", _sampleVideoPath })
            psi.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(psi)!;
        // Drain stderr asynchronously — ffmpeg writes verbose progress there, and
        // without reading it the pipe buffer fills and WaitForExit() deadlocks.
        process.StandardError.ReadToEndAsync();
        process.WaitForExit();
    }

    [SkippableFact]
    public async Task ProbeAsync_RealGeneratedClip_ReturnsCorrectDurationAndResolution()
    {
        Skip.If(!_ffmpegAvailable, $"ffmpeg.exe not found at '{_ffmpegExe}' — binaries are gitignored and not present in this environment.");

        var settingsStore = new JsonSettingsStore(_settingsFile);
        var locator = new FFmpegLocator(_repoRoot, settingsStore);
        var service = new FFprobeService(locator);

        var mediaFile = await service.ProbeAsync(_sampleVideoPath);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Width.Should().Be(320);
        mediaFile.Height.Should().Be(240);
        mediaFile.Duration.TotalSeconds.Should().BeApproximately(2.0, 0.5);
    }

    public void Dispose()
    {
        if (File.Exists(_sampleVideoPath)) File.Delete(_sampleVideoPath);
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
