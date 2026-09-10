using ApriConverter.Core.Models;
using ApriConverter.Video2x;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class NullVideo2xLocator : IVideo2xLocator
{
    public string? Locate() => null;
}

public class Video2xServiceTests
{
    private static UpscaleJob MakeJob(UpscaleMode mode = UpscaleMode.Multiplier, UpscaleMultiplier multiplier = UpscaleMultiplier.X2, UpscaleResolution resolution = UpscaleResolution.P1080) => new()
    {
        SourceFilePath = "C:\\in.mp4",
        Mode = mode,
        Multiplier = multiplier,
        Resolution = resolution,
        OutputFilePath = "C:\\out.mp4"
    };

    [Fact]
    public async Task IsUpscaleAvailableAsync_LocatorReturnsNull_ReturnsFalseWithoutStartingAProcess()
    {
        var service = new Video2xService(new NullVideo2xLocator());

        var result = await service.IsUpscaleAvailableAsync();

        result.Should().BeFalse();
    }

    [Fact]
    public async Task UpscaleAsync_LocatorReturnsNull_ThrowsVideo2xNotFoundException()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob();

        var act = async () => await service.UpscaleAsync(job, new Progress<UpscaleProgress>());

        await act.Should().ThrowAsync<ApriConverter.Core.Exceptions.Video2xNotFoundException>();
    }

    [Fact]
    public async Task UpscaleAsync_TargetResolutionModeWithoutMediaProbeConfigured_ThrowsClearException()
    {
        // Audit finding: Target-resolution mode needs a media prober (to size the RealESRGAN
        // pass) and ffmpeg (for the final exact-resize pass) — an instance missing either must
        // fail with a clear, specific message instead of silently misbehaving or NullReferenceException.
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob(UpscaleMode.TargetResolution);

        var act = async () => await service.UpscaleAsync(job, new Progress<UpscaleProgress>());

        await act.Should().ThrowAsync<ApriConverter.Core.Exceptions.Video2xUpscaleException>()
            .WithMessage("*media prober*ffmpeg*");
    }

    [Fact]
    public void BuildArguments_UsesScalingFactorFlag_NeverWidthHeight()
    {
        // Real-world bug this fixes: video2x rejects "-w"/"-h" for the realesrgan processor
        // outright ("Scaling factor must be set to 2, 3, or 4 for RealESRGAN"), failing every
        // Target-resolution job unconditionally. RealESRGAN only ever accepts "-s" now, for both
        // Multiplier mode and the Target-resolution mode's intermediate pass.
        var args = Video2xService.BuildArguments("C:\\in.mp4", "C:\\out.mp4", 4).ToList();

        args.Should().Contain("-s");
        args[args.IndexOf("-s") + 1].Should().Be("4");
        args.Should().NotContain("-w");
        args.Should().NotContain("-h");
    }

    [Fact]
    public void BuildArguments_AlwaysUsesRealesrganProcessorAndBundledModel()
    {
        var args = Video2xService.BuildArguments("C:\\in.mp4", "C:\\out.mp4", 2).ToList();

        args.Should().Contain("-p");
        args[args.IndexOf("-p") + 1].Should().Be("realesrgan");
        args.Should().Contain("--realesrgan-model");
        args[args.IndexOf("--realesrgan-model") + 1].Should().Be("realesr-animevideov3");
    }

    [Fact]
    public void BuildArguments_IncludesInputAndOutputPaths()
    {
        var args = Video2xService.BuildArguments("C:\\in.mp4", "C:\\out.mp4", 2).ToList();

        args.Should().Contain("-i");
        args[args.IndexOf("-i") + 1].Should().Be("C:\\in.mp4");
        args.Should().Contain("-o");
        args[args.IndexOf("-o") + 1].Should().Be("C:\\out.mp4");
    }

    [Theory]
    [InlineData(1080, 2160, 2)] // exactly 2x needed -> 2
    [InlineData(720, 2160, 4)] // exactly 3x needed -> rounds up to the next supported factor, 4
    [InlineData(360, 720, 2)] // exactly 2x needed -> 2
    [InlineData(180, 2160, 4)] // 12x needed, way past 4x -> capped at the max supported factor, 4
    [InlineData(0, 1080, 4)] // corrupted/unknown probe -> best-effort maximum
    public void RequiredScalingFactor_PicksSmallestSupportedFactorThatReachesTargetHeight(int sourceHeight, int targetHeight, int expectedFactor)
    {
        Video2xService.RequiredScalingFactor(sourceHeight, targetHeight).Should().Be(expectedFactor);
    }

    [Fact]
    public void DecideResize_UpscaledHeightMatchesTarget_ReturnsAlreadyExact()
    {
        Video2xService.DecideResize(upscaledHeight: 1080, targetHeight: 1080).Should().Be(Video2xService.ResizeDecision.AlreadyExact);
    }

    [Fact]
    public void DecideResize_UpscaledHeightExceedsTarget_ReturnsNeedsDownscale()
    {
        Video2xService.DecideResize(upscaledHeight: 2160, targetHeight: 1080).Should().Be(Video2xService.ResizeDecision.NeedsDownscale);
    }

    [Fact]
    public void DecideResize_UpscaledHeightBelowTarget_ReturnsUnreachable()
    {
        // Even the maximum supported factor (4x) couldn't reach the target height from this source.
        Video2xService.DecideResize(upscaledHeight: 480, targetHeight: 2160).Should().Be(Video2xService.ResizeDecision.Unreachable);
    }

    [Fact]
    public void DecideResize_PortraitSourceNeverForcedToLandscapeCanvas()
    {
        // The real bug this locks in: the original implementation forced BOTH width and height
        // to a fixed 16:9 pair regardless of source aspect ratio, so a portrait phone clip (the
        // single most common upscale source) came out geometrically squashed. This test documents
        // that DecideResize/RequiredScalingFactor now only ever reason about height — a 1080x1920
        // portrait source targeting "1080p" (source height 1920, target height 1080) needs no
        // upscale at all in height terms, and any resize step operates on height only, never
        // touching width directly (ResizeExactAsync uses "-2:height", preserving source AR).
        var sourceHeight = 1920; // 1080x1920 portrait source
        var targetHeight = 1080; // "1080p" == height 1080, regardless of source orientation

        var factor = Video2xService.RequiredScalingFactor(sourceHeight, targetHeight);
        factor.Should().Be(2); // smallest supported factor, since source height already exceeds target

        var decision = Video2xService.DecideResize(sourceHeight * factor, targetHeight);
        decision.Should().Be(Video2xService.ResizeDecision.NeedsDownscale);
    }

    [Theory]
    [InlineData("0. AMD Radeon RX 9070", true)]
    [InlineData("12. NVIDIA GeForce RTX 4090", true)]
    [InlineData("", false)]
    [InlineData("Video2X version 6.4.0", false)]
    [InlineData("6.4.0 changelog notes", false)]
    public void IsDeviceListLine_ParsesListDevicesOutputHeuristic(string line, bool expected)
    {
        Video2xService.IsDeviceListLine(line).Should().Be(expected);
    }
}
