using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeHardwareInfoProviderForBenchmarkTests : IHardwareInfoProvider
{
    public HardwareInfo GetHardwareInfo() => new("Test CPU", Array.Empty<string>(), 8_589_934_592, 8);
}

file sealed class CountingHardwareEncoderProbe : IHardwareEncoderProbe
{
    public int CallCount { get; private set; }
    public Task<IReadOnlyList<HardwareEncoderKind>> DetectAvailableEncodersAsync(CancellationToken cancellationToken = default)
    {
        CallCount++;
        return Task.FromResult<IReadOnlyList<HardwareEncoderKind>>(new[] { HardwareEncoderKind.NvencH264 });
    }
}

public class FFmpegHardwareBenchmarkServiceTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-benchmark-{Guid.NewGuid()}.json");
    private readonly bool _ffmpegAvailable;

    public FFmpegHardwareBenchmarkServiceTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegAvailable = File.Exists(Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe"));
    }

    [SkippableFact]
    public async Task RunAsync_RealFFmpeg_ReturnsAtLeastTheSoftwareEncoderResult()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var settingsStore = new JsonSettingsStore(_settingsFile);
        var locator = new FFmpegLocator(_repoRoot, settingsStore);
        var probe = new FFmpegHardwareEncoderProbe(locator);
        var service = new FFmpegHardwareBenchmarkService(locator, probe, new FakeHardwareInfoProviderForBenchmarkTests(), new HardwareCapabilities());
        var statusMessages = new List<string>();

        var report = await service.RunAsync(new Progress<string>(statusMessages.Add));

        report.Results.Should().Contain(r => r.EncoderLabel == "CPU (libx264)" && r.RealtimeMultiplier > 0);
        report.RecommendedConcurrency.Should().BeGreaterThan(0);
        statusMessages.Should().NotBeEmpty();
    }

    [SkippableFact]
    public async Task RunAsync_HardwareCapabilitiesAlreadyPopulated_DoesNotCallProbeAgain()
    {
        var settingsStore = new JsonSettingsStore(_settingsFile);
        var locator = new FFmpegLocator(_repoRoot, settingsStore);
        var spyProbe = new CountingHardwareEncoderProbe();
        var capabilities = new HardwareCapabilities();
        await capabilities.DetectAsync(spyProbe); // populates AvailableEncoders once
        var callsBeforeRun = spyProbe.CallCount;

        var service = new FFmpegHardwareBenchmarkService(locator, spyProbe, new FakeHardwareInfoProviderForBenchmarkTests(), capabilities);
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        await service.RunAsync(new Progress<string>());

        spyProbe.CallCount.Should().Be(callsBeforeRun, "RunAsync should reuse the already-populated HardwareCapabilities instead of probing again");
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
    }
}
