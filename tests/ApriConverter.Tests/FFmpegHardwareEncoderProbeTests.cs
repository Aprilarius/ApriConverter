using ApriConverter.Core;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegHardwareEncoderProbeTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-hwprobe-{Guid.NewGuid()}.json");
    private readonly bool _ffmpegAvailable;

    public FFmpegHardwareEncoderProbeTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegAvailable = File.Exists(Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe"));
    }

    [SkippableFact]
    public async Task DetectAvailableEncodersAsync_RealFFmpeg_ReturnsAListWithoutThrowing()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var probe = new FFmpegHardwareEncoderProbe(locator);

        var result = await probe.DetectAvailableEncodersAsync();

        // Can't assert which encoders are present — depends on this machine's actual GPU/drivers.
        // Only asserts the probe completes cleanly and returns a real (possibly empty) list.
        result.Should().NotBeNull();
    }

    [Fact]
    public async Task DetectAvailableEncodersAsync_FFmpegNotFound_ReturnsEmptyListInsteadOfThrowing()
    {
        var missingDir = Path.Combine(Path.GetTempPath(), $"apriconverter-missing-{Guid.NewGuid()}");
        var locator = new FFmpegLocator(missingDir, new JsonSettingsStore(_settingsFile));
        var probe = new FFmpegHardwareEncoderProbe(locator);

        var result = await probe.DetectAvailableEncodersAsync();

        result.Should().BeEmpty();
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
