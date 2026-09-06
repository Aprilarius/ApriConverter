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
}
