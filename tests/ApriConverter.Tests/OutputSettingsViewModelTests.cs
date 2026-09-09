using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeSettingsStoreForOutputSettingsTests : ISettingsStore
{
    public AppSettings CurrentSettings { get; set; } = new();
    public AppSettings Load() => CurrentSettings;
    public void Save(AppSettings settings) => CurrentSettings = settings;
}

public class OutputSettingsViewModelTests
{
    [Fact]
    public void SelectingPreset_UpdatesAllDependentFields()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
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
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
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
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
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
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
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

    [Fact]
    public void TargetSizeMode_On_ComputesVideoBitrateFromTargetSize()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            AudioBitrateKbps = 128
        };

        vm.TargetSizeMode = true;
        vm.TargetSizeMb = 25;

        vm.VideoBitrateKbps.Should().Be(SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(60), 25L * 1024 * 1024, 128));
        vm.EstimatedSizeBytes.Should().Be(25L * 1024 * 1024);
    }

    [Fact]
    public void TargetSizeMode_Off_UsesRegularBitrateEstimate()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        vm.TargetSizeMode.Should().BeFalse();
        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 4000, 128));
    }

    [Fact]
    public void IsHardwareAccelActive_HardwareAccelNull_IsFalse()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        vm.IsHardwareAccelActive.Should().BeFalse();
    }

    [Fact]
    public void IsHardwareAccelActive_HardwareAccelSet_IsTrue()
    {
        var capabilities = new HardwareCapabilities();
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests { CurrentSettings = new AppSettings { GpuAcceleration = true, PreferredHardwareAccel = "Auto" } };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, capabilities, settingsStore) { VideoCodec = VideoCodec.H264 };
        typeof(HardwareCapabilities).GetProperty(nameof(HardwareCapabilities.AvailableEncoders))!
            .SetValue(capabilities, new[] { HardwareEncoderKind.NvencH264 });

        vm.RefreshHardwareAccel();

        vm.IsHardwareAccelActive.Should().BeTrue();
    }

    [Fact]
    public void RefreshHardwareAccel_GpuEnabledAndEncoderAvailable_SetsHardwareAccel()
    {
        var capabilities = new HardwareCapabilities();
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { GpuAcceleration = true, PreferredHardwareAccel = "Auto" }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, capabilities, settingsStore) { VideoCodec = VideoCodec.H264 };

        // Simulate detection completing with NVENC available.
        typeof(HardwareCapabilities).GetProperty(nameof(HardwareCapabilities.AvailableEncoders))!
            .SetValue(capabilities, new[] { HardwareEncoderKind.NvencH264 });
        vm.RefreshHardwareAccel();

        vm.HardwareAccel.Should().Be(HardwareEncoderKind.NvencH264);
    }

    [Fact]
    public void RefreshHardwareAccel_GpuDisabled_ClearsHardwareAccel()
    {
        var capabilities = new HardwareCapabilities();
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { GpuAcceleration = false }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, capabilities, settingsStore) { VideoCodec = VideoCodec.H264 };

        vm.RefreshHardwareAccel();

        vm.HardwareAccel.Should().BeNull();
    }

    [Fact]
    public void ToEncodingSettings_IncludesHardwareAccelAndMaxThreadsAndProcessPriority()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128,
            HardwareAccel = HardwareEncoderKind.NvencH264,
            MaxThreads = 4,
            ProcessPriority = System.Diagnostics.ProcessPriorityClass.AboveNormal
        };

        var settings = vm.ToEncodingSettings();

        settings.HardwareAccel.Should().Be(HardwareEncoderKind.NvencH264);
        settings.MaxThreads.Should().Be(4);
        settings.ProcessPriority.Should().Be(System.Diagnostics.ProcessPriorityClass.AboveNormal);
    }

    [Fact]
    public void RefreshHardwareAccel_AlsoSetsMaxThreadsAndProcessPriorityFromSettings()
    {
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { MaxCpuThreads = 4, ProcessPriority = "AboveNormal" }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);

        vm.RefreshHardwareAccel();

        vm.MaxThreads.Should().Be(4);
        vm.ProcessPriority.Should().Be(System.Diagnostics.ProcessPriorityClass.AboveNormal);
    }

    [Fact]
    public void RefreshHardwareAccel_UnparseableProcessPriority_FallsBackToNormal()
    {
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { ProcessPriority = "NotARealPriority" }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);

        vm.RefreshHardwareAccel();

        vm.ProcessPriority.Should().Be(System.Diagnostics.ProcessPriorityClass.Normal);
    }

    [Fact]
    public void RefreshHardwareAccel_MaxCpuThreadsNullOrZero_LeavesMaxThreadsNull()
    {
        var settingsStore = new FakeSettingsStoreForOutputSettingsTests
        {
            CurrentSettings = new AppSettings { MaxCpuThreads = null }
        };
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);

        vm.RefreshHardwareAccel();

        vm.MaxThreads.Should().BeNull();
    }

    [Theory]
    [InlineData(VideoCodec.H264, true)]
    [InlineData(VideoCodec.H265, true)]
    [InlineData(VideoCodec.Vp9, true)]
    [InlineData(VideoCodec.Av1, true)]
    [InlineData(VideoCodec.Copy, false)]
    public void IsBitrateSliderEnabled_ReflectsWhetherVideoCodecIsCopy(VideoCodec codec, bool expected)
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            VideoCodec = codec
        };

        vm.IsBitrateSliderEnabled.Should().Be(expected);
    }

    [Fact]
    public void IsBitrateSliderEnabled_RaisesPropertyChanged_WhenVideoCodecChanges()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            VideoCodec = VideoCodec.H264
        };
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.VideoCodec = VideoCodec.Copy;

        raised.Should().Contain(nameof(OutputSettingsViewModel.IsBitrateSliderEnabled));
    }

    [Fact]
    public void CancelDialog_RevertsChangesMadeWhileDialogWasOpen()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            VideoBitrateKbps = 4000,
            TargetSizeMb = 25
        };

        vm.OpenDialogCommand.Execute(null);
        vm.Container = ContainerFormat.WebM;
        vm.VideoCodec = VideoCodec.H265;
        vm.VideoBitrateKbps = 9000;
        vm.TargetSizeMb = 100;
        vm.CancelDialogCommand.Execute(null);

        vm.IsDialogOpen.Should().BeFalse();
        vm.Container.Should().Be(ContainerFormat.Mp4);
        vm.VideoCodec.Should().Be(VideoCodec.H264);
        vm.VideoBitrateKbps.Should().Be(4000);
        vm.TargetSizeMb.Should().Be(25);
    }

    [Fact]
    public void ApplyDialog_KeepsChangesMadeWhileDialogWasOpen()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            Container = ContainerFormat.Mp4,
            VideoBitrateKbps = 4000
        };

        vm.OpenDialogCommand.Execute(null);
        vm.Container = ContainerFormat.WebM;
        vm.VideoBitrateKbps = 9000;
        vm.ApplyDialogCommand.Execute(null);

        vm.IsDialogOpen.Should().BeFalse();
        vm.Container.Should().Be(ContainerFormat.WebM);
        vm.VideoBitrateKbps.Should().Be(9000);
    }

    [Fact]
    public void CancelDialog_WithoutHavingOpenedFirst_DoesNotThrow()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        var act = () => vm.CancelDialogCommand.Execute(null);

        act.Should().NotThrow();
        vm.IsDialogOpen.Should().BeFalse();
    }

    [Fact]
    public void TargetSizeMode_ZeroSourceDuration_DoesNotThrow()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SourceDuration = TimeSpan.Zero,
            AudioBitrateKbps = 128
        };

        var act = () => vm.TargetSizeMode = true;

        act.Should().NotThrow();
        vm.EstimatedSizeBytes.Should().Be(25L * 1024 * 1024, "TargetSizeMb defaults to 25");
    }

    [Fact]
    public void FilteredPresets_DefaultsToQualityCategory()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        vm.FilteredPresets.Should().OnlyContain(p => p.Category == PresetCategory.Quality);
        vm.FilteredPresets.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(PresetCategory.Quality, 2)]
    [InlineData(PresetCategory.Device, 4)]
    [InlineData(PresetCategory.Social, 6)]
    public void FilteredPresets_ChangingCategory_FiltersToThatCategoryOnly(PresetCategory category, int expectedCount)
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        vm.SelectedPresetCategory = category;

        vm.FilteredPresets.Should().OnlyContain(p => p.Category == category);
        vm.FilteredPresets.Should().HaveCount(expectedCount);
    }

    [Fact]
    public void OpenDialogForJob_SeedsDialogFieldsFromThePassedInEncoding_NotFromGlobalDefaults()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            Container = ContainerFormat.Mp4,
            VideoBitrateKbps = 4000
        };
        var jobEncoding = new EncodingSettings { Container = ContainerFormat.Mkv, VideoCodec = VideoCodec.H265, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 9000, AudioBitrateKbps = 192 };

        vm.OpenDialogForJob(Guid.NewGuid(), jobEncoding);

        vm.IsDialogOpen.Should().BeTrue();
        vm.Container.Should().Be(ContainerFormat.Mkv);
        vm.VideoCodec.Should().Be(VideoCodec.H265);
        vm.VideoBitrateKbps.Should().Be(9000);
    }

    [Fact]
    public void ApplyDialog_AfterOpenDialogForJob_RaisesJobEncodingRequestedInsteadOfChangingGlobalDefaults()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            Container = ContainerFormat.Mp4,
            VideoBitrateKbps = 4000
        };
        var jobId = Guid.NewGuid();
        (Guid JobId, EncodingSettings Encoding)? raised = null;
        vm.JobEncodingRequested += (_, e) => raised = (e.JobId, e.Encoding);
        vm.OpenDialogForJob(jobId, new EncodingSettings { Container = ContainerFormat.WebM, VideoCodec = VideoCodec.Vp9, AudioCodec = AudioCodec.Opus, VideoBitrateKbps = 3000, AudioBitrateKbps = 128 });

        vm.ApplyDialogCommand.Execute(null);

        raised.Should().NotBeNull();
        raised!.Value.JobId.Should().Be(jobId);
        raised.Value.Encoding.Container.Should().Be(ContainerFormat.WebM);
        vm.Container.Should().Be(ContainerFormat.Mp4, "opening the dialog for a job must never change the global default the next NEW file will use");
        vm.VideoBitrateKbps.Should().Be(4000);
    }

    [Fact]
    public void CancelDialog_AfterOpenDialogForJob_DoesNotRaiseJobEncodingRequested()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
        var raised = false;
        vm.JobEncodingRequested += (_, _) => raised = true;
        vm.OpenDialogForJob(Guid.NewGuid(), new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 });

        vm.CancelDialogCommand.Execute(null);

        raised.Should().BeFalse();
    }

    [Fact]
    public void ApplyDialog_WithoutOpenDialogForJob_DoesNotRaiseJobEncodingRequested()
    {
        // The normal, existing top-level "Output settings" button flow (global defaults) must be
        // completely unaffected by this feature.
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
        var raised = false;
        vm.JobEncodingRequested += (_, _) => raised = true;
        vm.OpenDialogCommand.Execute(null);

        vm.ApplyDialogCommand.Execute(null);

        raised.Should().BeFalse();
    }

    [Fact]
    public void SelectedQualityLevel_Medium_SetsTheCurrentDefaultBitrates()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        vm.SelectedQualityLevel = QualityLevel.Medium;

        vm.VideoBitrateKbps.Should().Be(4000);
        vm.AudioBitrateKbps.Should().Be(128);
        vm.TargetSizeMode.Should().BeFalse();
    }

    [Theory]
    [InlineData(QualityLevel.Low, 1500, 96)]
    [InlineData(QualityLevel.High, 8000, 192)]
    public void SelectedQualityLevel_LowOrHigh_SetsExpectedFixedBitrates(QualityLevel level, int expectedVideoKbps, int expectedAudioKbps)
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        vm.SelectedQualityLevel = level;

        vm.VideoBitrateKbps.Should().Be(expectedVideoKbps);
        vm.AudioBitrateKbps.Should().Be(expectedAudioKbps);
    }

    [Fact]
    public void SelectedQualityLevel_Original_UsesSourceBitrateOnceProbed()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());
        vm.OnFileProbed(new MediaFile
        {
            FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
            VideoCodecName = "h264", BitrateBps = 6_500_000, FileSizeBytes = 1
        });

        vm.SelectedQualityLevel = QualityLevel.Original;

        vm.VideoBitrateKbps.Should().Be(6500);
    }

    [Fact]
    public void ManuallyChangingVideoBitrateKbps_SetsQualityLevelToCustom()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SelectedQualityLevel = QualityLevel.Medium
        };

        vm.VideoBitrateKbps = 3333;

        vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
    }

    [Fact]
    public void ManuallyEnablingTargetSizeMode_SetsQualityLevelToCustom()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SelectedQualityLevel = QualityLevel.High
        };

        vm.TargetSizeMode = true;

        vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
    }

    [Fact]
    public void SelectingLowThenHigh_DoesNotLeaveQualityLevelStuckOnCustom()
    {
        // Regression guard for the reentrancy flag: applying a fixed level sets VideoBitrateKbps,
        // which must NOT itself flip SelectedQualityLevel back to Custom while the level is being applied.
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests());

        vm.SelectedQualityLevel = QualityLevel.Low;
        vm.SelectedQualityLevel = QualityLevel.High;

        vm.SelectedQualityLevel.Should().Be(QualityLevel.High);
        vm.VideoBitrateKbps.Should().Be(8000);
    }

    [Fact]
    public void CancelDialog_AfterOpeningNormally_RestoresSelectedQualityLevelNotJustBitrates()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SelectedQualityLevel = QualityLevel.High
        };
        vm.OpenDialogCommand.Execute(null);
        vm.VideoBitrateKbps = 2222; // simulates the user touching the exact-kbps slider while the dialog is open

        vm.CancelDialogCommand.Execute(null);

        vm.SelectedQualityLevel.Should().Be(QualityLevel.High, "Cancel must restore the quality level, not just the raw bitrate");
        vm.VideoBitrateKbps.Should().Be(8000);
    }

    [Fact]
    public void OpenDialogForJob_WhenGlobalTargetSizeModeIsOn_SeedsTheJobsExactBitrateNotATargetSizeDerivedOne()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
        {
            SourceDuration = TimeSpan.FromSeconds(60),
            TargetSizeMode = true,
            TargetSizeMb = 10
        };
        var jobEncoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 9000, AudioBitrateKbps = 128 };

        vm.OpenDialogForJob(Guid.NewGuid(), jobEncoding);

        vm.TargetSizeMode.Should().BeFalse();
        vm.VideoBitrateKbps.Should().Be(9000, "the job's own exact bitrate must survive, not get overwritten by a target-size recalculation");
    }

    [Fact]
    public void SelectedQualityLevel_SetToOriginalBeforeAnyFileProbed_ReDerivesOnceSourceBitrateIsKnown()
    {
        var vm = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForOutputSettingsTests())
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
