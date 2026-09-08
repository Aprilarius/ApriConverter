using ApriConverter.Core;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class SourceFormatMapperTests
{
    [Theory]
    [InlineData("C:\\video.mp4", ContainerFormat.Mp4)]
    [InlineData("C:\\video.MP4", ContainerFormat.Mp4)]
    [InlineData("C:\\video.mkv", ContainerFormat.Mkv)]
    [InlineData("C:\\video.avi", ContainerFormat.Avi)]
    [InlineData("C:\\video.mov", ContainerFormat.Mov)]
    [InlineData("C:\\video.webm", ContainerFormat.WebM)]
    [InlineData("C:\\video.flv", ContainerFormat.Flv)]
    [InlineData("C:\\video.wmv", ContainerFormat.Wmv)]
    [InlineData("C:\\video.exoticext", ContainerFormat.Mp4)]
    [InlineData("C:\\noextension", ContainerFormat.Mp4)]
    public void MapContainer_ReturnsExpectedFormat(string filePath, ContainerFormat expected)
    {
        SourceFormatMapper.MapContainer(filePath).Should().Be(expected);
    }

    [Theory]
    [InlineData("h264", VideoCodec.H264)]
    [InlineData("H264", VideoCodec.H264)]
    [InlineData("hevc", VideoCodec.H265)]
    [InlineData("h265", VideoCodec.H265)]
    [InlineData("vp9", VideoCodec.Vp9)]
    [InlineData("av1", VideoCodec.Av1)]
    [InlineData("mpeg4", VideoCodec.H264)]
    [InlineData("", VideoCodec.H264)]
    public void MapVideoCodec_ReturnsExpectedCodec(string videoCodecName, VideoCodec expected)
    {
        SourceFormatMapper.MapVideoCodec(videoCodecName).Should().Be(expected);
    }

    [Theory]
    [InlineData("aac", AudioCodec.Aac)]
    [InlineData("AAC", AudioCodec.Aac)]
    [InlineData("mp3", AudioCodec.Mp3)]
    [InlineData("opus", AudioCodec.Opus)]
    [InlineData("flac", AudioCodec.Aac)]
    [InlineData(null, AudioCodec.Aac)]
    [InlineData("", AudioCodec.Aac)]
    public void MapAudioCodec_ReturnsExpectedCodec(string? audioCodecName, AudioCodec expected)
    {
        SourceFormatMapper.MapAudioCodec(audioCodecName).Should().Be(expected);
    }

    [Theory]
    [InlineData(ContainerFormat.Wmv, ContainerFormat.Mp4)]
    [InlineData(ContainerFormat.Mp4, ContainerFormat.Mp4)]
    [InlineData(ContainerFormat.Mkv, ContainerFormat.Mkv)]
    [InlineData(ContainerFormat.WebM, ContainerFormat.WebM)]
    public void ReconcileContainer_ReturnsExpectedResult(ContainerFormat input, ContainerFormat expected)
    {
        SourceFormatMapper.ReconcileContainer(input).Should().Be(expected);
    }

    [Fact]
    public void ReconcileForContainer_WebMWithNonVpxVideoAndNonOpusAudio_CoercesToVp9AndOpus()
    {
        var (video, audio) = SourceFormatMapper.ReconcileForContainer(ContainerFormat.WebM, VideoCodec.H264, AudioCodec.Aac);

        video.Should().Be(VideoCodec.Vp9);
        audio.Should().Be(AudioCodec.Opus);
    }

    [Fact]
    public void ReconcileForContainer_WebMWithAv1Video_KeepsAv1()
    {
        var (video, _) = SourceFormatMapper.ReconcileForContainer(ContainerFormat.WebM, VideoCodec.Av1, AudioCodec.Aac);

        video.Should().Be(VideoCodec.Av1);
    }

    [Theory]
    [InlineData(VideoCodec.Vp9, VideoCodec.H264)]
    [InlineData(VideoCodec.Av1, VideoCodec.H264)]
    [InlineData(VideoCodec.H264, VideoCodec.H264)]
    [InlineData(VideoCodec.H265, VideoCodec.H265)]
    public void ReconcileForContainer_NonWebMContainer_DowngradesVp9Av1ToH264(VideoCodec input, VideoCodec expected)
    {
        var (video, audio) = SourceFormatMapper.ReconcileForContainer(ContainerFormat.Mp4, input, AudioCodec.Aac);

        video.Should().Be(expected);
        audio.Should().Be(AudioCodec.Aac, "audio is untouched outside WebM");
    }
}
