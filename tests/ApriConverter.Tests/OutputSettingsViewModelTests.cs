using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class OutputSettingsViewModelTests
{
    [Fact]
    public void SelectingPreset_UpdatesAllDependentFields()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All);
        var preset = BuiltInPresets.All.Single(p => p.Name == "WhatsApp");

        vm.SelectedPreset = preset;

        vm.Container.Should().Be(ContainerFormat.Mp4);
        vm.VideoCodec.Should().Be(VideoCodec.H264);
        vm.Width.Should().Be(848);
        vm.Height.Should().Be(480);
        vm.VideoBitrateKbps.Should().Be(1000);
        vm.AudioBitrateKbps.Should().Be(128);
    }

    [Fact]
    public void ChangingVideoBitrate_RecalculatesEstimatedSize()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            AudioBitrateKbps = 128
        };

        vm.VideoBitrateKbps = 5000;

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 5000, 128));
    }

    [Fact]
    public void ChangingSourceDuration_RecalculatesEstimatedSize()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        vm.SourceDuration = TimeSpan.FromSeconds(30);

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(30), 4000, 128));
    }

    [Fact]
    public void ToEncodingSettings_ReflectsCurrentFieldValues()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All)
        {
            Container = ContainerFormat.Mkv,
            VideoCodec = VideoCodec.H265,
            AudioCodec = AudioCodec.Aac,
            Width = 1280,
            Height = 720,
            VideoBitrateKbps = 3000,
            AudioBitrateKbps = 128,
            Fps = 24
        };

        var settings = vm.ToEncodingSettings();

        settings.Should().BeEquivalentTo(new EncodingSettings
        {
            Container = ContainerFormat.Mkv,
            VideoCodec = VideoCodec.H265,
            AudioCodec = AudioCodec.Aac,
            Width = 1280,
            Height = 720,
            VideoBitrateKbps = 3000,
            AudioBitrateKbps = 128,
            Fps = 24
        });
    }
}
