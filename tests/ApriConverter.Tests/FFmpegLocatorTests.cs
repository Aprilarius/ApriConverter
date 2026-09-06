using ApriConverter.Core;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegLocatorTests : IDisposable
{
    private readonly string _appDir = Path.Combine(Path.GetTempPath(), $"apriconverter-app-{Guid.NewGuid()}");
    private readonly string _settingsFile;

    public FFmpegLocatorTests()
    {
        _settingsFile = Path.Combine(_appDir, "settings.json");
        Directory.CreateDirectory(_appDir);
    }

    [Fact]
    public void Locate_BundledBinariesPresent_ReturnsBundledPaths()
    {
        var bundledDir = Path.Combine(_appDir, "tools", "ffmpeg");
        Directory.CreateDirectory(bundledDir);
        File.WriteAllText(Path.Combine(bundledDir, "ffmpeg.exe"), "stub");
        File.WriteAllText(Path.Combine(bundledDir, "ffprobe.exe"), "stub");
        var locator = new FFmpegLocator(_appDir, new JsonSettingsStore(_settingsFile));

        var result = locator.Locate();

        result.Should().NotBeNull();
        result!.FFmpegExePath.Should().Be(Path.Combine(bundledDir, "ffmpeg.exe"));
        result.FFprobeExePath.Should().Be(Path.Combine(bundledDir, "ffprobe.exe"));
    }

    [Fact]
    public void Locate_NoBundledBinaries_FallsBackToSettingsPath()
    {
        var customDir = Path.Combine(_appDir, "custom");
        Directory.CreateDirectory(customDir);
        var ffmpegPath = Path.Combine(customDir, "ffmpeg.exe");
        var ffprobePath = Path.Combine(customDir, "ffprobe.exe");
        File.WriteAllText(ffmpegPath, "stub");
        File.WriteAllText(ffprobePath, "stub");
        var settingsStore = new JsonSettingsStore(_settingsFile);
        settingsStore.Save(new AppSettings { FFmpegPath = ffmpegPath, FFprobePath = ffprobePath });
        var locator = new FFmpegLocator(_appDir, settingsStore);

        var result = locator.Locate();

        result.Should().BeEquivalentTo(new FFmpegPaths(ffmpegPath, ffprobePath));
    }

    [Fact]
    public void Locate_NothingConfigured_ReturnsNull()
    {
        var locator = new FFmpegLocator(_appDir, new JsonSettingsStore(_settingsFile));

        locator.Locate().Should().BeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_appDir)) Directory.Delete(_appDir, recursive: true);
    }
}
