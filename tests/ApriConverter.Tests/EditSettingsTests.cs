using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class EditSettingsTests
{
    [Fact]
    public void DefaultEditSettings_HasNoOperationsEnabled()
    {
        var edit = new EditSettings();

        edit.TrimSegments.Should().BeEmpty();
        edit.SpeedFactor.Should().Be(1.0);
        edit.Crop.Should().BeNull();
        edit.Watermark.Should().BeNull();
        edit.SubtitleFilePath.Should().BeNull();
        edit.AudioTrackIndex.Should().BeNull();
        edit.MuteAudio.Should().BeFalse();
        edit.ReplacementAudioPath.Should().BeNull();
        edit.Brightness.Should().Be(0);
        edit.Contrast.Should().Be(0);
        edit.Saturation.Should().Be(0);
        edit.Rotation.Should().Be(RotationDegrees.None);
        edit.FlipHorizontal.Should().BeFalse();
        edit.FlipVertical.Should().BeFalse();
    }

    [Fact]
    public void TrimSegment_RecordEquality_ComparesByValue()
    {
        var a = new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        var b = new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));

        a.Should().Be(b);
        a.Start.Should().Be(TimeSpan.FromSeconds(1));
        a.End.Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void WatermarkSettings_DefaultsToBottomRightFifteenPercentFullOpacity()
    {
        var watermark = new WatermarkSettings { ImagePath = "C:\\logo.png" };

        watermark.Position.Should().Be(WatermarkPosition.BottomRight);
        watermark.Scale.Should().Be(0.15);
        watermark.Opacity.Should().Be(1.0);
        watermark.MarginPx.Should().Be(16);
    }

    [Fact]
    public void ConversionJob_EditDefaultsToNull()
    {
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = "C:\\a.mp4", Duration = TimeSpan.FromSeconds(10), Width = 1920, Height = 1080,
                VideoCodecName = "h264", BitrateBps = 1000, FileSizeBytes = 1000
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 },
            OutputFilePath = "C:\\out.mp4"
        };

        job.Edit.Should().BeNull();
    }

    [Fact]
    public void EffectiveOutputDuration_NoEditOperations_ReturnsSourceDurationUnchanged()
    {
        var edit = new EditSettings();

        edit.EffectiveOutputDuration(TimeSpan.FromSeconds(60)).Should().Be(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void EffectiveOutputDuration_DoubleSpeed_HalvesTheDuration()
    {
        var edit = new EditSettings { SpeedFactor = 2.0 };

        edit.EffectiveOutputDuration(TimeSpan.FromSeconds(60)).Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void EffectiveOutputDuration_HalfSpeed_DoublesTheDuration()
    {
        var edit = new EditSettings { SpeedFactor = 0.5 };

        edit.EffectiveOutputDuration(TimeSpan.FromSeconds(60)).Should().Be(TimeSpan.FromSeconds(120));
    }

    [Fact]
    public void EffectiveOutputDuration_TwoSegments_SumsTheirDurationsInsteadOfUsingSourceDuration()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) }
        };

        edit.EffectiveOutputDuration(TimeSpan.FromSeconds(60)).Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void EffectiveOutputDuration_SegmentsAndSpeedCombined_AppliesBothInOrder()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(10)) },
            SpeedFactor = 2.0
        };

        edit.EffectiveOutputDuration(TimeSpan.FromSeconds(60)).Should().Be(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(0.4)]
    [InlineData(2.1)]
    [InlineData(0.0)]
    public void SpeedFactor_OutOfRange_ThrowsArgumentOutOfRangeException(double invalidValue)
    {
        var act = () => new EditSettings { SpeedFactor = invalidValue };

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    [InlineData(1.0)]
    public void SpeedFactor_AtOrWithinBounds_DoesNotThrow(double validValue)
    {
        var act = () => new EditSettings { SpeedFactor = validValue };

        act.Should().NotThrow();
    }
}
