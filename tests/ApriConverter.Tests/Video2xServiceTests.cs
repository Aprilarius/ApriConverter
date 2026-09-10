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
    public void BuildArguments_MultiplierMode_UsesScalingFactorFlag()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob(UpscaleMode.Multiplier, UpscaleMultiplier.X4);

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-s");
        args[args.IndexOf("-s") + 1].Should().Be("4");
        args.Should().NotContain("-w");
    }

    [Fact]
    public void BuildArguments_TargetResolutionMode_UsesWidthHeightFlags()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob(UpscaleMode.TargetResolution, resolution: UpscaleResolution.P2160);

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-w");
        args[args.IndexOf("-w") + 1].Should().Be("3840");
        args.Should().Contain("-h");
        args[args.IndexOf("-h") + 1].Should().Be("2160");
        args.Should().NotContain("-s");
    }

    [Fact]
    public void BuildArguments_AlwaysUsesRealesrganProcessorAndBundledModel()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob();

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-p");
        args[args.IndexOf("-p") + 1].Should().Be("realesrgan");
        args.Should().Contain("--realesrgan-model");
        args[args.IndexOf("--realesrgan-model") + 1].Should().Be("realesr-animevideov3");
    }

    [Fact]
    public void BuildArguments_IncludesInputAndOutputPaths()
    {
        var service = new Video2xService(new NullVideo2xLocator());
        var job = MakeJob();

        var args = service.BuildArguments(job).ToList();

        args.Should().Contain("-i");
        args[args.IndexOf("-i") + 1].Should().Be(job.SourceFilePath);
        args.Should().Contain("-o");
        args[args.IndexOf("-o") + 1].Should().Be(job.OutputFilePath);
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
