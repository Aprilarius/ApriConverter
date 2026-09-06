using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class BuiltInPresetsTests
{
    [Fact]
    public void All_ContainsFiveDistinctlyNamedPresets()
    {
        BuiltInPresets.All.Should().HaveCount(5);
        BuiltInPresets.All.Select(p => p.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void YouTube1080p_TargetsFullHdWithH264()
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == "YouTube 1080p");

        preset.Settings.Width.Should().Be(1920);
        preset.Settings.Height.Should().Be(1080);
        preset.Settings.VideoCodec.Should().Be(VideoCodec.H264);
        preset.Settings.Container.Should().Be(ContainerFormat.Mp4);
    }

    [Fact]
    public void MinimalSize_UsesH265AndLowBitrate()
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == "Минимальный размер");

        preset.Settings.VideoCodec.Should().Be(VideoCodec.H265);
        preset.Settings.VideoBitrateKbps.Should().BeLessThan(1000);
    }
}
