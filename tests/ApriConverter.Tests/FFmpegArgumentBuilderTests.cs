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

    [Theory]
    [InlineData(ContainerFormat.Mp4)]
    [InlineData(ContainerFormat.Mov)]
    public void Build_Mp4OrMovContainer_AddsFaststartMovflag(ContainerFormat container)
    {
        // Real bug this fixes: without "-movflags +faststart", the moov atom (duration + every
        // seek point) is written at the END of an MP4/MOV file, so any player that doesn't fully
        // random-access the file before reporting duration shows the clip stuck at 0:00 and
        // unseekable — reported against a real converted file.
        var encoding = new EncodingSettings
        {
            Container = container,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        var argsList = args.ToList();
        argsList.Should().Contain("-movflags");
        argsList[argsList.IndexOf("-movflags") + 1].Should().Be("+faststart");
    }

    [Theory]
    [InlineData(ContainerFormat.Mkv)]
    [InlineData(ContainerFormat.WebM)]
    [InlineData(ContainerFormat.Avi)]
    [InlineData(ContainerFormat.Flv)]
    [InlineData(ContainerFormat.Wmv)]
    public void Build_NonMp4MovContainer_OmitsFaststartMovflag(ContainerFormat container)
    {
        // -movflags is specific to the mov/mp4/ismv muxer — passing it for any other container's
        // muxer is at best a no-op and at worst an "unrecognized option" failure.
        var encoding = new EncodingSettings
        {
            Container = container,
            VideoCodec = VideoCodec.H264,
            AudioCodec = AudioCodec.Aac,
            VideoBitrateKbps = 4000,
            AudioBitrateKbps = 128
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mkv");

        args.Should().NotContain("-movflags");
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

    [Fact]
    public void Build_NoEditSettings_ProducesIdenticalArgsToPhase1And2()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };

        var withoutEdit = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");
        var withNullEdit = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit: null, sourceWidth: 1920, sourceHeight: 1080);

        withNullEdit.Should().Equal(withoutEdit);
    }

    [Fact]
    public void Build_EditWithCropOnly_AddsVfCropBeforeCodecArgs()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { Crop = new CropRect(0, 0, 1280, 720) };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().ContainInOrder("-vf", "crop=1280:720:0:0");
    }

    [Fact]
    public void Build_EditCropWithOutputResolutionSet_AppendsScaleAfterCropInSameVfValue()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, Width = 640, Height = 360, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { Crop = new CropRect(0, 0, 1280, 720) };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);
        var vfIndex = args.ToList().IndexOf("-vf");

        args[vfIndex + 1].Should().Be("crop=1280:720:0:0,scale=640:360");
    }

    [Fact]
    public void Build_WatermarkWithOutputResolutionSet_InsertsScaleBeforeFinalOutLabel()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, Width = 640, Height = 360, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 } };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);
        var vfIndex = args.ToList().IndexOf("-vf");

        args[vfIndex + 1].Should().Be(
            "movie=C\\:/logo.png,scale=192:-1[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[prescale];[prescale]scale=640:360[out]");
    }

    [Fact]
    public void Build_NoEditAndNoOutputResolution_OmitsVfEntirely()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4");

        args.Should().NotContain("-vf");
    }

    [Fact]
    public void Build_OneTrimSegment_AddsSsBeforeInputAndComputedDurationAfter()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)) } };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);
        var tIndex = args.ToList().IndexOf("-t");

        args.Should().ContainInOrder("-ss", "00:00:05.000", "-i", "in.mp4");
        tIndex.Should().BeGreaterThan(-1);
        args[tIndex + 1].Should().Be("10");
        args.Should().NotContain("-vf");
    }

    [Fact]
    public void Build_TwoTrimSegments_UsesVfSelectInsteadOfSsAndT()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) } };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-ss");
        args.Should().NotContain("-t");
        args.Should().ContainInOrder("-vf", "select='between(t,0,5)+between(t,10,15)',setpts=N/FRAME_RATE/TB");
    }

    [Fact]
    public void Build_MuteAudio_AddsAnInsteadOfCodecArgs()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { MuteAudio = true };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().Contain("-an");
        args.Should().NotContain("-c:a");
    }

    [Fact]
    public void Build_AudioTrackIndexSet_AddsExplicitVideoAndAudioMap()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { AudioTrackIndex = 2 };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().ContainInOrder("-map", "0:v:0", "-map", "0:a:2");
    }

    [Fact]
    public void Build_ReplacementAudioPath_AddsSecondInputAndMapsFromIt()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { ReplacementAudioPath = "C:\\music.mp3" };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().ContainInOrder("-i", "in.mp4", "-i", "C:\\music.mp3");
        args.Should().ContainInOrder("-map", "0:v:0", "-map", "1:a:0");
    }

    [Fact]
    public void Build_MuteAudioWithReplacementPathAlsoSet_DoesNotOpenSecondInputOrMap()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { MuteAudio = true, ReplacementAudioPath = "C:\\music.mp3" };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("C:\\music.mp3");
        args.Should().NotContain("-map");
        args.Should().Contain("-an");
    }

    [Fact]
    public void Build_OneTrimSegmentEndBeforeStart_OmitsTArgumentInsteadOfEmittingNegativeDuration()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10)) } };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-t");
    }

    [Fact]
    public void Build_VideoCopyWithEditFilters_ThrowsInsteadOfProducingAnInvalidFfmpegCommand()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.Copy, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { Crop = new CropRect(0, 0, 640, 480) };

        var act = () => FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Build_VideoCopyWithSingleTrimSegment_ThrowsInsteadOfProducingACorruptStream()
    {
        // A single-segment fast trim uses -ss/-t at the argument level (no -vf), so it slips
        // past the finalVideoFilter-based Copy guard above. Verified empirically against real
        // ffmpeg: -ss before -i combined with -c:v copy can seek to a non-keyframe position,
        // producing an output whose leading frames reference a keyframe that was never copied
        // into the file — corrupted/undecodable until the next real keyframe. Trimming with
        // Copy requires re-encoding to be frame-accurate and keyframe-safe.
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.Copy, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)) } };

        var act = () => FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Build_SpeedFactorSet_AddsAfAtempo()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { SpeedFactor = 1.5 };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().ContainInOrder("-af", "atempo=1.5");
        args.Should().ContainInOrder("-vf", "setpts=PTS/1.5");
    }

    [Fact]
    public void Build_TwoTrimSegments_AddsAfAselect()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) } };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().ContainInOrder("-af", "aselect='between(t,0,5)+between(t,10,15)',asetpts=N/SR/TB");
    }

    [Fact]
    public void Build_NoAfNeeded_OmitsAfEntirely()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { Crop = new CropRect(0, 0, 640, 480) };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-af");
    }

    [Fact]
    public void Build_MuteAudioWithSpeedFactorAlsoSet_OmitsAfSinceAudioIsFullySuppressed()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { MuteAudio = true, SpeedFactor = 2.0 };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-af");
        args.Should().Contain("-an");
    }

    [Fact]
    public void Build_AudioCopyWithSpeedFactor_ThrowsInsteadOfProducingAnInvalidFfmpegCommand()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Copy, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { SpeedFactor = 1.5 };

        var act = () => FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Build_AudioCopyWithTwoTrimSegments_Throws()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Copy, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) } };

        var act = () => FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Build_TwoSegmentsWithReplacementAudio_OmitsAselectFromTheReplacementAudiosFilterChain()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) },
            ReplacementAudioPath = "C:\\music.mp3"
        };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-af");
    }
}
