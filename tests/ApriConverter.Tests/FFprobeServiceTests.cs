using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFprobeServiceTests
{
    [Fact]
    public void ParseProbeJson_ValidJson_ReturnsPopulatedMediaFile()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "sample_ffprobe_output.json"));

        var mediaFile = FFprobeService.ParseProbeJson("C:\\video.mp4", json);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Duration.Should().Be(TimeSpan.FromSeconds(12.345));
        mediaFile.Width.Should().Be(1920);
        mediaFile.Height.Should().Be(1080);
        mediaFile.VideoCodecName.Should().Be("h264");
        mediaFile.AudioCodecName.Should().Be("aac");
        mediaFile.BitrateBps.Should().Be(1_327_000);
        mediaFile.FileSizeBytes.Should().Be(2_048_000);
        mediaFile.AudioTrackCount.Should().Be(1);
    }

    [Fact]
    public void ParseProbeJson_NoVideoStream_ReturnsCorruptedMediaFile()
    {
        var json = """{ "streams": [ { "codec_type": "audio", "codec_name": "aac" } ], "format": { "duration": "1.0" } }""";

        var mediaFile = FFprobeService.ParseProbeJson("C:\\audio_only.mp4", json);

        mediaFile.IsCorrupted.Should().BeTrue();
    }

    [Fact]
    public void ParseProbeJson_InvalidJson_ReturnsCorruptedMediaFileInsteadOfThrowing()
    {
        var mediaFile = FFprobeService.ParseProbeJson("C:\\broken.mp4", "not json at all");

        mediaFile.IsCorrupted.Should().BeTrue();
    }

    [Theory]
    [InlineData("Infinity")]
    [InlineData("NaN")]
    [InlineData("-1.0")]
    [InlineData("99999999999999999999999999")]
    public void ParseProbeJson_NonFiniteOrOutOfRangeDuration_ReturnsCorruptedMediaFileInsteadOfThrowing(string duration)
    {
        var json = $$"""{ "streams": [ { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080 } ], "format": { "duration": "{{duration}}" } }""";

        var act = () => FFprobeService.ParseProbeJson("C:\\weird.mp4", json);

        act.Should().NotThrow();
        act().IsCorrupted.Should().BeTrue();
    }

    [Fact]
    public void ParseProbeJson_MultipleAudioStreams_CountsAllOfThemInAudioTrackCount()
    {
        var json = """
        {
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080 },
            { "codec_type": "audio", "codec_name": "aac" },
            { "codec_type": "audio", "codec_name": "mp3" }
          ],
          "format": { "duration": "10.0", "size": "1000", "bit_rate": "500000" }
        }
        """;

        var mediaFile = FFprobeService.ParseProbeJson("C:\\video.mp4", json);

        mediaFile.AudioTrackCount.Should().Be(2);
    }

    [Fact]
    public void ParseProbeJson_MissingFormatDuration_FallsBackToVideoStreamDuration()
    {
        // Some containers (fragmented MP4, some WebM, output from certain third-party tools
        // like AI upscalers) omit "format.duration" entirely even though the file is perfectly
        // valid and plays fine — ffprobe still reports a per-stream duration in that case.
        // Previously this made the whole file look "corrupted" (Duration=0, Width=0, Height=0),
        // which in turn made conversion progress get stuck at 0% forever: FFmpegProgressParser
        // treats a zero total duration as "can't compute a percentage".
        var json = """
        {
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080, "duration": "42.5" }
          ],
          "format": { "size": "1000", "bit_rate": "500000" }
        }
        """;

        var mediaFile = FFprobeService.ParseProbeJson("C:\\no_format_duration.mp4", json);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Duration.Should().Be(TimeSpan.FromSeconds(42.5));
        mediaFile.Width.Should().Be(1920);
        mediaFile.Height.Should().Be(1080);
    }

    [Fact]
    public void ParseProbeJson_NeitherFormatNorStreamDuration_FallsBackToDurationTsTimesTimeBase()
    {
        // duration_ts + time_base is derived directly from the decoded stream, not container
        // metadata — present far more often than the human-readable "duration" field even on
        // files where BOTH format.duration and stream.duration are missing.
        var json = """
        {
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080,
              "duration_ts": 600000, "time_base": "1/30000" }
          ],
          "format": { "size": "1000", "bit_rate": "500000" }
        }
        """;

        var mediaFile = FFprobeService.ParseProbeJson("C:\\ts_only.mp4", json);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Duration.Should().Be(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void ParseProbeJson_OnlyFrameCountAndFrameRateAvailable_FallsBackToNbFramesOverFrameRate()
    {
        var json = """
        {
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080,
              "nb_frames": "600", "avg_frame_rate": "30000/1001" }
          ],
          "format": { "size": "1000", "bit_rate": "500000" }
        }
        """;

        var mediaFile = FFprobeService.ParseProbeJson("C:\\frames_only.mp4", json);

        mediaFile.IsCorrupted.Should().BeFalse();
        mediaFile.Duration.TotalSeconds.Should().BeApproximately(20.02, 0.01);
    }

    [Fact]
    public void ParseProbeJson_FrameRateIsZeroOverZero_DoesNotThrowAndFallsThroughToCorrupted()
    {
        // ffprobe reports "0/0" for avg_frame_rate when it genuinely doesn't know — a naive
        // division would produce NaN, which must not silently become a "valid" NaN duration.
        var json = """
        {
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080,
              "nb_frames": "600", "avg_frame_rate": "0/0" }
          ],
          "format": { "size": "1000", "bit_rate": "500000" }
        }
        """;

        var act = () => FFprobeService.ParseProbeJson("C:\\zero_frame_rate.mp4", json);

        act.Should().NotThrow();
        act().IsCorrupted.Should().BeTrue();
    }

    [Fact]
    public void ParseProbeJson_AllDurationSourcesMissing_ReturnsCorruptedMediaFile()
    {
        var json = """
        {
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080 }
          ],
          "format": { "size": "1000", "bit_rate": "500000" }
        }
        """;

        var mediaFile = FFprobeService.ParseProbeJson("C:\\truly_no_duration.mp4", json);

        mediaFile.IsCorrupted.Should().BeTrue();
    }

    [Fact]
    public void ParseProbeJson_NoAudioStream_AudioTrackCountIsZero()
    {
        var json = """{ "streams": [ { "codec_type": "video", "codec_name": "h264", "width": 640, "height": 480 } ], "format": { "duration": "1.0", "size": "1", "bit_rate": "1" } }""";

        var mediaFile = FFprobeService.ParseProbeJson("C:\\silent.mp4", json);

        mediaFile.AudioTrackCount.Should().Be(0);
    }
}
