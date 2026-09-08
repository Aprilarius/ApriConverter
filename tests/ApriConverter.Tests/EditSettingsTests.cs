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
}
