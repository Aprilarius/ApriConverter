using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeThumbnailService : IThumbnailService
{
    public int CallCount { get; private set; }
    public bool Throw { get; set; }

    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default)
    {
        CallCount++;
        if (Throw) throw new InvalidOperationException("simulated thumbnail failure");
        File.WriteAllBytes(outputImagePath, new byte[] { 1, 2, 3 });
        return Task.CompletedTask;
    }
}

public class EditViewModelTests
{
    private static MediaFile MakeSource(int audioTrackCount = 1) => new()
    {
        FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
        VideoCodecName = "h264", BitrateBps = 1000, FileSizeBytes = 1000, AudioTrackCount = audioTrackCount
    };

    [Fact]
    public void Constructor_NoInitialEdit_DefaultsCropToFullFrameAndEmptyTrimSegments()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.CropWidth.Should().Be(1920);
        vm.CropHeight.Should().Be(1080);
        vm.CropEnabled.Should().BeFalse();
        vm.TrimSegments.Should().BeEmpty();
        vm.HasTrimSegments.Should().BeFalse();
        vm.SpeedFactor.Should().Be(1.0);
    }

    [Fact]
    public void Constructor_WithInitialEdit_LoadsAllFieldsAndEnablesTheirToggles()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30)) },
            Crop = new CropRect(10, 20, 800, 600),
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Position = WatermarkPosition.TopLeft, Scale = 0.25, Opacity = 0.5 },
            SubtitleFilePath = "C:\\subs.srt",
            AudioTrackIndex = 1, MuteAudio = false, ReplacementAudioPath = "C:\\music.mp3",
            Brightness = 0.2, Contrast = -0.1, Saturation = 0.3,
            Rotation = RotationDegrees.Rotate90, FlipHorizontal = true,
            SpeedFactor = 1.5
        };

        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), edit, new FakeThumbnailService(), _ => { }, () => { });

        vm.TrimSegments.Should().HaveCount(1);
        vm.TrimSegments[0].Start.Should().Be(TimeSpan.FromSeconds(2));
        vm.TrimSegments[0].End.Should().Be(TimeSpan.FromSeconds(30));
        vm.HasTrimSegments.Should().BeTrue();
        vm.CropEnabled.Should().BeTrue();
        vm.CropX.Should().Be(10);
        vm.WatermarkEnabled.Should().BeTrue();
        vm.WatermarkImagePath.Should().Be("C:\\logo.png");
        vm.WatermarkPosition.Should().Be(WatermarkPosition.TopLeft);
        vm.WatermarkScalePercent.Should().Be(25);
        vm.WatermarkOpacityPercent.Should().Be(50);
        vm.SubtitlesEnabled.Should().BeTrue();
        vm.SubtitleFilePath.Should().Be("C:\\subs.srt");
        vm.AudioTrackIndex.Should().Be(1);
        vm.ReplacementAudioPath.Should().Be("C:\\music.mp3");
        vm.BrightnessPercent.Should().Be(20);
        vm.ContrastPercent.Should().Be(-10);
        vm.SaturationPercent.Should().Be(30);
        vm.Rotation.Should().Be(RotationDegrees.Rotate90);
        vm.FlipHorizontal.Should().BeTrue();
        vm.SpeedFactor.Should().Be(1.5);
    }

    [Fact]
    public void CanSave_NoSegments_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.CanSave.Should().BeTrue();
    }

    [Fact]
    public void CanSave_AllSegmentsValid_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(5);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);

        vm.CanSave.Should().BeTrue();
    }

    [Fact]
    public void CanSave_AnySegmentInvalid_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(20);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);

        vm.CanSave.Should().BeFalse();
    }

    [Fact]
    public void SaveCommand_CanExecute_ReflectsCanSaveAfterASegmentBecomesInvalid()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(5);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);
        vm.SaveCommand.CanExecute(null).Should().BeTrue();

        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(20);

        vm.SaveCommand.CanExecute(null).Should().BeFalse("SaveCommand.NotifyCanExecuteChanged() must fire from a segment's own PropertyChanged, not just the collection changing");
    }

    [Fact]
    public void AddSegmentCommand_FirstSegment_DefaultsToZeroThroughSourceDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.AddSegmentCommand.Execute(null);

        vm.TrimSegments.Should().HaveCount(1);
        vm.TrimSegments[0].Start.Should().Be(TimeSpan.Zero);
        vm.TrimSegments[0].End.Should().Be(TimeSpan.FromSeconds(60));
        vm.HasTrimSegments.Should().BeTrue();
    }

    [Fact]
    public void AddSegmentCommand_SecondSegment_DefaultsStartToPreviousSegmentsEnd()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(20);

        vm.AddSegmentCommand.Execute(null);

        vm.TrimSegments.Should().HaveCount(2);
        vm.TrimSegments[1].Start.Should().Be(TimeSpan.FromSeconds(20));
        vm.TrimSegments[1].End.Should().Be(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void RemoveSegmentCommand_RemovesTheGivenSegmentAndClearsHasTrimSegments()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        var segment = vm.TrimSegments[0];

        vm.RemoveSegmentCommand.Execute(segment);

        vm.TrimSegments.Should().BeEmpty();
        vm.HasTrimSegments.Should().BeFalse();
    }

    [Fact]
    public void SaveCommand_WithSegments_PassesEditSettingsWithTrimSegmentsSet()
    {
        EditSettings? saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(5);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);

        vm.SaveCommand.Execute(null);

        saved.Should().NotBeNull();
        saved!.TrimSegments.Should().Equal(new TrimSegment(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void SpeedFactor_DefaultsToOne()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.SpeedFactor.Should().Be(1.0);
    }

    [Fact]
    public void SaveCommand_SpeedFactorChanged_PassesEditSettingsWithSpeedFactorSet()
    {
        EditSettings? saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { })
        {
            SpeedFactor = 1.5
        };

        vm.SaveCommand.Execute(null);

        saved.Should().NotBeNull();
        saved!.SpeedFactor.Should().Be(1.5);
    }

    [Fact]
    public void SaveCommand_NoOperationsEnabled_PassesNullEditSettingsToCallback()
    {
        EditSettings? saved = "sentinel" is null ? null : new EditSettings { MuteAudio = true }; // placeholder overwritten below
        saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { });
        saved = new EditSettings(); // ensure the callback actually runs and overwrites this sentinel

        vm.SaveCommand.Execute(null);

        saved.Should().BeNull();
    }

    [Fact]
    public void SaveCommand_CropEnabled_PassesEditSettingsWithCropSet()
    {
        EditSettings? saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { })
        {
            CropEnabled = true, CropX = 5, CropY = 6, CropWidth = 100, CropHeight = 200
        };

        vm.SaveCommand.Execute(null);

        saved.Should().NotBeNull();
        saved!.Crop.Should().Be(new CropRect(5, 6, 100, 200));
    }

    [Fact]
    public void SaveCommand_AlwaysInvokesOnCancelToCloseTheScreen()
    {
        var cancelCalled = false;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => cancelCalled = true);

        vm.SaveCommand.Execute(null);

        cancelCalled.Should().BeTrue();
    }

    [Fact]
    public void CancelCommand_InvokesOnCancelWithoutCallingOnSave()
    {
        var saveCalled = false;
        var cancelCalled = false;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => saveCalled = true, () => cancelCalled = true);

        vm.CancelCommand.Execute(null);

        saveCalled.Should().BeFalse();
        cancelCalled.Should().BeTrue();
    }

    [Fact]
    public void ResetCommand_AfterLoadingAnEdit_RevertsAllTogglesToOff()
    {
        var edit = new EditSettings
        {
            Crop = new CropRect(1, 1, 100, 100), MuteAudio = true,
            TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)) },
            SpeedFactor = 1.5,
        };
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), edit, new FakeThumbnailService(), _ => { }, () => { });

        vm.ResetCommand.Execute(null);

        vm.CropEnabled.Should().BeFalse();
        vm.MuteAudio.Should().BeFalse();
        vm.CropWidth.Should().Be(1920);
        vm.CropHeight.Should().Be(1080);
        vm.TrimSegments.Should().BeEmpty();
        vm.SpeedFactor.Should().Be(1.0);
    }

    [Fact]
    public async Task LoadPreviewCommand_ThumbnailServiceSucceeds_SetsPreviewImagePath()
    {
        var thumbnailService = new FakeThumbnailService();
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, thumbnailService, _ => { }, () => { });

        await vm.LoadPreviewCommand.ExecuteAsync(null);

        vm.PreviewImagePath.Should().NotBeNull();
        thumbnailService.CallCount.Should().Be(1);
        File.Delete(vm.PreviewImagePath!);
    }

    [Fact]
    public async Task LoadPreviewCommand_ThumbnailServiceThrows_LeavesPreviewImagePathNullWithoutThrowing()
    {
        var thumbnailService = new FakeThumbnailService { Throw = true };
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, thumbnailService, _ => { }, () => { });

        var act = async () => await vm.LoadPreviewCommand.ExecuteAsync(null);

        await act.Should().NotThrowAsync();
        vm.PreviewImagePath.Should().BeNull();
    }

    [Theory]
    [InlineData(WatermarkPosition.TopLeft, 8, 8)]
    [InlineData(WatermarkPosition.TopRight, 432, 8)]
    [InlineData(WatermarkPosition.BottomLeft, 8, 234)]
    [InlineData(WatermarkPosition.BottomRight, 432, 234)]
    public void WatermarkOverlayPosition_EachCornerPosition_ComputesFixedDisplayCoordinates(WatermarkPosition position, double expectedLeft, double expectedTop)
    {
        // 1920x1080 source -> 480x270 preview display area (fixed 480px width, same aspect ratio).
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }) { WatermarkPosition = position };

        vm.WatermarkOverlayLeft.Should().Be(expectedLeft);
        vm.WatermarkOverlayTop.Should().Be(expectedTop);
    }

    [Fact]
    public void CropOverlayRectangle_ScalesFromSourcePixelsToFixedDisplayWidth()
    {
        // 1920-wide source -> 480px display width -> scale factor 0.25.
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            CropX = 100, CropY = 200, CropWidth = 800, CropHeight = 400
        };

        vm.CropOverlayLeft.Should().Be(25);
        vm.CropOverlayTop.Should().Be(50);
        vm.CropOverlayWidth.Should().Be(200);
        vm.CropOverlayHeight.Should().Be(100);
    }

    [Fact]
    public void CropExceedsSourceBounds_CropWithinFrame_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            CropEnabled = true, CropX = 0, CropY = 0, CropWidth = 1920, CropHeight = 1080
        };

        vm.CropExceedsSourceBounds.Should().BeFalse();
    }

    [Fact]
    public void CropExceedsSourceBounds_CropPastRightEdge_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            CropEnabled = true, CropX = 1800, CropY = 0, CropWidth = 500, CropHeight = 500
        };

        vm.CropExceedsSourceBounds.Should().BeTrue();
    }

    [Fact]
    public void AudioTrackOptions_ThreeTracks_ContainsNullPlusZeroOneTwo()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(audioTrackCount: 3), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.AudioTrackOptions.Should().Equal(new int?[] { null, 0, 1, 2 });
    }

    [Fact]
    public void HasMultipleAudioTracks_OneTrack_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(audioTrackCount: 1), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.HasMultipleAudioTracks.Should().BeFalse();
    }

    [Fact]
    public void SaveCommand_WatermarkEnabledButNoImageChosen_PassesNullEditSettings()
    {
        EditSettings? saved = new EditSettings();
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { })
        {
            WatermarkEnabled = true // no WatermarkImagePath set
        };

        vm.SaveCommand.Execute(null);

        saved.Should().BeNull("enabling watermark without choosing a file should not count as a real edit");
    }

    [Fact]
    public void SaveCommand_SpeedFactorWithinToleranceOfOne_TreatedAsNoEdit()
    {
        EditSettings? saved = new EditSettings();
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { })
        {
            SpeedFactor = 1.0003
        };

        vm.SaveCommand.Execute(null);

        saved.Should().BeNull();
    }

    [Fact]
    public void RemoveSegmentCommand_RemovedSegmentsPropertyChangesNoLongerAffectCanSave()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        var removed = vm.TrimSegments[0];
        vm.RemoveSegmentCommand.Execute(removed);

        // Mutating the removed (now-orphaned) segment must not throw and must not resurrect it
        // into CanSave's evaluation — proves the handler was actually detached, not just that the
        // collection no longer contains the item.
        var act = () => removed.Start = TimeSpan.FromSeconds(999);

        act.Should().NotThrow();
        vm.TrimSegments.Should().BeEmpty();
        vm.CanSave.Should().BeTrue();
    }

    [Fact]
    public void HasSpeedChange_DefaultSpeedFactor_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.HasSpeedChange.Should().BeFalse();
    }

    [Fact]
    public void HasSpeedChange_NonDefaultSpeedFactor_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            SpeedFactor = 1.5
        };

        vm.HasSpeedChange.Should().BeTrue();
    }

    [Fact]
    public void CanAddSegment_AfterFirstSegmentReachesSourceDuration_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);

        vm.CanAddSegment.Should().BeFalse();
        vm.AddSegmentCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void CanAddSegment_AfterShorteningTheLastSegmentsEnd_BecomesTrueAgain()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);

        vm.TrimSegments[0].End = TimeSpan.FromSeconds(30);

        vm.CanAddSegment.Should().BeTrue();
        vm.AddSegmentCommand.CanExecute(null).Should().BeTrue();
    }

    private static EncodingSettings MakeEncoding(VideoCodec videoCodec = VideoCodec.H264, int videoBitrateKbps = 4000, int audioBitrateKbps = 128) => new()
    {
        Container = ContainerFormat.Mp4, VideoCodec = videoCodec, AudioCodec = AudioCodec.Aac,
        VideoBitrateKbps = videoBitrateKbps, AudioBitrateKbps = audioBitrateKbps
    };

    [Fact]
    public void Constructor_NoEncodingProvided_SeedsVideoBitrateFromDefault()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.VideoBitrateKbps.Should().Be(4000);
    }

    [Fact]
    public void Constructor_EncodingProvided_SeedsVideoBitrateFromIt()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding(videoBitrateKbps: 7500));

        vm.VideoBitrateKbps.Should().Be(7500);
    }

    [Fact]
    public void IsBitrateSliderEnabled_VideoCodecCopy_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding(videoCodec: VideoCodec.Copy));

        vm.IsBitrateSliderEnabled.Should().BeFalse();
    }

    [Fact]
    public void IsBitrateSliderEnabled_VideoCodecNotCopy_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding(videoCodec: VideoCodec.H265));

        vm.IsBitrateSliderEnabled.Should().BeTrue();
    }

    [Fact]
    public void EstimatedSizeBytes_NoTrimOrSpeed_UsesFullSourceDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(60), 4000, 128));
    }

    [Fact]
    public void EstimatedSizeBytes_WithTrimSegment_UsesTrimmedDurationNotSourceDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());

        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(20);

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(20), 4000, 128));
    }

    [Fact]
    public void EstimatedSizeBytes_WithSpeedFactor_UsesEffectiveOutputDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding())
        {
            SpeedFactor = 2.0
        };

        vm.EstimatedSizeBytes.Should().Be(SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(30), 4000, 128));
    }

    [Fact]
    public void TargetSizeMode_On_ComputesVideoBitrateFromTargetSizeAndTrimmedDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(30);

        vm.TargetSizeMode = true;
        vm.TargetSizeMb = 10;

        vm.VideoBitrateKbps.Should().Be(SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(30), 10L * 1024 * 1024, 128));
        vm.EstimatedSizeBytes.Should().Be(10L * 1024 * 1024);
    }

    [Fact]
    public void Save_VideoBitrateUnchanged_DoesNotInvokeOnEncodingChange()
    {
        EncodingSettings? changed = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding(), e => changed = e);

        vm.SaveCommand.Execute(null);

        changed.Should().BeNull();
    }

    [Fact]
    public void Save_VideoBitrateChanged_InvokesOnEncodingChangeWithUpdatedBitrate()
    {
        EncodingSettings? changed = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding(), e => changed = e)
        {
            VideoBitrateKbps = 9000
        };

        vm.SaveCommand.Execute(null);

        changed.Should().NotBeNull();
        changed!.VideoBitrateKbps.Should().Be(9000);
        changed.Container.Should().Be(ContainerFormat.Mp4, "every other encoding field should be preserved unchanged");
    }

    [Fact]
    public void Reset_RestoresVideoBitrateToOriginalEncodingValue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding(videoBitrateKbps: 5000))
        {
            VideoBitrateKbps = 9000,
            TargetSizeMode = true,
            TargetSizeMb = 100
        };

        vm.ResetCommand.Execute(null);

        vm.VideoBitrateKbps.Should().Be(5000);
        vm.TargetSizeMode.Should().BeFalse();
        vm.TargetSizeMb.Should().Be(25);
    }

    [Fact]
    public void SelectedQualityLevel_Medium_SetsVideoBitrateKbpsTo4000()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());

        vm.SelectedQualityLevel = QualityLevel.Medium;

        vm.VideoBitrateKbps.Should().Be(4000);
    }

    [Fact]
    public void SelectedQualityLevel_Original_UsesSourceBitrate()
    {
        // MakeSource()'s BitrateBps = 1000 -> 1000 / 1000 = 1 kbps.
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding());

        vm.SelectedQualityLevel = QualityLevel.Original;

        vm.VideoBitrateKbps.Should().Be(1);
    }

    [Fact]
    public void ManuallyChangingVideoBitrateKbps_SetsQualityLevelToCustom()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }, MakeEncoding())
        {
            SelectedQualityLevel = QualityLevel.Medium
        };

        vm.VideoBitrateKbps = 3333;

        vm.SelectedQualityLevel.Should().Be(QualityLevel.Custom);
    }
}
