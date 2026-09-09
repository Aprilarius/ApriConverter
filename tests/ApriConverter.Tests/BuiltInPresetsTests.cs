using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class BuiltInPresetsTests
{
    [Fact]
    public void All_ContainsTwelveDistinctlyNamedPresets()
    {
        BuiltInPresets.All.Should().HaveCount(12);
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

    [Fact]
    public void InstagramReels_And_TikTok_BothTargetVerticalNineBySixteen()
    {
        var reels = BuiltInPresets.All.Single(p => p.Name == "Instagram Reels");
        var tiktok = BuiltInPresets.All.Single(p => p.Name == "TikTok");

        reels.Settings.Width.Should().Be(1080);
        reels.Settings.Height.Should().Be(1920);
        tiktok.Settings.Width.Should().Be(1080);
        tiktok.Settings.Height.Should().Be(1920);
    }

    [Fact]
    public void IPhonePreset_UsesH265ForBetterCompressionOnAppleHardware()
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == "iPhone");
        preset.Settings.VideoCodec.Should().Be(VideoCodec.H265);
    }

    [Theory]
    [InlineData("Минимальный размер", PresetCategory.Quality)]
    [InlineData("Максимальное качество", PresetCategory.Quality)]
    [InlineData("iPhone", PresetCategory.Device)]
    [InlineData("Android", PresetCategory.Device)]
    [InlineData("PlayStation 5", PresetCategory.Device)]
    [InlineData("Xbox", PresetCategory.Device)]
    [InlineData("YouTube 1080p", PresetCategory.Social)]
    [InlineData("WhatsApp", PresetCategory.Social)]
    [InlineData("Instagram Reels", PresetCategory.Social)]
    [InlineData("TikTok", PresetCategory.Social)]
    [InlineData("X (Twitter)", PresetCategory.Social)]
    [InlineData("LinkedIn", PresetCategory.Social)]
    public void EachBuiltInPreset_HasExpectedCategory(string presetName, PresetCategory expectedCategory)
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == presetName);

        preset.Category.Should().Be(expectedCategory);
    }

    [Fact]
    public void All_HasExactlyTwelvePresets()
    {
        BuiltInPresets.All.Should().HaveCount(12);
    }
}
