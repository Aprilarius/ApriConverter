using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegArgumentBuilderTests
{
    [Fact]
    public void Build_H264WithResolutionAndFps_ProducesExpectedArgs()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            Width = 1280,
            Height = 720,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128,
            Fps = 30
        };

        var args = FFmpegArgumentBuilder.Build("in.mov", encoding, "out.mp4");

        args.Should().ContainInOrder("-i", "in.mov");
        args.Should().Contain("-vf").And.Contain("scale=1280:720");
        args.Should().Contain("-c:v").And.Contain("libx264");
        args.Should().Contain("-b:v").And.Contain("4000k");
        args.Should().Contain("-r").And.Contain("30");
        args.Should().Contain("-c:a").And.Contain("aac");
        args.Should().Contain("-b:a").And.Contain("128k");
        args.Last().Should().Be("out.mp4");
    }

    [Fact]
    public void Build_NoResolutionOverride_OmitsScaleFilter()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H265,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 800,
            AudioBitrateKbps = 96
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().NotContain("-vf");
        args.Should().Contain("-c:v").And.Contain("libx265");
    }

    [Fact]
    public void Build_CopyAudioCodec_OmitsAudioBitrateFlag()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mkv,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Copy,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 0
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mkv");

        args.Should().Contain("-c:a").And.Contain("copy");
        args.Should().NotContain("-b:a");
    }

    [Fact]
    public void Build_HardwareAccelSet_UsesHardwareEncoderNameInsteadOfSoftwareCodec()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128,
            HardwareAccel = HardwareEncoderKind.NvencH264
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().Contain("-c:v").And.Contain("h264_nvenc");
        args.Should().NotContain("libx264");
    }

    [Fact]
    public void Build_NoHardwareAccel_UsesSoftwareCodecAsBefore()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().Contain("-c:v").And.Contain("libx264");
    }

    [Fact]
    public void Build_MaxThreadsSet_AddsThreadsFlag()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128,
            MaxThreads = 4
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().ContainInOrder("-threads", "4");
    }

    [Fact]
    public void Build_MaxThreadsNull_OmitsThreadsFlag()
    {
        var encoding = new EncodingSettings
        {
            Container = ContainerFormat.Mp4,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 6000,
            AudioBitrateKbps = 128
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().NotContain("-threads");
    }
}
