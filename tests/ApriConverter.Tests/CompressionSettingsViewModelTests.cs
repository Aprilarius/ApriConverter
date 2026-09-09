using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeSettingsStoreForCompressionTests : ISettingsStore
{
    public AppSettings CurrentSettings { get; set; } = new();
    public AppSettings Load() => CurrentSettings;
    public void Save(AppSettings settings) => CurrentSettings = settings;
}

public class CompressionSettingsViewModelTests
{
    private static MediaFile MakeMediaFile(string filePath = "C:\\video.mp4", string videoCodecName = "h264", string? audioCodecName = "aac") => new()
    {
        FilePath = filePath, Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
        VideoCodecName = videoCodecName, AudioCodecName = audioCodecName, BitrateBps = 4_000_000, FileSizeBytes = 10_000_000
    };

    [Fact]
    public void BuildEncodingSettings_DerivesContainerAndCodecsFromSourceFile()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());
        var mediaFile = MakeMediaFile(filePath: "C:\\video.webm", videoCodecName: "vp9", audioCodecName: "opus");

        var settings = vm.BuildEncodingSettings(mediaFile);

        settings.Container.Should().Be(ContainerFormat.WebM);
        settings.VideoCodec.Should().Be(VideoCodec.Vp9);
        settings.AudioCodec.Should().Be(AudioCodec.Opus);
    }

    [Fact]
    public void BuildEncodingSettings_UsesConfiguredBitrates()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 192
        };

        var settings = vm.BuildEncodingSettings(MakeMediaFile());

        settings.VideoBitrateKbps.Should().Be(6000);
        settings.AudioBitrateKbps.Should().Be(192);
    }

    [Fact]
    public void BuildEncodingSettings_LeavesWidthHeightFpsNull_PreservingSourceResolution()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());

        var settings = vm.BuildEncodingSettings(MakeMediaFile());

        settings.Width.Should().BeNull();
        settings.Height.Should().BeNull();
        settings.Fps.Should().BeNull();
    }

    [Fact]
    public void OnFileProbed_UpdatesEstimateUsingThatFilesDuration()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        vm.OnFileProbed(MakeMediaFile());

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 4000, 128));
    }

    [Fact]
    public void TargetSizeMode_On_ComputesVideoBitrateFromTargetSize()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            AudioBitrateKbps = 128
        };
        vm.OnFileProbed(MakeMediaFile());

        vm.TargetSizeMode = true;
        vm.TargetSizeMb = 10;

        vm.VideoBitrateKbps.Should().Be(SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(60), 10L * 1024 * 1024, 128));
        vm.EstimatedSizeBytes.Should().Be(10L * 1024 * 1024);
    }

    [Fact]
    public void BuildEncodingSettings_HardwareAccelRecalculatedPerFile_DifferentCodecsGetIndependentSelection()
    {
        var capabilities = new HardwareCapabilities();
        typeof(HardwareCapabilities).GetProperty(nameof(HardwareCapabilities.AvailableEncoders))!
            .SetValue(capabilities, new[] { HardwareEncoderKind.NvencH264 });
        var settingsStore = new FakeSettingsStoreForCompressionTests { CurrentSettings = new AppSettings { GpuAcceleration = true, PreferredHardwareAccel = "Auto" } };
        var vm = new CompressionSettingsViewModel(capabilities, settingsStore);

        var h264Settings = vm.BuildEncodingSettings(MakeMediaFile(videoCodecName: "h264"));
        var vp9Settings = vm.BuildEncodingSettings(MakeMediaFile(filePath: "C:\\video.webm", videoCodecName: "vp9"));

        h264Settings.HardwareAccel.Should().Be(HardwareEncoderKind.NvencH264);
        vp9Settings.HardwareAccel.Should().BeNull("HardwareAccelSelector only supports H264/H265, and only NVENC-H264 is available here");
    }

    [Fact]
    public void BuildEncodingSettings_TargetSizeMode_UsesThisFilesOwnDurationNotSharedLastProbedDuration()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            AudioBitrateKbps = 128,
            TargetSizeMode = true,
            TargetSizeMb = 25
        };
        // Simulate a second, shorter file having been added most recently — shared state now
        // reflects ITS duration, not the first (longer) file's.
        vm.OnFileProbed(MakeMediaFile(filePath: "C:\\short.mp4"));

        // MakeMediaFile always returns Duration=60s in this test file — construct a
        // differently-shaped MediaFile directly here so the two durations actually differ:
        var longFileWithDifferentDuration = new MediaFile
        {
            FilePath = "C:\\long.mp4", Duration = TimeSpan.FromSeconds(600), Width = 1920, Height = 1080,
            VideoCodecName = "h264", AudioCodecName = "aac", BitrateBps = 4_000_000, FileSizeBytes = 10_000_000
        };

        var settings = vm.BuildEncodingSettings(longFileWithDifferentDuration);

        settings.VideoBitrateKbps.Should().Be(SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(600), 25L * 1024 * 1024, 128));
    }

    [Fact]
    public void RefreshFromSettings_ReadsMaxThreadsAndProcessPriorityFromStore()
    {
        var settingsStore = new FakeSettingsStoreForCompressionTests { CurrentSettings = new AppSettings { MaxCpuThreads = 4, ProcessPriority = "AboveNormal" } };
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), settingsStore);

        vm.RefreshFromSettings();

        vm.MaxThreads.Should().Be(4);
        vm.ProcessPriority.Should().Be(System.Diagnostics.ProcessPriorityClass.AboveNormal);
    }

    [Fact]
    public void SelectedQualityLevel_Medium_SetsFixedBitrates()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());

        vm.SelectedQualityLevel = QualityLevel.Medium;

        vm.VideoBitrateKbps.Should().Be(4000);
        vm.AudioBitrateKbps.Should().Be(128);
        vm.TargetSizeMode.Should().BeFalse();
    }

    [Fact]
    public void SelectedQualityLevel_Original_UsesSourceBitrateOnceProbed()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests());
        vm.OnFileProbed(new MediaFile
        {
            FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
            VideoCodecName = "h264", BitrateBps = 5_000_000, FileSizeBytes = 1
        });

        vm.SelectedQualityLevel = QualityLevel.Original;

        vm.VideoBitrateKbps.Should().Be(5000);
    }

    [Fact]
    public void ManuallyChangingVideoBitrateKbps_SetsQualityLevelToCustom()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            SelectedQualityLevel = QualityLevel.Medium
        };

        vm.VideoBitrateKbps = 3333;

        vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
    }

    [Fact]
    public void SelectedQualityLevel_SetToOriginalBeforeAnyFileProbed_ReDerivesOnceSourceBitrateIsKnown()
    {
        var vm = new CompressionSettingsViewModel(new HardwareCapabilities(), new FakeSettingsStoreForCompressionTests())
        {
            SelectedQualityLevel = QualityLevel.Original
        };
        vm.VideoBitrateKbps.Should().Be(4000, "no source is known yet, so the fallback applies");

        vm.OnFileProbed(new MediaFile
        {
            FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
            VideoCodecName = "h264", BitrateBps = 7_200_000, FileSizeBytes = 1
        });

        vm.VideoBitrateKbps.Should().Be(7200, "Original should re-derive from the now-known source bitrate");
    }
}
