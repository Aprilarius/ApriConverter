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
}
