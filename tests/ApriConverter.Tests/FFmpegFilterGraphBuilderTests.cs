using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegFilterGraphBuilderTests
{
    [Fact]
    public void Build_NullEditSettings_ReturnsNull()
    {
        FFmpegFilterGraphBuilder.Build(null, 1920, 1080).Should().BeNull();
    }

    [Fact]
    public void Build_EmptyEditSettings_ReturnsNull()
    {
        FFmpegFilterGraphBuilder.Build(new EditSettings(), 1920, 1080).Should().BeNull();
    }

    [Fact]
    public void Build_CropOnly_ReturnsCropFilter()
    {
        var edit = new EditSettings { Crop = new CropRect(10, 20, 800, 600) };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("crop=800:600:10:20");
    }

    [Fact]
    public void Build_CropExceedingSourceBounds_ClampsToSourceDimensions()
    {
        var edit = new EditSettings { Crop = new CropRect(1800, 1000, 500, 500) };

        // x=1800,y=1000 in a 1920x1080 source leaves only 120x80 available before the edge.
        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("crop=120:80:1800:1000");
    }

    [Fact]
    public void Build_CropOffsetEntirelyPastSourceBounds_ClampsOffsetTooNotJustSize()
    {
        // Audit finding: only Width/Height were ever clamped — X/Y went straight through as
        // Math.Max(0, ...) with no UPPER bound. A crop offset larger than the source frame (the
        // plain numeric TextBoxes on the Edit screen impose no range limit) previously produced
        // an invalid "crop=w:h:5000:5000" filter that ffmpeg rejects outright, failing the whole
        // job despite the UI's own "values are clamped to the frame bounds" promise.
        var edit = new EditSettings { Crop = new CropRect(5000, 5000, 100, 100) };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("crop=1:1:1919:1079");
    }

    [Theory]
    [InlineData(RotationDegrees.Rotate90, "transpose=1")]
    [InlineData(RotationDegrees.Rotate180, "transpose=1,transpose=1")]
    [InlineData(RotationDegrees.Rotate270, "transpose=2")]
    public void Build_RotationOnly_ReturnsTransposeFilter(RotationDegrees rotation, string expected)
    {
        var edit = new EditSettings { Rotation = rotation };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(expected);
    }

    [Fact]
    public void Build_FlipBothOnly_ReturnsHflipVflipInOrder()
    {
        var edit = new EditSettings { FlipHorizontal = true, FlipVertical = true };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("hflip,vflip");
    }

    [Fact]
    public void Build_ColorAdjustmentOnly_ReturnsEqFilterWithOffsetContrastSaturation()
    {
        var edit = new EditSettings { Brightness = 0.2, Contrast = -0.1, Saturation = 0.5 };

        // eq's own contrast/saturation are multipliers around 1.0, not offsets around 0 —
        // EditSettings' -1..1 range is added to 1.0 before being written into the filter string.
        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("eq=brightness=0.2:contrast=0.9:saturation=1.5");
    }

    [Fact]
    public void Build_SubtitlesOnlyNoWatermark_ReturnsPlainSubtitlesFilter()
    {
        var edit = new EditSettings { SubtitleFilePath = "C:\\subs.srt" };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("subtitles=C\\:/subs.srt");
    }

    [Fact]
    public void Build_CropAndSubtitlesNoWatermark_JoinsWithCommaInOrder()
    {
        var edit = new EditSettings { Crop = new CropRect(0, 0, 1280, 720), SubtitleFilePath = "C:\\subs.srt" };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("crop=1280:720:0:0,subtitles=C\\:/subs.srt");
    }

    [Fact]
    public void Build_WatermarkOnlyNoOtherFilters_ReturnsMovieOverlayGraphWithImplicitInLabel()
    {
        var edit = new EditSettings { Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Position = WatermarkPosition.BottomRight, Scale = 0.2, MarginPx = 16 } };

        // sourceWidth=1920 * scale=0.2 = 384px target watermark width.
        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("movie=C\\:/logo.png,scale=384:-1[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
    }

    [Theory]
    [InlineData(WatermarkPosition.TopLeft, "16:16")]
    [InlineData(WatermarkPosition.TopRight, "main_w-overlay_w-16:16")]
    [InlineData(WatermarkPosition.BottomLeft, "16:main_h-overlay_h-16")]
    [InlineData(WatermarkPosition.BottomRight, "main_w-overlay_w-16:main_h-overlay_h-16")]
    [InlineData(WatermarkPosition.Center, "(main_w-overlay_w)/2:(main_h-overlay_h)/2")]
    public void Build_WatermarkPositions_MapToCorrectOverlayExpression(WatermarkPosition position, string expectedPosition)
    {
        var edit = new EditSettings { Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Position = position, Scale = 0.1, MarginPx = 16 } };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be($"movie=C\\:/logo.png,scale=192:-1[wm];[in][wm]overlay={expectedPosition}[out]");
    }

    [Fact]
    public void Build_WatermarkWithOpacityBelowOne_AddsColorchannelmixerToWatermarkChain()
    {
        var edit = new EditSettings { Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, Opacity = 0.5, MarginPx = 16 } };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("movie=C\\:/logo.png,scale=192:-1,format=rgba,colorchannelmixer=aa=0.5[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
    }

    [Fact]
    public void Build_WatermarkWithCropAndEq_ChainsPreFiltersIntoBaseLabelBeforeOverlay()
    {
        var edit = new EditSettings
        {
            Crop = new CropRect(0, 0, 1280, 720),
            Brightness = 0.1,
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 }
        };

        // Cropped width is 1280, not the 1920 source width -> target = 1280*0.1 = 128px, not 192px
        // (see Build_WatermarkWithCrop_ScalesRelativeToCroppedWidthNotSourceWidth for the I4 fix this reflects).
        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "[in]crop=1280:720:0:0,eq=brightness=0.1:contrast=1:saturation=1[base];" +
            "movie=C\\:/logo.png,scale=128:-1[wm];[base][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
    }

    [Fact]
    public void Build_WatermarkAndSubtitles_ChainsSubtitlesAfterOverlay()
    {
        var edit = new EditSettings
        {
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 },
            SubtitleFilePath = "C:\\subs.srt"
        };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "movie=C\\:/logo.png,scale=192:-1[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[ov];" +
            "[ov]subtitles=C\\:/subs.srt[out]");
    }

    [Fact]
    public void Build_SubtitlePathWithBracketsAndComma_EscapesAllFilterMetacharacters()
    {
        var edit = new EditSettings { SubtitleFilePath = "C:\\Media\\Season 1 [1080p], v2\\subs.srt" };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("subtitles=C\\:/Media/Season 1 \\[1080p\\]\\, v2/subs.srt");
    }

    [Fact]
    public void Build_SubtitlePathWithEqualsSign_EscapesIt()
    {
        // Unescaped '=' makes ffmpeg's option parser treat everything after it as a "key=value"
        // option instead of part of the path — a perfectly legal Windows path like this one
        // would otherwise make the whole job fail with a generic "option not found" error.
        var edit = new EditSettings { SubtitleFilePath = "C:\\Media\\cut=final\\subs.srt" };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("subtitles=C\\:/Media/cut\\=final/subs.srt");
    }

    [Fact]
    public void Build_WatermarkPathWithApostrophe_EscapesIt()
    {
        var edit = new EditSettings { Watermark = new WatermarkSettings { ImagePath = "C:\\Logos\\bob's logo.png", Scale = 0.1, MarginPx = 16 } };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("movie=C\\:/Logos/bob\\'s logo.png,scale=192:-1[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
    }

    [Fact]
    public void Build_WatermarkWithCrop_ScalesRelativeToCroppedWidthNotSourceWidth()
    {
        var edit = new EditSettings
        {
            Crop = new CropRect(0, 0, 640, 480),
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 }
        };

        // Cropped width is 640, not the 1920 source width -> target = 640*0.1 = 64px, not 192px.
        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "[in]crop=640:480:0:0[base];movie=C\\:/logo.png,scale=64:-1[wm];[base][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
    }

    [Fact]
    public void Build_WatermarkWithRotate90_ScalesRelativeToPostRotationWidth()
    {
        var edit = new EditSettings
        {
            Rotation = RotationDegrees.Rotate90,
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 }
        };

        // 1920x1080 source rotated 90 degrees becomes 1080 wide -> target = 1080*0.1 = 108px, not 192px.
        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "[in]transpose=1[base];movie=C\\:/logo.png,scale=108:-1[wm];[base][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
    }

    [Fact]
    public void Build_TwoTrimSegments_ReturnsSelectAndSetptsFilterFirst()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) }
        };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("select='between(t,0,5)+between(t,10,15)',setpts=N/FRAME_RATE/TB");
    }

    [Fact]
    public void Build_OneTrimSegment_ProducesNoSelectFilter()
    {
        // The 1-segment case is deliberately NOT handled here — FFmpegArgumentBuilder uses the
        // fast -ss/-t path instead and never asks this builder about a single segment's bounds.
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)) } };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().BeNull();
    }

    [Fact]
    public void Build_TwoSegmentsWithCrop_SegmentSelectComesBeforeCropInTheChain()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) },
            Crop = new CropRect(0, 0, 640, 480)
        };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("select='between(t,0,5)+between(t,10,15)',setpts=N/FRAME_RATE/TB,crop=640:480:0:0");
    }

    [Fact]
    public void Build_SpeedFactorOnly_AppendsSetptsAsPlainCommaFilter()
    {
        var edit = new EditSettings { SpeedFactor = 2.0 };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("setpts=PTS/2");
    }

    [Fact]
    public void Build_SpeedFactorDefaultOne_ReturnsNull()
    {
        var edit = new EditSettings { SpeedFactor = 1.0 };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().BeNull();
    }

    [Fact]
    public void Build_CropAndSpeed_SpeedIsTheLastFilterInTheChain()
    {
        var edit = new EditSettings { Crop = new CropRect(0, 0, 640, 480), SpeedFactor = 0.5 };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be("crop=640:480:0:0,setpts=PTS/0.5");
    }

    [Fact]
    public void Build_WatermarkAndSpeed_RetargetsFinalLabelToInsertSpeedBeforeOut()
    {
        var edit = new EditSettings
        {
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 },
            SpeedFactor = 1.5
        };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "movie=C\\:/logo.png,scale=192:-1[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[prespeed];[prespeed]setpts=PTS/1.5[out]");
    }

    [Fact]
    public void Build_WatermarkSubtitlesAndSpeed_SpeedComesAfterSubtitlesInTheLabelChain()
    {
        var edit = new EditSettings
        {
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Scale = 0.1, MarginPx = 16 },
            SubtitleFilePath = "C:\\subs.srt",
            SpeedFactor = 2.0
        };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "movie=C\\:/logo.png,scale=192:-1[wm];[in][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[ov];" +
            "[ov]subtitles=C\\:/subs.srt[prespeed];[prespeed]setpts=PTS/2[out]");
    }

    [Fact]
    public void BuildAudio_NullEditSettings_ReturnsNull()
    {
        FFmpegFilterGraphBuilder.BuildAudio(null).Should().BeNull();
    }

    [Fact]
    public void BuildAudio_EmptyEditSettings_ReturnsNull()
    {
        FFmpegFilterGraphBuilder.BuildAudio(new EditSettings()).Should().BeNull();
    }

    [Fact]
    public void BuildAudio_OneTrimSegment_ReturnsNull()
    {
        // Same hybrid rule as video: 1 segment uses the fast -ss/-t path, no -af needed for it.
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)) } };

        FFmpegFilterGraphBuilder.BuildAudio(edit).Should().BeNull();
    }

    [Fact]
    public void BuildAudio_TwoTrimSegments_ReturnsAselectAndAsetpts()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) }
        };

        FFmpegFilterGraphBuilder.BuildAudio(edit).Should()
            .Be("aselect='between(t,0,5)+between(t,10,15)',asetpts=N/SR/TB");
    }

    [Fact]
    public void BuildAudio_SpeedFactorOnly_ReturnsAtempo()
    {
        var edit = new EditSettings { SpeedFactor = 1.5 };

        FFmpegFilterGraphBuilder.BuildAudio(edit).Should().Be("atempo=1.5");
    }

    [Fact]
    public void BuildAudio_TwoSegmentsAndSpeed_JoinsBothWithComma()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)) , new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15))},
            SpeedFactor = 2.0
        };

        FFmpegFilterGraphBuilder.BuildAudio(edit).Should()
            .Be("aselect='between(t,0,5)+between(t,10,15)',asetpts=N/SR/TB,atempo=2");
    }

    [Fact]
    public void Build_SegmentsPassedOutOfTimeOrder_SortsThemByStartInTheFilterExpression()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)), new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)) }
        };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should()
            .Be("select='between(t,0,5)+between(t,10,15)',setpts=N/FRAME_RATE/TB");
    }

    [Fact]
    public void BuildAudio_SegmentsPassedOutOfTimeOrder_SortsThemByStartInTheFilterExpression()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)), new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)) }
        };

        FFmpegFilterGraphBuilder.BuildAudio(edit).Should()
            .Be("aselect='between(t,0,5)+between(t,10,15)',asetpts=N/SR/TB");
    }

    [Fact]
    public void Build_SpeedFactorWithinToleranceOfOne_TreatsItAsNoChange()
    {
        var edit = new EditSettings { SpeedFactor = 1.0005 };

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().BeNull();
    }

    [Fact]
    public void BuildAudio_IncludeSegmentSelectFalse_OmitsAselectButKeepsAtempo()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TrimSegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)) },
            SpeedFactor = 1.5
        };

        FFmpegFilterGraphBuilder.BuildAudio(edit, includeSegmentSelect: false).Should().Be("atempo=1.5");
    }
}
