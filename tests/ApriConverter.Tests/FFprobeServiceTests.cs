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
    public void ParseProbeJson_NoAudioStream_AudioTrackCountIsZero()
    {
        var json = """{ "streams": [ { "codec_type": "video", "codec_name": "h264", "width": 640, "height": 480 } ], "format": { "duration": "1.0", "size": "1", "bit_rate": "1" } }""";

        var mediaFile = FFprobeService.ParseProbeJson("C:\\silent.mp4", json);

        mediaFile.AudioTrackCount.Should().Be(0);
    }
}
