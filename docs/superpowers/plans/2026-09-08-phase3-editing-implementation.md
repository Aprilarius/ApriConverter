# ApriConverter Phase 3 (Editing) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add per-file content editing (trim, crop, image watermark, subtitle burn-in, audio track selection/mute/replace, brightness/contrast/saturation, rotate/flip) on top of the existing Phase 1/2 conversion pipeline, applied in a single ffmpeg pass, surfaced through a new "Редактировать" screen.

**Architecture:** New pure-logic `EditSettings` model (Core) and `FFmpegFilterGraphBuilder` (FFmpeg) compose a single `-vf` filter-graph string that `FFmpegArgumentBuilder` merges with its existing encoding arguments — one ffmpeg invocation per job, no quality loss from double-encoding. A new `IThumbnailService`/`FFmpegThumbnailService` grabs one static preview frame per file. The App layer adds an `EditViewModel` (constructed on demand, not DI-registered, same pattern as `SettingsViewModel`/`BenchmarkViewModel`) and a new `AppSection.Edit` screen with numeric fields plus a lightweight, non-interactive overlay indicator over the static preview.

**Tech Stack:** .NET 8 WPF, CommunityToolkit.Mvvm, xUnit + FluentAssertions, ffmpeg/ffprobe (process-shelling, unchanged from Phase 1/2).

**Spec:** docs/superpowers/specs/2026-09-08-phase3-editing-design.md

## Global Constraints

- .NET 8, C# nullable-reference-types enabled (matches existing projects).
- `ApriConverter.Core` stays pure domain logic — no WPF/FFmpeg/System.Management references.
- TDD: write the failing test, watch it fail for the right reason, then implement.
- `EditSettings = null` (or every field at its default) must produce byte-identical `FFmpegArgumentBuilder.Build(...)` output to Phase 1/2's pre-Phase-3 behavior — this is the backward-compatibility contract every task with FFmpeg-argument changes must preserve.
- Watermark is image-only (PNG/JPG) — no text/drawtext watermark in this phase.
- Subtitles are burn-in only (ffmpeg `subtitles` filter) — no external-track muxing.
- `FFmpegErrorTranslator` needs NO new patterns for this phase: its existing `"No such file or directory"` pattern already covers a missing watermark/subtitle/replacement-audio file at conversion time (verified by reading its current pattern list — do not add new patterns unless a real integration test in this plan shows a genuinely different ffmpeg error string).
- Editing settings are per-file (`ConversionJob.Edit`), never applied queue-wide.
- No live video playback anywhere in this phase — preview is one static JPEG frame; overlay indicators over it are computed in the ViewModel from fixed constants (§ Task 9), not from runtime `ActualWidth`/`ActualHeight` bindings.
- **Deviation from spec §4 ruling:** the spec's overlay described two-way drag binding ("движение overlay двигает числа и наоборот"). This plan implements the overlay as **read-only, numeric-fields-drive-the-display-only** (crop rectangle and watermark badge update live as the user types, but cannot be dragged). Dragging a `Rectangle` inside a `Canvas` with mouse-event handlers wired back into `EditViewModel` state is real, hard-to-unit-test WPF interaction code with meaningfully higher regression risk than the rest of this plan's testable-by-string-assertion approach; it is deferred to Phase 4 ("продвинутое редактирование") rather than attempted here. The spec doc has been amended with a matching implementation note.
- **Deviation from spec §2.2 ruling:** the spec named `QueueViewModel.OpenEditor(Guid jobId)` as the entry point. This plan places `OpenEditor` on `MainViewModel` instead (Task 8), because it needs to construct an `EditViewModel` (which depends on `IThumbnailService`, not something `QueueViewModel` has any other reason to depend on) and flip `NavigationViewModel.CurrentSection` — both are composition-root concerns `MainViewModel` already owns (see its existing `Settings`/`Benchmark` manual-construction pattern). `QueueViewModel` itself only gained the narrower `GetJob`/`SetJobEdit` methods Task 8's `OpenEditor` calls into. The spec doc has been amended with a matching implementation note.

---

### Task 1: Core edit models

**Files:**
- Create: `src/ApriConverter.Core/Models/EditSettings.cs`
- Create: `src/ApriConverter.Core/Models/CropRect.cs`
- Create: `src/ApriConverter.Core/Models/WatermarkSettings.cs`
- Modify: `src/ApriConverter.Core/Models/ConversionJob.cs`
- Test: `tests/ApriConverter.Tests/EditSettingsTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `EditSettings` record, `CropRect(int X, int Y, int Width, int Height)`, `WatermarkSettings` record, `WatermarkPosition`/`RotationDegrees` enums, `ConversionJob.Edit` (`EditSettings?`) — consumed by every later task in this plan.

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/EditSettingsTests.cs`:
```csharp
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

        edit.TrimStart.Should().BeNull();
        edit.TrimEnd.Should().BeNull();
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
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter EditSettingsTests`
Expected: FAIL — `EditSettings`/`CropRect`/`WatermarkSettings`/`RotationDegrees`/`WatermarkPosition`/`ConversionJob.Edit` don't exist yet.

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/Models/CropRect.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record CropRect(int X, int Y, int Width, int Height);
```

`src/ApriConverter.Core/Models/WatermarkSettings.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum WatermarkPosition { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public sealed record WatermarkSettings
{
    public required string ImagePath { get; init; }
    public WatermarkPosition Position { get; init; } = WatermarkPosition.BottomRight;
    public double Scale { get; init; } = 0.15;
    public double Opacity { get; init; } = 1.0;
    public int MarginPx { get; init; } = 16;
}
```

`src/ApriConverter.Core/Models/EditSettings.cs`:
```csharp
namespace ApriConverter.Core.Models;

public enum RotationDegrees { None, Rotate90, Rotate180, Rotate270 }

public sealed record EditSettings
{
    public TimeSpan? TrimStart { get; init; }
    public TimeSpan? TrimEnd { get; init; }
    public CropRect? Crop { get; init; }
    public WatermarkSettings? Watermark { get; init; }
    public string? SubtitleFilePath { get; init; }
    public int? AudioTrackIndex { get; init; }
    public bool MuteAudio { get; init; }
    public string? ReplacementAudioPath { get; init; }
    public double Brightness { get; init; }
    public double Contrast { get; init; }
    public double Saturation { get; init; }
    public RotationDegrees Rotation { get; init; } = RotationDegrees.None;
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
}
```

Modify `src/ApriConverter.Core/Models/ConversionJob.cs` — add one property to the existing `ConversionJob` class, after `ErrorMessage`:
```csharp
    public EditSettings? Edit { get; set; }
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter EditSettingsTests`
Expected: PASS (3 tests). Then run `dotnet test` (full suite) to confirm the new `ConversionJob.Edit` property doesn't break any existing `new ConversionJob { ... }` construction across the test suite (it's optional/nullable with no `required` modifier, so no existing call site should need changes — confirm this is actually true).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/Models/EditSettings.cs src/ApriConverter.Core/Models/CropRect.cs src/ApriConverter.Core/Models/WatermarkSettings.cs src/ApriConverter.Core/Models/ConversionJob.cs tests/ApriConverter.Tests/EditSettingsTests.cs
git commit -m "feat(core): add EditSettings, CropRect, WatermarkSettings models"
```

---

### Task 2: FFmpegFilterGraphBuilder — pure filter-graph string construction

**Files:**
- Create: `src/ApriConverter.FFmpeg/FFmpegFilterGraphBuilder.cs`
- Test: `tests/ApriConverter.Tests/FFmpegFilterGraphBuilderTests.cs`

**Interfaces:**
- Consumes: `EditSettings`, `CropRect`, `WatermarkSettings`, `WatermarkPosition`, `RotationDegrees` (Task 1).
- Produces: `FFmpegFilterGraphBuilder.Build(EditSettings? edit, int sourceWidth, int sourceHeight) -> string?` (the `-vf` value, or `null` if nothing to apply) — consumed by `FFmpegArgumentBuilder` (Task 3).

This is the highest-risk pure-logic task in this plan — ffmpeg filter-graph syntax has real footguns (implicit vs. explicit pad labels). Test every operation individually AND in the two combinations that change the graph's shape (watermark present vs. absent).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/FFmpegFilterGraphBuilderTests.cs`:
```csharp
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

        FFmpegFilterGraphBuilder.Build(edit, 1920, 1080).Should().Be(
            "[in]crop=1280:720:0:0,eq=brightness=0.1:contrast=1:saturation=1[base];" +
            "movie=C\\:/logo.png,scale=192:-1[wm];[base][wm]overlay=main_w-overlay_w-16:main_h-overlay_h-16[out]");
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
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegFilterGraphBuilderTests`
Expected: FAIL — `FFmpegFilterGraphBuilder` does not exist.

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.FFmpeg/FFmpegFilterGraphBuilder.cs`:
```csharp
using System.Globalization;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

/// <summary>Builds the single `-vf` filter-graph string for FFmpegArgumentBuilder from an
/// EditSettings. Pure string construction — no process I/O, no file access. Watermark overlay
/// is the only operation needing explicit ffmpeg pad labels (movie= is a second source inside
/// the graph); every other operation is a plain comma-chained filter that ffmpeg auto-wraps
/// with implicit [in]/[out] labels.</summary>
public static class FFmpegFilterGraphBuilder
{
    public static string? Build(EditSettings? edit, int sourceWidth, int sourceHeight)
    {
        if (edit is null) return null;

        var preFilters = BuildPreOverlayFilters(edit, sourceWidth, sourceHeight);

        if (edit.Watermark is WatermarkSettings watermark)
            return BuildWithWatermark(edit, watermark, preFilters, sourceWidth);

        var allFilters = new List<string>(preFilters);
        if (edit.SubtitleFilePath is string subtitlePath)
            allFilters.Add($"subtitles={EscapeFilterPath(subtitlePath)}");

        return allFilters.Count > 0 ? string.Join(",", allFilters) : null;
    }

    private static List<string> BuildPreOverlayFilters(EditSettings edit, int sourceWidth, int sourceHeight)
    {
        var filters = new List<string>();

        if (edit.Crop is CropRect crop)
        {
            var x = Math.Max(0, crop.X);
            var y = Math.Max(0, crop.Y);
            var w = Math.Max(1, Math.Min(crop.Width, sourceWidth - x));
            var h = Math.Max(1, Math.Min(crop.Height, sourceHeight - y));
            filters.Add(FormattableString.Invariant($"crop={w}:{h}:{x}:{y}"));
        }

        switch (edit.Rotation)
        {
            case RotationDegrees.Rotate90: filters.Add("transpose=1"); break;
            case RotationDegrees.Rotate180: filters.Add("transpose=1,transpose=1"); break;
            case RotationDegrees.Rotate270: filters.Add("transpose=2"); break;
        }
        if (edit.FlipHorizontal) filters.Add("hflip");
        if (edit.FlipVertical) filters.Add("vflip");

        if (edit.Brightness != 0 || edit.Contrast != 0 || edit.Saturation != 0)
        {
            var contrast = 1.0 + edit.Contrast;
            var saturation = 1.0 + edit.Saturation;
            filters.Add(FormattableString.Invariant($"eq=brightness={edit.Brightness}:contrast={contrast}:saturation={saturation}"));
        }

        return filters;
    }

    private static string BuildWithWatermark(EditSettings edit, WatermarkSettings watermark, List<string> preFilters, int sourceWidth)
    {
        var targetWidthPx = Math.Max(1, (int)Math.Round(sourceWidth * watermark.Scale));
        var watermarkChain = FormattableString.Invariant($"movie={EscapeFilterPath(watermark.ImagePath)},scale={targetWidthPx}:-1");
        if (watermark.Opacity < 1.0)
            watermarkChain += FormattableString.Invariant($",format=rgba,colorchannelmixer=aa={watermark.Opacity}");

        var position = OverlayPosition(watermark.Position, watermark.MarginPx);
        var hasPreFilters = preFilters.Count > 0;
        var basePrefix = hasPreFilters ? $"[in]{string.Join(",", preFilters)}[base];" : "";
        var overlayInputLabel = hasPreFilters ? "[base]" : "[in]";
        var overlayOutLabel = edit.SubtitleFilePath is not null ? "[ov]" : "[out]";

        var graph = $"{basePrefix}{watermarkChain}[wm];{overlayInputLabel}[wm]overlay={position}{overlayOutLabel}";

        if (edit.SubtitleFilePath is string subtitlePath)
            graph += $";[ov]subtitles={EscapeFilterPath(subtitlePath)}[out]";

        return graph;
    }

    private static string OverlayPosition(WatermarkPosition position, int margin) => position switch
    {
        WatermarkPosition.TopLeft => $"{margin}:{margin}",
        WatermarkPosition.TopRight => $"main_w-overlay_w-{margin}:{margin}",
        WatermarkPosition.BottomLeft => $"{margin}:main_h-overlay_h-{margin}",
        WatermarkPosition.BottomRight => $"main_w-overlay_w-{margin}:main_h-overlay_h-{margin}",
        WatermarkPosition.Center => "(main_w-overlay_w)/2:(main_h-overlay_h)/2",
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };

    /// <summary>ffmpeg filter-option paths need forward slashes and an escaped drive-letter
    /// colon (Windows "C:\..." paths would otherwise be parsed as a filter-option separator).</summary>
    private static string EscapeFilterPath(string path) => path.Replace('\\', '/').Replace(":", "\\:");
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegFilterGraphBuilderTests`
Expected: PASS (16 tests).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegFilterGraphBuilder.cs tests/ApriConverter.Tests/FFmpegFilterGraphBuilderTests.cs
git commit -m "feat(ffmpeg): add FFmpegFilterGraphBuilder for edit-operation filter graphs"
```

---

### Task 3: Wire EditSettings into FFmpegArgumentBuilder and FFmpegProcessRunner

**Files:**
- Modify: `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`
- Modify: `src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs:24`
- Modify: `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`

**Interfaces:**
- Consumes: `FFmpegFilterGraphBuilder.Build` (Task 2), `EditSettings` (Task 1), `ConversionJob.Edit`/`.Source` (Task 1/Phase 1).
- Produces: `FFmpegArgumentBuilder.Build(string, EncodingSettings, string, EditSettings? edit = null, int sourceWidth = 0, int sourceHeight = 0) -> IReadOnlyList<string>` (new optional trailing parameters — every Phase 1/2 call site with 3 args keeps compiling and behaving identically) — consumed by `FFmpegProcessRunner` (this task) and `FFmpegHardwareBenchmarkService`/other test call sites (unaffected, they never pass the new params).

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs` (inside the existing class):
```csharp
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
    public void Build_TrimStartOnly_AddsSsBeforeInput()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimStart = TimeSpan.FromSeconds(5) };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().ContainInOrder("-ss", "00:00:05.000", "-i", "in.mp4");
        args.Should().NotContain("-t");
    }

    [Fact]
    public void Build_TrimStartAndEnd_AddsSsBeforeInputAndComputedDurationAfter()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimStart = TimeSpan.FromSeconds(5), TrimEnd = TimeSpan.FromSeconds(15) };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);
        var tIndex = args.ToList().IndexOf("-t");

        args.Should().ContainInOrder("-ss", "00:00:05.000", "-i", "in.mp4");
        tIndex.Should().BeGreaterThan(-1);
        args[tIndex + 1].Should().Be("10");
    }

    [Fact]
    public void Build_TrimEndOnly_AddsDurationWithoutSs()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimEnd = TimeSpan.FromSeconds(8) };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-ss");
        args.Should().ContainInOrder("-t", "8");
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
```
Add `using ApriConverter.Core.Models;` to the test file if `EditSettings`/`CropRect`/`WatermarkSettings` aren't already resolvable (they live in the same namespace already imported for `EncodingSettings`/`VideoCodec`, so likely no new using needed — check first).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: FAIL — `Build` doesn't accept 4-6 arguments yet.

- [ ] **Step 3: Modify the implementation**

Replace the full contents of `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`'s `Build` method (keep `MapVideoCodec`/`MapAudioCodec` unchanged) with:
```csharp
    public static IReadOnlyList<string> Build(string inputFilePath, EncodingSettings encoding, string outputFilePath, EditSettings? edit = null, int sourceWidth = 0, int sourceHeight = 0)
    {
        var args = new List<string> { "-y" };

        if (edit?.TrimStart is TimeSpan trimStart)
        {
            args.Add("-ss");
            args.Add(trimStart.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture));
        }

        args.Add("-i");
        args.Add(inputFilePath);

        var hasReplacementAudio = edit?.ReplacementAudioPath is not null;
        if (edit?.ReplacementAudioPath is string replacementAudioPath)
        {
            args.Add("-i");
            args.Add(replacementAudioPath);
        }

        if (edit?.TrimEnd is TimeSpan trimEnd)
        {
            var duration = edit.TrimStart is TimeSpan startForDuration ? trimEnd - startForDuration : trimEnd;
            args.Add("-t");
            args.Add(duration.TotalSeconds.ToString(CultureInfo.InvariantCulture));
        }

        var editFilterChain = FFmpegFilterGraphBuilder.Build(edit, sourceWidth, sourceHeight);
        var finalVideoFilter = CombineWithOutputScale(editFilterChain, encoding.Width, encoding.Height);
        if (finalVideoFilter is not null)
        {
            args.Add("-vf");
            args.Add(finalVideoFilter);
        }

        if (hasReplacementAudio)
        {
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add("1:a:0");
        }
        else if (edit?.AudioTrackIndex is int audioTrackIndex)
        {
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add($"0:a:{audioTrackIndex}");
        }

        args.Add("-c:v");
        args.Add(encoding.HardwareAccel is HardwareEncoderKind hw ? HardwareEncoderNames.For(hw) : MapVideoCodec(encoding.VideoCodec));

        if (encoding.VideoCodec != VideoCodec.Copy)
        {
            args.Add("-b:v");
            args.Add($"{encoding.VideoBitrateKbps}k");
        }

        if (encoding.Fps is double fps)
        {
            args.Add("-r");
            args.Add(fps.ToString(CultureInfo.InvariantCulture));
        }

        if (encoding.MaxThreads is int maxThreads)
        {
            args.Add("-threads");
            args.Add(maxThreads.ToString(CultureInfo.InvariantCulture));
        }

        if (edit?.MuteAudio == true)
        {
            args.Add("-an");
        }
        else
        {
            args.Add("-c:a");
            args.Add(MapAudioCodec(encoding.AudioCodec));

            if (encoding.AudioCodec != AudioCodec.Copy)
            {
                args.Add("-b:a");
                args.Add($"{encoding.AudioBitrateKbps}k");
            }
        }

        args.Add(outputFilePath);
        return args;
    }

    private static string? CombineWithOutputScale(string? editFilterChain, int? outputWidth, int? outputHeight)
    {
        if (outputWidth is not int w || outputHeight is not int h)
            return editFilterChain;

        var scale = FormattableString.Invariant($"scale={w}:{h}");
        if (editFilterChain is null)
            return scale;

        if (editFilterChain.Contains("[out]"))
        {
            // Explicit-label graph (watermark path) — retarget the final label to [prescale]
            // and append the output-resolution scale as the graph's new terminal step.
            var withoutFinalLabel = editFilterChain.Replace("[out]", "[prescale]");
            return $"{withoutFinalLabel};[prescale]{scale}[out]";
        }

        return $"{editFilterChain},{scale}";
    }
```
Add `using ApriConverter.Core.Models;` to the top of the file if not already present (it already is, per the existing `EncodingSettings` usage).

Modify `src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs:24` — change:
```csharp
        var args = FFmpegArgumentBuilder.Build(job.Source.FilePath, job.Encoding, job.OutputFilePath);
```
to:
```csharp
        var args = FFmpegArgumentBuilder.Build(job.Source.FilePath, job.Encoding, job.OutputFilePath, job.Edit, job.Source.Width, job.Source.Height);
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: PASS (all pre-existing Phase 1/2 tests plus 11 new ones — the `Build_NoEditSettings_ProducesIdenticalArgsToPhase1And2` test is the backward-compatibility guard). Then run the FULL suite (`dotnet test`) to confirm `FFmpegProcessRunnerTests`/`FFmpegHardwareBenchmarkServiceTests` (which also call ffmpeg end-to-end) still pass unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs src/ApriConverter.FFmpeg/FFmpegProcessRunner.cs tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs
git commit -m "feat(ffmpeg): wire EditSettings into FFmpegArgumentBuilder and FFmpegProcessRunner"
```

---

### Task 4: MediaFile.AudioTrackCount

**Files:**
- Modify: `src/ApriConverter.Core/Models/MediaFile.cs`
- Modify: `src/ApriConverter.FFmpeg/FFprobeService.cs`
- Modify: `tests/ApriConverter.Tests/FFprobeServiceTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `MediaFile.AudioTrackCount` (`int`) — consumed by `MainViewModel.OpenEditor`/`EditViewModel` (Task 8) for the audio-track picker.

- [ ] **Step 1: Write the failing tests**

Modify the existing `ParseProbeJson_ValidJson_ReturnsPopulatedMediaFile` test in `tests/ApriConverter.Tests/FFprobeServiceTests.cs` — add one assertion after the existing `mediaFile.FileSizeBytes.Should().Be(2_048_000);` line:
```csharp
        mediaFile.AudioTrackCount.Should().Be(1);
```
Then add a new test to the same class:
```csharp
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
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFprobeServiceTests`
Expected: FAIL — `MediaFile.AudioTrackCount` doesn't exist.

- [ ] **Step 3: Write the implementation**

Modify `src/ApriConverter.Core/Models/MediaFile.cs` — add one property after `FileSizeBytes`:
```csharp
    public int AudioTrackCount { get; init; }
```

Modify `src/ApriConverter.FFmpeg/FFprobeService.cs`'s `ParseProbeJson` method — replace the stream-scanning loop:
```csharp
            JsonElement? videoStream = null;
            JsonElement? audioStream = null;
            foreach (var stream in streams.EnumerateArray())
            {
                var codecType = stream.GetProperty("codec_type").GetString();
                if (codecType == "video" && videoStream is null) videoStream = stream;
                else if (codecType == "audio" && audioStream is null) audioStream = stream;
            }
```
with:
```csharp
            JsonElement? videoStream = null;
            JsonElement? audioStream = null;
            var audioTrackCount = 0;
            foreach (var stream in streams.EnumerateArray())
            {
                var codecType = stream.GetProperty("codec_type").GetString();
                if (codecType == "video" && videoStream is null) videoStream = stream;
                else if (codecType == "audio")
                {
                    if (audioStream is null) audioStream = stream;
                    audioTrackCount++;
                }
            }
```
Then add `AudioTrackCount = audioTrackCount,` to the `return new MediaFile { ... }` object initializer (any position, e.g. right after `AudioCodecName = ...,`). `CorruptedMediaFile` needs no change — its `MediaFile` initializer doesn't set `AudioTrackCount`, which defaults to `0`, correctly representing "no known audio tracks" for a corrupted file.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFprobeServiceTests`
Expected: PASS (existing tests + 2 new ones).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/Models/MediaFile.cs src/ApriConverter.FFmpeg/FFprobeService.cs tests/ApriConverter.Tests/FFprobeServiceTests.cs
git commit -m "feat(ffmpeg): count audio tracks in FFprobeService, expose via MediaFile.AudioTrackCount"
```

---

### Task 5: IThumbnailService / FFmpegThumbnailService

**Files:**
- Create: `src/ApriConverter.Core/Abstractions/IThumbnailService.cs`
- Create: `src/ApriConverter.FFmpeg/FFmpegThumbnailService.cs`
- Test: `tests/ApriConverter.Tests/FFmpegThumbnailServiceTests.cs`

**Interfaces:**
- Consumes: `IFFmpegLocator` (Phase 1).
- Produces: `IThumbnailService.GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default) -> Task`, `FFmpegThumbnailService : IThumbnailService` — consumed by `App.xaml.cs` DI (Task 8) and `EditViewModel` (Task 7).

- [ ] **Step 1: Write the implementation**

`src/ApriConverter.Core/Abstractions/IThumbnailService.cs`:
```csharp
namespace ApriConverter.Core.Abstractions;

public interface IThumbnailService
{
    Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default);
}
```

`src/ApriConverter.FFmpeg/FFmpegThumbnailService.cs`:
```csharp
using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegThumbnailService : IThumbnailService
{
    private readonly IFFmpegLocator _locator;

    public FFmpegThumbnailService(IFFmpegLocator locator)
    {
        _locator = locator;
    }

    public async Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();

        var psi = new ProcessStartInfo(paths.FFmpegExePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-y", "-ss", atTime.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture), "-i", sourceFilePath, "-frames:v", "1", outputImagePath })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process is null) throw new InvalidOperationException("Failed to start ffmpeg for thumbnail generation");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
            throw new FFmpegConversionException("Не удалось создать превью-кадр");
    }
}
```

- [ ] **Step 2: Write and run a real integration test**

`tests/ApriConverter.Tests/FFmpegThumbnailServiceTests.cs`:
```csharp
using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegThumbnailServiceTests : IDisposable
{
    private readonly string _repoRoot;
    private readonly string _settingsFile = Path.Combine(Path.GetTempPath(), $"apriconverter-thumb-{Guid.NewGuid()}.json");
    private readonly string _outputPath = Path.Combine(Path.GetTempPath(), $"apriconverter-thumb-{Guid.NewGuid()}.jpg");
    private readonly bool _ffmpegAvailable;
    private readonly string _sampleVideoPath;

    public FFmpegThumbnailServiceTests()
    {
        _repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        _ffmpegAvailable = File.Exists(Path.Combine(_repoRoot, "tools", "ffmpeg", "ffmpeg.exe"));
        _sampleVideoPath = Path.Combine(Path.GetTempPath(), $"apriconverter-thumbsrc-{Guid.NewGuid()}.mp4");
    }

    [SkippableFact]
    public async Task GenerateThumbnailAsync_RealFFmpeg_ProducesNonEmptyJpegFile()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        // Generate a tiny 2-second source clip via ffmpeg's own testsrc so this test needs no
        // checked-in binary sample video, matching the pattern already used by FFmpegHardwareEncoderProbeTests.
        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var paths = locator.Locate()!;
        var generatePsi = new System.Diagnostics.ProcessStartInfo(paths.FFmpegExePath) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-y", "-f", "lavfi", "-i", "testsrc=duration=2:size=320x240:rate=25", _sampleVideoPath })
            generatePsi.ArgumentList.Add(arg);
        using (var generateProcess = System.Diagnostics.Process.Start(generatePsi)!)
            await generateProcess.WaitForExitAsync();

        var service = new FFmpegThumbnailService(locator);

        await service.GenerateThumbnailAsync(_sampleVideoPath, TimeSpan.FromSeconds(1), _outputPath);

        File.Exists(_outputPath).Should().BeTrue();
        new FileInfo(_outputPath).Length.Should().BeGreaterThan(0);
    }

    public void Dispose()
    {
        if (File.Exists(_settingsFile)) File.Delete(_settingsFile);
        if (File.Exists(_outputPath)) File.Delete(_outputPath);
        if (File.Exists(_sampleVideoPath)) File.Delete(_sampleVideoPath);
    }
}
```

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegThumbnailServiceTests`
Expected: PASS (1 test), or SKIPPED if `tools/ffmpeg` binaries are absent.

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.Core/Abstractions/IThumbnailService.cs src/ApriConverter.FFmpeg/FFmpegThumbnailService.cs tests/ApriConverter.Tests/FFmpegThumbnailServiceTests.cs
git commit -m "feat(ffmpeg): add IThumbnailService/FFmpegThumbnailService for edit-screen previews"
```

---

### Task 6: QueueViewModel — job lookup and edit-settings assignment

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/QueueViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/JobItemViewModel.cs`
- Modify: `tests/ApriConverter.Tests/QueueViewModelTests.cs`

**Interfaces:**
- Consumes: `ConversionJob.Edit` (Task 1).
- Produces: `QueueViewModel.GetJob(Guid jobId) -> ConversionJob?`, `QueueViewModel.SetJobEdit(Guid jobId, EditSettings? edit)`, `JobItemViewModel.HasEdit` (`bool`) — consumed by `MainViewModel.OpenEditor` (Task 8) and `MainWindow.xaml`'s queue-row edit indicator (Task 9).

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/QueueViewModelTests.cs`:
```csharp
    [Fact]
    public async Task GetJob_ExistingJobId_ReturnsTheJob()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");

        var job = vm.GetJob(vm.Items[0].JobId);

        job.Should().NotBeNull();
        job!.Source.FilePath.Should().Be("C:\\a.mp4");
    }

    [Fact]
    public async Task GetJob_UnknownJobId_ReturnsNull()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);

        vm.GetJob(Guid.NewGuid()).Should().BeNull();
    }

    [Fact]
    public async Task SetJobEdit_ExistingJob_UpdatesJobAndRefreshesItemViewModel()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        var jobId = vm.Items[0].JobId;
        var edit = new EditSettings { MuteAudio = true };

        vm.SetJobEdit(jobId, edit);

        vm.GetJob(jobId)!.Edit.Should().Be(edit);
        vm.Items[0].HasEdit.Should().BeTrue();
    }

    [Fact]
    public async Task SetJobEdit_NullEdit_ClearsHasEdit()
    {
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), new FakeSettingsStoreForQueueViewModelTests()) { OutputFolder = "C:\\Output" };
        var vm = new QueueViewModel(new FakeMediaProbe(), new FakeConversionEngine(), outputSettings);
        await vm.AddFileCommand.ExecuteAsync("C:\\a.mp4");
        var jobId = vm.Items[0].JobId;
        vm.SetJobEdit(jobId, new EditSettings { MuteAudio = true });

        vm.SetJobEdit(jobId, null);

        vm.Items[0].HasEdit.Should().BeFalse();
    }
```
(`FakeMediaProbe`, `FakeConversionEngine`, `FakeSettingsStoreForQueueViewModelTests` are existing file-scoped fakes already in this test file from Phases 1-2 — reuse as-is. Add `using ApriConverter.Core.Models;` if `EditSettings` isn't already resolvable — it's likely already imported via the existing `EncodingSettings`/`VideoCodec` usages in this file.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter QueueViewModelTests`
Expected: FAIL — `GetJob`/`SetJobEdit`/`JobItemViewModel.HasEdit` don't exist yet.

- [ ] **Step 3: Write the implementation**

In `src/ApriConverter.App/ViewModels/QueueViewModel.cs`, add these two public methods (e.g. right after `Configure`):
```csharp
    public ConversionJob? GetJob(Guid jobId) => _jobsById.TryGetValue(jobId, out var job) ? job : null;

    public void SetJobEdit(Guid jobId, EditSettings? edit)
    {
        if (!_jobsById.TryGetValue(jobId, out var job)) return;
        job.Edit = edit;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }
```

In `src/ApriConverter.App/ViewModels/JobItemViewModel.cs`, add one observable property and update `RefreshFromJob`:
```csharp
    [ObservableProperty] private bool _hasEdit;
```
In `RefreshFromJob()`, add:
```csharp
        HasEdit = _job.Edit is not null;
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter QueueViewModelTests`
Expected: PASS (all pre-existing tests + 4 new ones).

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/QueueViewModel.cs src/ApriConverter.App/ViewModels/JobItemViewModel.cs tests/ApriConverter.Tests/QueueViewModelTests.cs
git commit -m "feat(app): add QueueViewModel.GetJob/SetJobEdit and JobItemViewModel.HasEdit"
```

---

### Task 7: EditViewModel

**Files:**
- Create: `src/ApriConverter.App/ViewModels/EditViewModel.cs`
- Test: `tests/ApriConverter.Tests/EditViewModelTests.cs`

**Interfaces:**
- Consumes: `EditSettings`/`CropRect`/`WatermarkSettings`/`WatermarkPosition`/`RotationDegrees` (Task 1), `IThumbnailService` (Task 5), `MediaFile` (Phase 1, extended Task 4).
- Produces: `EditViewModel` with all fields below, `RunCommand`-style commands `LoadPreviewCommand`/`SaveCommand`/`CancelCommand`/`ResetCommand`/`BrowseWatermarkImageCommand`/`BrowseSubtitleFileCommand`/`BrowseReplacementAudioCommand` — consumed by `MainViewModel.OpenEditor` (Task 8) and `MainWindow.xaml`'s Edit section (Task 10).

- [ ] **Step 1: Write the failing tests**

`tests/ApriConverter.Tests/EditViewModelTests.cs`:
```csharp
using ApriConverter.App.ViewModels;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

file sealed class FakeThumbnailService : IThumbnailService
{
    public int CallCount { get; private set; }
    public bool Throw { get; set; }

    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default)
    {
        CallCount++;
        if (Throw) throw new InvalidOperationException("simulated thumbnail failure");
        File.WriteAllBytes(outputImagePath, new byte[] { 1, 2, 3 });
        return Task.CompletedTask;
    }
}

public class EditViewModelTests
{
    private static MediaFile MakeSource(int audioTrackCount = 1) => new()
    {
        FilePath = "C:\\video.mp4", Duration = TimeSpan.FromSeconds(60), Width = 1920, Height = 1080,
        VideoCodecName = "h264", BitrateBps = 1000, FileSizeBytes = 1000, AudioTrackCount = audioTrackCount
    };

    [Fact]
    public void Constructor_NoInitialEdit_DefaultsCropToFullFrameAndTrimEndToDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.CropWidth.Should().Be(1920);
        vm.CropHeight.Should().Be(1080);
        vm.TrimEnd.Should().Be(TimeSpan.FromSeconds(60));
        vm.CropEnabled.Should().BeFalse();
        vm.TrimEnabled.Should().BeFalse();
    }

    [Fact]
    public void Constructor_WithInitialEdit_LoadsAllFieldsAndEnablesTheirToggles()
    {
        var edit = new EditSettings
        {
            TrimStart = TimeSpan.FromSeconds(2), TrimEnd = TimeSpan.FromSeconds(30),
            Crop = new CropRect(10, 20, 800, 600),
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Position = WatermarkPosition.TopLeft, Scale = 0.25, Opacity = 0.5 },
            SubtitleFilePath = "C:\\subs.srt",
            AudioTrackIndex = 1, MuteAudio = false, ReplacementAudioPath = "C:\\music.mp3",
            Brightness = 0.2, Contrast = -0.1, Saturation = 0.3,
            Rotation = RotationDegrees.Rotate90, FlipHorizontal = true
        };

        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), edit, new FakeThumbnailService(), _ => { }, () => { });

        vm.TrimEnabled.Should().BeTrue();
        vm.TrimStart.Should().Be(TimeSpan.FromSeconds(2));
        vm.TrimEnd.Should().Be(TimeSpan.FromSeconds(30));
        vm.CropEnabled.Should().BeTrue();
        vm.CropX.Should().Be(10);
        vm.WatermarkEnabled.Should().BeTrue();
        vm.WatermarkImagePath.Should().Be("C:\\logo.png");
        vm.WatermarkPosition.Should().Be(WatermarkPosition.TopLeft);
        vm.WatermarkScalePercent.Should().Be(25);
        vm.WatermarkOpacityPercent.Should().Be(50);
        vm.SubtitlesEnabled.Should().BeTrue();
        vm.SubtitleFilePath.Should().Be("C:\\subs.srt");
        vm.AudioTrackIndex.Should().Be(1);
        vm.ReplacementAudioPath.Should().Be("C:\\music.mp3");
        vm.BrightnessPercent.Should().Be(20);
        vm.ContrastPercent.Should().Be(-10);
        vm.SaturationPercent.Should().Be(30);
        vm.Rotation.Should().Be(RotationDegrees.Rotate90);
        vm.FlipHorizontal.Should().BeTrue();
    }

    [Fact]
    public void CanSave_TrimDisabled_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.CanSave.Should().BeTrue();
    }

    [Fact]
    public void CanSave_TrimEnabledWithStartBeforeEnd_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            TrimEnabled = true,
            TrimStart = TimeSpan.FromSeconds(5),
            TrimEnd = TimeSpan.FromSeconds(10)
        };

        vm.CanSave.Should().BeTrue();
    }

    [Fact]
    public void CanSave_TrimEnabledWithStartAtOrAfterEnd_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            TrimEnabled = true,
            TrimStart = TimeSpan.FromSeconds(20),
            TrimEnd = TimeSpan.FromSeconds(10)
        };

        vm.CanSave.Should().BeFalse();
    }

    [Fact]
    public void SaveCommand_NoOperationsEnabled_PassesNullEditSettingsToCallback()
    {
        EditSettings? saved = "sentinel" is null ? null : new EditSettings { MuteAudio = true }; // placeholder overwritten below
        saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { });
        saved = new EditSettings(); // ensure the callback actually runs and overwrites this sentinel

        vm.SaveCommand.Execute(null);

        saved.Should().BeNull();
    }

    [Fact]
    public void SaveCommand_CropEnabled_PassesEditSettingsWithCropSet()
    {
        EditSettings? saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { })
        {
            CropEnabled = true, CropX = 5, CropY = 6, CropWidth = 100, CropHeight = 200
        };

        vm.SaveCommand.Execute(null);

        saved.Should().NotBeNull();
        saved!.Crop.Should().Be(new CropRect(5, 6, 100, 200));
    }

    [Fact]
    public void SaveCommand_AlwaysInvokesOnCancelToCloseTheScreen()
    {
        var cancelCalled = false;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => cancelCalled = true);

        vm.SaveCommand.Execute(null);

        cancelCalled.Should().BeTrue();
    }

    [Fact]
    public void CancelCommand_InvokesOnCancelWithoutCallingOnSave()
    {
        var saveCalled = false;
        var cancelCalled = false;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => saveCalled = true, () => cancelCalled = true);

        vm.CancelCommand.Execute(null);

        saveCalled.Should().BeFalse();
        cancelCalled.Should().BeTrue();
    }

    [Fact]
    public void ResetCommand_AfterLoadingAnEdit_RevertsAllTogglesToOff()
    {
        var edit = new EditSettings { Crop = new CropRect(1, 1, 100, 100), MuteAudio = true };
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), edit, new FakeThumbnailService(), _ => { }, () => { });

        vm.ResetCommand.Execute(null);

        vm.CropEnabled.Should().BeFalse();
        vm.MuteAudio.Should().BeFalse();
        vm.CropWidth.Should().Be(1920);
        vm.CropHeight.Should().Be(1080);
    }

    [Fact]
    public async Task LoadPreviewCommand_ThumbnailServiceSucceeds_SetsPreviewImagePath()
    {
        var thumbnailService = new FakeThumbnailService();
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, thumbnailService, _ => { }, () => { });

        await vm.LoadPreviewCommand.ExecuteAsync(null);

        vm.PreviewImagePath.Should().NotBeNull();
        thumbnailService.CallCount.Should().Be(1);
        File.Delete(vm.PreviewImagePath!);
    }

    [Fact]
    public async Task LoadPreviewCommand_ThumbnailServiceThrows_LeavesPreviewImagePathNullWithoutThrowing()
    {
        var thumbnailService = new FakeThumbnailService { Throw = true };
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, thumbnailService, _ => { }, () => { });

        var act = async () => await vm.LoadPreviewCommand.ExecuteAsync(null);

        await act.Should().NotThrowAsync();
        vm.PreviewImagePath.Should().BeNull();
    }

    [Theory]
    [InlineData(WatermarkPosition.TopLeft, 8, 8)]
    [InlineData(WatermarkPosition.TopRight, 432, 8)]
    [InlineData(WatermarkPosition.BottomLeft, 8, 234)]
    [InlineData(WatermarkPosition.BottomRight, 432, 234)]
    public void WatermarkOverlayPosition_EachCornerPosition_ComputesFixedDisplayCoordinates(WatermarkPosition position, double expectedLeft, double expectedTop)
    {
        // 1920x1080 source -> 480x270 preview display area (fixed 480px width, same aspect ratio).
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { }) { WatermarkPosition = position };

        vm.WatermarkOverlayLeft.Should().Be(expectedLeft);
        vm.WatermarkOverlayTop.Should().Be(expectedTop);
    }

    [Fact]
    public void CropOverlayRectangle_ScalesFromSourcePixelsToFixedDisplayWidth()
    {
        // 1920-wide source -> 480px display width -> scale factor 0.25.
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { })
        {
            CropX = 100, CropY = 200, CropWidth = 800, CropHeight = 400
        };

        vm.CropOverlayLeft.Should().Be(25);
        vm.CropOverlayTop.Should().Be(50);
        vm.CropOverlayWidth.Should().Be(200);
        vm.CropOverlayHeight.Should().Be(100);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter EditViewModelTests`
Expected: FAIL — `EditViewModel` doesn't exist.

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.App/ViewModels/EditViewModel.cs`:
```csharp
using System.IO;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

/// <summary>Backs the "Редактировать" screen for one queued file. Constructed on demand by
/// MainViewModel.OpenEditor (not DI-registered — mirrors SettingsViewModel/BenchmarkViewModel's
/// manual-construction pattern) and discarded once the user leaves the screen.</summary>
public partial class EditViewModel : ObservableObject
{
    private const double PreviewDisplayWidth = 480.0;
    private const double WatermarkBadgeSize = 40.0;
    private const double WatermarkMarginDisplayPx = 8.0;

    private readonly IThumbnailService _thumbnailService;
    private readonly Action<EditSettings?> _onSave;
    private readonly Action _onCancel;

    public Guid JobId { get; }
    public MediaFile Source { get; }

    [ObservableProperty] private string? _previewImagePath;
    [ObservableProperty] private bool _isLoadingPreview;

    [ObservableProperty] private bool _trimEnabled;
    [ObservableProperty] private TimeSpan _trimStart;
    [ObservableProperty] private TimeSpan _trimEnd;

    [ObservableProperty] private bool _cropEnabled;
    [ObservableProperty] private int _cropX;
    [ObservableProperty] private int _cropY;
    [ObservableProperty] private int _cropWidth;
    [ObservableProperty] private int _cropHeight;

    [ObservableProperty] private bool _watermarkEnabled;
    [ObservableProperty] private string? _watermarkImagePath;
    [ObservableProperty] private WatermarkPosition _watermarkPosition = WatermarkPosition.BottomRight;
    [ObservableProperty] private double _watermarkScalePercent = 15;
    [ObservableProperty] private double _watermarkOpacityPercent = 100;

    [ObservableProperty] private bool _subtitlesEnabled;
    [ObservableProperty] private string? _subtitleFilePath;

    public int AudioTrackCount { get; }
    [ObservableProperty] private int? _audioTrackIndex;
    [ObservableProperty] private bool _muteAudio;
    [ObservableProperty] private string? _replacementAudioPath;

    [ObservableProperty] private double _brightnessPercent;
    [ObservableProperty] private double _contrastPercent;
    [ObservableProperty] private double _saturationPercent;
    [ObservableProperty] private RotationDegrees _rotation = RotationDegrees.None;
    [ObservableProperty] private bool _flipHorizontal;
    [ObservableProperty] private bool _flipVertical;

    public bool CanSave => !TrimEnabled || TrimStart < TrimEnd;

    public double PreviewDisplayHeight => Source.Width > 0 ? PreviewDisplayWidth * Source.Height / Source.Width : 270.0;
    private double DisplayScale => Source.Width > 0 ? PreviewDisplayWidth / Source.Width : 1.0;

    public double CropOverlayLeft => CropX * DisplayScale;
    public double CropOverlayTop => CropY * DisplayScale;
    public double CropOverlayWidth => CropWidth * DisplayScale;
    public double CropOverlayHeight => CropHeight * DisplayScale;

    public double WatermarkOverlayLeft => WatermarkPosition switch
    {
        WatermarkPosition.TopLeft or WatermarkPosition.BottomLeft => WatermarkMarginDisplayPx,
        WatermarkPosition.TopRight or WatermarkPosition.BottomRight => PreviewDisplayWidth - WatermarkBadgeSize - WatermarkMarginDisplayPx,
        WatermarkPosition.Center => (PreviewDisplayWidth - WatermarkBadgeSize) / 2.0,
        _ => 0
    };

    public double WatermarkOverlayTop => WatermarkPosition switch
    {
        WatermarkPosition.TopLeft or WatermarkPosition.TopRight => WatermarkMarginDisplayPx,
        WatermarkPosition.BottomLeft or WatermarkPosition.BottomRight => PreviewDisplayHeight - WatermarkBadgeSize - WatermarkMarginDisplayPx,
        WatermarkPosition.Center => (PreviewDisplayHeight - WatermarkBadgeSize) / 2.0,
        _ => 0
    };

    partial void OnTrimEnabledChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnTrimStartChanged(TimeSpan value) => OnPropertyChanged(nameof(CanSave));
    partial void OnTrimEndChanged(TimeSpan value) => OnPropertyChanged(nameof(CanSave));

    partial void OnCropXChanged(int value) => RaiseCropOverlayChanged();
    partial void OnCropYChanged(int value) => RaiseCropOverlayChanged();
    partial void OnCropWidthChanged(int value) => RaiseCropOverlayChanged();
    partial void OnCropHeightChanged(int value) => RaiseCropOverlayChanged();

    partial void OnWatermarkPositionChanged(WatermarkPosition value)
    {
        OnPropertyChanged(nameof(WatermarkOverlayLeft));
        OnPropertyChanged(nameof(WatermarkOverlayTop));
    }

    private void RaiseCropOverlayChanged()
    {
        OnPropertyChanged(nameof(CropOverlayLeft));
        OnPropertyChanged(nameof(CropOverlayTop));
        OnPropertyChanged(nameof(CropOverlayWidth));
        OnPropertyChanged(nameof(CropOverlayHeight));
    }

    public EditViewModel(Guid jobId, MediaFile source, EditSettings? initialEdit, IThumbnailService thumbnailService, Action<EditSettings?> onSave, Action onCancel)
    {
        JobId = jobId;
        Source = source;
        AudioTrackCount = source.AudioTrackCount;
        _thumbnailService = thumbnailService;
        _onSave = onSave;
        _onCancel = onCancel;

        CropWidth = source.Width;
        CropHeight = source.Height;
        TrimEnd = source.Duration;

        if (initialEdit is EditSettings edit)
            LoadFrom(edit);
    }

    private void LoadFrom(EditSettings edit)
    {
        if (edit.TrimStart is TimeSpan ts) { TrimEnabled = true; TrimStart = ts; }
        if (edit.TrimEnd is TimeSpan te) { TrimEnabled = true; TrimEnd = te; }
        if (edit.Crop is CropRect crop)
        {
            CropEnabled = true;
            CropX = crop.X;
            CropY = crop.Y;
            CropWidth = crop.Width;
            CropHeight = crop.Height;
        }
        if (edit.Watermark is WatermarkSettings watermark)
        {
            WatermarkEnabled = true;
            WatermarkImagePath = watermark.ImagePath;
            WatermarkPosition = watermark.Position;
            WatermarkScalePercent = watermark.Scale * 100;
            WatermarkOpacityPercent = watermark.Opacity * 100;
        }
        if (edit.SubtitleFilePath is string srt) { SubtitlesEnabled = true; SubtitleFilePath = srt; }
        AudioTrackIndex = edit.AudioTrackIndex;
        MuteAudio = edit.MuteAudio;
        ReplacementAudioPath = edit.ReplacementAudioPath;
        BrightnessPercent = edit.Brightness * 100;
        ContrastPercent = edit.Contrast * 100;
        SaturationPercent = edit.Saturation * 100;
        Rotation = edit.Rotation;
        FlipHorizontal = edit.FlipHorizontal;
        FlipVertical = edit.FlipVertical;
    }

    [RelayCommand]
    private async Task LoadPreviewAsync()
    {
        IsLoadingPreview = true;
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"apriconverter-preview-{JobId}.jpg");
            var previewAt = Source.Duration > TimeSpan.Zero ? TimeSpan.FromSeconds(Source.Duration.TotalSeconds * 0.1) : TimeSpan.Zero;
            await _thumbnailService.GenerateThumbnailAsync(Source.FilePath, previewAt, path);
            PreviewImagePath = path;
        }
        catch (Exception)
        {
            PreviewImagePath = null;
        }
        finally
        {
            IsLoadingPreview = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        _onSave(BuildEditSettings());
        _onCancel();
    }

    [RelayCommand]
    private void Cancel() => _onCancel();

    [RelayCommand]
    private void Reset()
    {
        TrimEnabled = false; TrimStart = TimeSpan.Zero; TrimEnd = Source.Duration;
        CropEnabled = false; CropX = 0; CropY = 0; CropWidth = Source.Width; CropHeight = Source.Height;
        WatermarkEnabled = false; WatermarkImagePath = null; WatermarkPosition = WatermarkPosition.BottomRight;
        WatermarkScalePercent = 15; WatermarkOpacityPercent = 100;
        SubtitlesEnabled = false; SubtitleFilePath = null;
        AudioTrackIndex = null; MuteAudio = false; ReplacementAudioPath = null;
        BrightnessPercent = 0; ContrastPercent = 0; SaturationPercent = 0;
        Rotation = RotationDegrees.None; FlipHorizontal = false; FlipVertical = false;
    }

    [RelayCommand]
    private void BrowseWatermarkImage()
    {
        var dialog = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog() == true) WatermarkImagePath = dialog.FileName;
    }

    [RelayCommand]
    private void BrowseSubtitleFile()
    {
        var dialog = new OpenFileDialog { Filter = "Субтитры|*.srt" };
        if (dialog.ShowDialog() == true) SubtitleFilePath = dialog.FileName;
    }

    [RelayCommand]
    private void BrowseReplacementAudio()
    {
        var dialog = new OpenFileDialog { Filter = "Аудиофайлы|*.mp3;*.aac;*.wav;*.flac;*.m4a" };
        if (dialog.ShowDialog() == true) ReplacementAudioPath = dialog.FileName;
    }

    private EditSettings? BuildEditSettings()
    {
        var hasAnyEdit = TrimEnabled || CropEnabled || WatermarkEnabled || SubtitlesEnabled
            || AudioTrackIndex is not null || MuteAudio || ReplacementAudioPath is not null
            || BrightnessPercent != 0 || ContrastPercent != 0 || SaturationPercent != 0
            || Rotation != RotationDegrees.None || FlipHorizontal || FlipVertical;

        if (!hasAnyEdit) return null;

        return new EditSettings
        {
            TrimStart = TrimEnabled ? TrimStart : null,
            TrimEnd = TrimEnabled ? TrimEnd : null,
            Crop = CropEnabled ? new CropRect(CropX, CropY, CropWidth, CropHeight) : null,
            Watermark = WatermarkEnabled && WatermarkImagePath is not null
                ? new WatermarkSettings { ImagePath = WatermarkImagePath, Position = WatermarkPosition, Scale = WatermarkScalePercent / 100.0, Opacity = WatermarkOpacityPercent / 100.0 }
                : null,
            SubtitleFilePath = SubtitlesEnabled ? SubtitleFilePath : null,
            AudioTrackIndex = AudioTrackIndex,
            MuteAudio = MuteAudio,
            ReplacementAudioPath = ReplacementAudioPath,
            Brightness = BrightnessPercent / 100.0,
            Contrast = ContrastPercent / 100.0,
            Saturation = SaturationPercent / 100.0,
            Rotation = Rotation,
            FlipHorizontal = FlipHorizontal,
            FlipVertical = FlipVertical
        };
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter EditViewModelTests`
Expected: PASS (17 tests). Note the `SaveCommand_NoOperationsEnabled_PassesNullEditSettingsToCallback` test's oddly-written first two lines exist only to avoid an "unused variable" warning from a plain `EditSettings? saved = null;` followed immediately by reassignment — keep it exactly as given, it is intentionally awkward but functionally correct.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/EditViewModel.cs tests/ApriConverter.Tests/EditViewModelTests.cs
git commit -m "feat(app): add EditViewModel for the Редактировать screen"
```

---

### Task 8: NavigationViewModel + MainViewModel wiring, DI registration

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/NavigationViewModel.cs`
- Modify: `src/ApriConverter.App/ViewModels/MainViewModel.cs`
- Modify: `src/ApriConverter.App/App.xaml.cs`
- Modify: `tests/ApriConverter.Tests/MainViewModelTests.cs`
- Modify: `tests/ApriConverter.Tests/SettingsViewModelTests.cs`
- Test: `tests/ApriConverter.Tests/NavigationViewModelTests.cs` (only if this file doesn't already exist — check first; if `NavigationViewModel` already has a test file from Phase 1, add to it instead)

**Interfaces:**
- Consumes: `EditViewModel` (Task 7), `IThumbnailService` (Task 5), `QueueViewModel.GetJob`/`.SetJobEdit` (Task 6).
- Produces: `AppSection.Edit`, `NavigationViewModel.IsEditActive`, `MainViewModel.Editor` (`EditViewModel?`), `MainViewModel.OpenEditorCommand(Guid jobId)` — consumed by `MainWindow.xaml` (Tasks 9-10).

- [ ] **Step 1: Write the failing tests**

Check whether `tests/ApriConverter.Tests/NavigationViewModelTests.cs` already exists. If it does, add this test to it; if not, create it:
```csharp
using ApriConverter.App.ViewModels;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class NavigationViewModelTests
{
    [Fact]
    public void CurrentSection_SetToEdit_UpdatesIsEditActiveAndClearsOthers()
    {
        var vm = new NavigationViewModel();

        vm.CurrentSection = AppSection.Edit;

        vm.IsEditActive.Should().BeTrue();
        vm.IsConvertActive.Should().BeFalse();
        vm.IsHistoryActive.Should().BeFalse();
        vm.IsSettingsActive.Should().BeFalse();
    }
}
```

`tests/ApriConverter.Tests/MainViewModelTests.cs` currently has this exact `MakeViewModel` helper (read the live file to confirm nothing has shifted since this plan was written, then apply the change below):
```csharp
    private MainViewModel MakeViewModel(out FakeThemeService themeService, out ISettingsStore settingsStore)
    {
        settingsStore = new JsonSettingsStore(_settingsFile);
        themeService = new FakeThemeService();
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);
        var queue = new QueueViewModel(new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FakeHardwareInfoProviderForMainViewModelTests());
        var history = new HistoryViewModel();
        return new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), settingsStore, themeService);
    }
```
Change it to accept an optional `IMediaProbe` override (defaulting to the existing throwing fake, so every existing call site `MakeViewModel(out _, out _)` keeps compiling and behaving identically) and pass the new `IThumbnailService` argument in the position `MainViewModel`'s Step 3 constructor change defines (after `benchmarkService`, before `settingsStore`):
```csharp
    private MainViewModel MakeViewModel(out FakeThemeService themeService, out ISettingsStore settingsStore, IMediaProbe? mediaProbe = null)
    {
        settingsStore = new JsonSettingsStore(_settingsFile);
        themeService = new FakeThemeService();
        var navigation = new NavigationViewModel();
        var outputSettings = new OutputSettingsViewModel(BuiltInPresets.All, new HardwareCapabilities(), settingsStore);
        var queue = new QueueViewModel(mediaProbe ?? new FakeMediaProbeForMainViewModelTests(), new FakeConversionEngineForMainViewModelTests(), outputSettings);
        var hardwareInfo = new HardwareInfoViewModel(new FakeHardwareInfoProviderForMainViewModelTests());
        var history = new HistoryViewModel();
        return new MainViewModel(navigation, queue, outputSettings, hardwareInfo, history, new ThrowingHardwareBenchmarkService(), new ThrowingThumbnailServiceForMainViewModelTests(), settingsStore, themeService);
    }
```
Add these two file-scoped fakes to the same file (near the existing `FakeMediaProbeForMainViewModelTests`/`ThrowingHardwareBenchmarkService`):
```csharp
file sealed class ThrowingThumbnailServiceForMainViewModelTests : IThumbnailService
{
    public Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Not exercised synchronously — OpenEditor fires LoadPreviewCommand fire-and-forget, and LoadPreviewAsync itself swallows any thumbnail-generation exception.");
}

file sealed class WorkingMediaProbeForMainViewModelTests : IMediaProbe
{
    public Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaFile
        {
            FilePath = filePath, Duration = TimeSpan.FromSeconds(10), Width = 1920, Height = 1080,
            VideoCodecName = "h264", BitrateBps = 1000, FileSizeBytes = 1000
        });
}
```
Then add the two new tests:
```csharp
    [Fact]
    public void OpenEditorCommand_ExistingJob_SetsEditorAndSwitchesToEditSection()
    {
        var vm = MakeViewModel(out _, out _, new WorkingMediaProbeForMainViewModelTests());
        vm.Queue.AddFileCommand.ExecuteAsync("C:\\a.mp4").GetAwaiter().GetResult();
        var jobId = vm.Queue.Items[0].JobId;

        vm.OpenEditorCommand.Execute(jobId);

        vm.Editor.Should().NotBeNull();
        vm.Editor!.JobId.Should().Be(jobId);
        vm.Navigation.CurrentSection.Should().Be(AppSection.Edit);
    }

    [Fact]
    public void OpenEditorCommand_UnknownJobId_DoesNotSetEditorOrChangeSection()
    {
        var vm = MakeViewModel(out _, out _);

        vm.OpenEditorCommand.Execute(Guid.NewGuid());

        vm.Editor.Should().BeNull();
        vm.Navigation.CurrentSection.Should().Be(AppSection.Convert);
    }
```

Then make the equivalent constructor-argument fix in `tests/ApriConverter.Tests/SettingsViewModelTests.cs`'s `Make()` helper (it also constructs a `MainViewModel` directly, with the same 8-argument pre-Phase-3 shape as `MainViewModelTests.cs`'s helper above). Read its current `Make()` method, add a throwing `IThumbnailService` fake as a new argument right after its existing `IHardwareBenchmarkService` argument (same pattern as `ThrowingThumbnailServiceForMainViewModelTests` above — this file's tests never exercise `OpenEditor`/`Editor` either), and declare that fake class file-scoped in this file if `MainViewModelTests.cs`'s version isn't visible to it (each test file's `file sealed class` fakes are scoped to that file only, so this file needs its own copy with the same body, named e.g. `ThrowingThumbnailServiceForSettingsViewModelTests`).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter "NavigationViewModelTests|MainViewModelTests"`
Expected: FAIL — `AppSection.Edit`, `IsEditActive`, `MainViewModel.Editor`/`OpenEditorCommand` don't exist; `MainViewModel`'s constructor doesn't accept the new `IThumbnailService` parameter yet.

- [ ] **Step 3: Write the implementation**

In `src/ApriConverter.App/ViewModels/NavigationViewModel.cs`, add `Edit` to the enum:
```csharp
public enum AppSection
{
    Convert,
    History,
    Settings,
    Edit
}
```
Add `IsEditActive` and update `OnCurrentSectionChanged`:
```csharp
    public bool IsEditActive => CurrentSection == AppSection.Edit;

    partial void OnCurrentSectionChanged(AppSection value)
    {
        OnPropertyChanged(nameof(IsConvertActive));
        OnPropertyChanged(nameof(IsHistoryActive));
        OnPropertyChanged(nameof(IsSettingsActive));
        OnPropertyChanged(nameof(IsEditActive));
    }
```

In `src/ApriConverter.App/ViewModels/MainViewModel.cs`, add `using CommunityToolkit.Mvvm.Input;` and `using ApriConverter.Core.Models;` to the usings. Add the new field, property, constructor parameter, and command:
```csharp
    private readonly IThemeService _themeService;
    private readonly IThumbnailService _thumbnailService;

    [ObservableProperty] private EditViewModel? _editor;

    public MainViewModel(
        NavigationViewModel navigation,
        QueueViewModel queue,
        OutputSettingsViewModel outputSettings,
        HardwareInfoViewModel hardwareInfo,
        HistoryViewModel history,
        IHardwareBenchmarkService benchmarkService,
        IThumbnailService thumbnailService,
        ISettingsStore settingsStore,
        IThemeService themeService)
    {
        Navigation = navigation;
        Queue = queue;
        OutputSettings = outputSettings;
        HardwareInfo = hardwareInfo;
        History = history;
        _themeService = themeService;
        _thumbnailService = thumbnailService;

        History.TrackQueue(Queue);

        var settings = settingsStore.Load();
        OutputSettings.OutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

        Settings = new SettingsViewModel(settingsStore, this);
        Benchmark = new BenchmarkViewModel(benchmarkService, Settings);
    }

    public void ApplyTheme(string themeName) => _themeService.ApplyTheme(themeName);

    [RelayCommand]
    private void OpenEditor(Guid jobId)
    {
        var job = Queue.GetJob(jobId);
        if (job is null) return;

        Editor = new EditViewModel(jobId, job.Source, job.Edit, _thumbnailService,
            edit => Queue.SetJobEdit(jobId, edit),
            () => Navigation.CurrentSection = AppSection.Convert);
        Navigation.CurrentSection = AppSection.Edit;
        _ = Editor.LoadPreviewCommand.ExecuteAsync(null);
    }
```
(`[ObservableProperty] private EditViewModel? _editor;` requires `MainViewModel` to already be `partial class : ObservableObject` with the CommunityToolkit source generator active — it already is, per the existing file.)

In `src/ApriConverter.App/App.xaml.cs`, add the DI registration for `IThumbnailService` next to the existing `IHardwareBenchmarkService` registration:
```csharp
                services.AddSingleton<IThumbnailService, FFmpegThumbnailService>();
```
(Add `using ApriConverter.FFmpeg;` if not already present — it already is, per the existing `FFmpegProcessRunner`/`FFprobeService` registrations. `IThumbnailService` itself lives in `ApriConverter.Core.Abstractions`, already imported.) `services.AddSingleton<MainViewModel>()`'s own registration needs no change — DI resolves the new `IThumbnailService` constructor parameter automatically since it's now registered.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter "NavigationViewModelTests|MainViewModelTests|SettingsViewModelTests"`
Expected: PASS. Then run the full suite (`dotnet test`) and `dotnet build` to confirm the constructor-signature ripple didn't break any other `new MainViewModel(...)` call site — search the whole test project for `new MainViewModel(` to be sure every call site was found and fixed.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.App/ViewModels/NavigationViewModel.cs src/ApriConverter.App/ViewModels/MainViewModel.cs src/ApriConverter.App/App.xaml.cs tests/ApriConverter.Tests/NavigationViewModelTests.cs tests/ApriConverter.Tests/MainViewModelTests.cs tests/ApriConverter.Tests/SettingsViewModelTests.cs
git commit -m "feat(app): wire AppSection.Edit, MainViewModel.OpenEditor, and DI for IThumbnailService"
```

---

### Task 9: MainWindow.xaml — edit entry point in the queue row

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`

**Interfaces:**
- Consumes: `MainViewModel.OpenEditorCommand` (Task 8), `JobItemViewModel.HasEdit` (Task 6).

- [ ] **Step 1: Add the edit-icon column to the queue table**

In `src/ApriConverter.App/MainWindow.xaml`, find the queue table header row (the `Grid Grid.Row="1" Margin="0,10,0,0"` containing the `FILE`/`SIZE`/`OUTPUT`/`PRESET` `TextBlock`s) and its `Grid.ColumnDefinitions`:
```xml
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="90"/>
                                    <ColumnDefinition Width="130"/>
                                    <ColumnDefinition Width="90"/>
                                    <ColumnDefinition Width="32"/>
                                </Grid.ColumnDefinitions>
```
Change to add a 6th column for the new edit-icon button (before the existing 32px cancel-icon column):
```xml
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*"/>
                                    <ColumnDefinition Width="90"/>
                                    <ColumnDefinition Width="130"/>
                                    <ColumnDefinition Width="90"/>
                                    <ColumnDefinition Width="32"/>
                                    <ColumnDefinition Width="32"/>
                                </Grid.ColumnDefinitions>
```
Do the same for the row-template `Grid.ColumnDefinitions` inside the `DataTemplate DataType="{x:Type vm:JobItemViewModel}"` (the second, identical-looking `Grid.ColumnDefinitions` block a few lines below — both need the extra column so header and rows stay aligned).

In that same `DataTemplate`, find:
```xml
                                                <Button Grid.Column="4" Style="{StaticResource BtnIconStyle}"
                                                        Command="{Binding DataContext.Queue.CancelJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                        CommandParameter="{Binding JobId}">
                                                    <Path Width="14" Height="14" Stretch="Uniform" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}" StrokeThickness="2"
                                                          Data="M18 6 L6 18 M6 6 L18 18"/>
                                                </Button>
```
Change `Grid.Column="4"` to `Grid.Column="5"` (shift the cancel button into the new 6th column), and insert a new edit-icon button just before it, in the new column 4:
```xml
                                                <Button Grid.Column="4" Style="{StaticResource BtnIconStyle}"
                                                        Command="{Binding DataContext.OpenEditorCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                        CommandParameter="{Binding JobId}"
                                                        ToolTip="Редактировать">
                                                    <Path Width="14" Height="14" Stretch="Uniform"
                                                          Stroke="{Binding HasEdit, Converter={StaticResource BoolToAccentOrNeutralBrushConverter}}"
                                                          StrokeThickness="2"
                                                          Data="M17 3 A2.83,2.83 0 0 1 21 7 L8 20 L3 21 L4 16 Z"/>
                                                </Button>
                                                <Button Grid.Column="5" Style="{StaticResource BtnIconStyle}"
                                                        Command="{Binding DataContext.Queue.CancelJobCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                        CommandParameter="{Binding JobId}">
                                                    <Path Width="14" Height="14" Stretch="Uniform" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}" StrokeThickness="2"
                                                          Data="M18 6 L6 18 M6 6 L18 18"/>
                                                </Button>
```
This introduces one new converter, `BoolToAccentOrNeutralBrushConverter` (highlights the pencil icon in the accent color once edits are applied to that file) — create it now:

`src/ApriConverter.App/Converters/BoolToAccentOrNeutralBrushConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace ApriConverter.App.Converters;

/// <summary>Used by the queue row's edit-icon button — highlights the pencil glyph in the
/// accent color once HasEdit is true, so the user can see at a glance which files have edits
/// applied without opening each one.</summary>
public sealed class BoolToAccentOrNeutralBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var hasEdit = value is true;
        var resourceKey = hasEdit ? "AccentBrush" : "Neutral600Brush";
        return System.Windows.Application.Current.TryFindResource(resourceKey) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
```
Register it in `src/ApriConverter.App/Themes/Controls.xaml` alongside the other converters:
```xml
    <conv:BoolToAccentOrNeutralBrushConverter x:Key="BoolToAccentOrNeutralBrushConverter"/>
```

- [ ] **Step 2: Build to verify the XAML parses**

Run: `dotnet build`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/Converters/BoolToAccentOrNeutralBrushConverter.cs src/ApriConverter.App/Themes/Controls.xaml
git commit -m "feat(app): add edit-icon entry point to the queue table row"
```

---

### Task 10: MainWindow.xaml — the "Редактировать" section

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`
- Create: `src/ApriConverter.App/Converters/WatermarkPositionEqualsConverter.cs`
- Create: `src/ApriConverter.App/Converters/RotationDegreesEqualsConverter.cs`
- Modify: `src/ApriConverter.App/Themes/Controls.xaml`

**Interfaces:**
- Consumes: `MainViewModel.Editor` (Task 8), every `EditViewModel` property/command (Task 7), `NavigationViewModel.IsEditActive` (Task 8).

This is the largest pure-XAML task in the plan. Verified only by the user running the app (no GUI access in this environment) — build success and a full test-suite pass are this task's own automated gate.

- [ ] **Step 1: Add the EDIT SECTION container**

In `src/ApriConverter.App/MainWindow.xaml`, find the closing `</Grid>` of the `<!-- ============ SETTINGS SECTION ============ -->` block (search for the section comment, then its matching close before the `<!-- ============ OUTPUT SETTINGS MODAL ============ -->` comment) and insert a new sibling section immediately after it, before the modal comment:
```xml
                <!-- ============ EDIT SECTION ============ -->
                <Grid Margin="48,40" Visibility="{Binding Navigation.IsEditActive, Converter={StaticResource BoolToVisibilityConverter}}">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto"/>
                        <RowDefinition Height="*"/>
                    </Grid.RowDefinitions>

                    <Grid Grid.Row="0" Margin="0,0,0,24">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="Auto"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock Text="Редактировать" Style="{StaticResource H1Style}"/>
                        <StackPanel Grid.Column="1" Orientation="Horizontal">
                            <Button Content="Сбросить" Style="{StaticResource BtnSecondaryStyle}" Margin="0,0,10,0" Command="{Binding Editor.ResetCommand}"/>
                            <Button Content="Отмена" Style="{StaticResource BtnSecondaryStyle}" Margin="0,0,10,0" Command="{Binding Editor.CancelCommand}"/>
                            <Button Content="Сохранить" Style="{StaticResource BtnPrimaryStyle}" Command="{Binding Editor.SaveCommand}"/>
                        </StackPanel>
                    </Grid>

                    <Grid Grid.Row="1">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="Auto"/>
                            <ColumnDefinition Width="24"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>

                        <!-- Static preview + overlay indicators -->
                        <Border Grid.Column="0" Width="480" Height="{Binding Editor.PreviewDisplayHeight}" Background="{DynamicResource Neutral900Brush}" VerticalAlignment="Top">
                            <Grid>
                                <Image Source="{Binding Editor.PreviewImagePath}" Stretch="Uniform"/>
                                <Canvas>
                                    <Rectangle Canvas.Left="{Binding Editor.CropOverlayLeft}" Canvas.Top="{Binding Editor.CropOverlayTop}"
                                               Width="{Binding Editor.CropOverlayWidth}" Height="{Binding Editor.CropOverlayHeight}"
                                               Stroke="{DynamicResource AccentBrush}" StrokeThickness="2" StrokeDashArray="4,2"
                                               Visibility="{Binding Editor.CropEnabled, Converter={StaticResource BoolToVisibilityConverter}}"/>
                                    <Border Canvas.Left="{Binding Editor.WatermarkOverlayLeft}" Canvas.Top="{Binding Editor.WatermarkOverlayTop}"
                                            Width="40" Height="28" Background="#802D2B2B" BorderBrush="{DynamicResource AccentBrush}" BorderThickness="1"
                                            Visibility="{Binding Editor.WatermarkEnabled, Converter={StaticResource BoolToVisibilityConverter}}">
                                        <TextBlock Text="WM" FontSize="10" Foreground="White" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                    </Border>
                                </Canvas>
                            </Grid>
                        </Border>

                        <!-- Setting groups -->
                        <ScrollViewer Grid.Column="2" VerticalScrollBarVisibility="Auto">
                            <StackPanel>

                                <Expander Header="Обрезка по времени" IsExpanded="{Binding Editor.TrimEnabled}" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <CheckBox Content="Включить обрезку" IsChecked="{Binding Editor.TrimEnabled}" Margin="0,0,0,8"/>
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="12"/>
                                                <ColumnDefinition Width="*"/>
                                            </Grid.ColumnDefinitions>
                                            <StackPanel>
                                                <TextBlock Text="Начало" Style="{StaticResource FieldLabelStyle}"/>
                                                <TextBox Text="{Binding Editor.TrimStart, StringFormat=hh\\:mm\\:ss}"/>
                                            </StackPanel>
                                            <StackPanel Grid.Column="2">
                                                <TextBlock Text="Конец" Style="{StaticResource FieldLabelStyle}"/>
                                                <TextBox Text="{Binding Editor.TrimEnd, StringFormat=hh\\:mm\\:ss}"/>
                                            </StackPanel>
                                        </Grid>
                                        <TextBlock Text="Начало должно быть раньше конца" Foreground="{DynamicResource AccentBrush}" FontSize="12" Margin="0,6,0,0"
                                                   Visibility="{Binding Editor.CanSave, Converter={StaticResource InverseBoolToVisibilityConverter}}"/>
                                    </StackPanel>
                                </Expander>

                                <Expander Header="Кадрирование" IsExpanded="{Binding Editor.CropEnabled}" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <CheckBox Content="Включить кадрирование" IsChecked="{Binding Editor.CropEnabled}" Margin="0,0,0,8"/>
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="12"/>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="12"/>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="12"/>
                                                <ColumnDefinition Width="*"/>
                                            </Grid.ColumnDefinitions>
                                            <StackPanel Grid.Column="0"><TextBlock Text="X" Style="{StaticResource FieldLabelStyle}"/><TextBox Text="{Binding Editor.CropX}"/></StackPanel>
                                            <StackPanel Grid.Column="2"><TextBlock Text="Y" Style="{StaticResource FieldLabelStyle}"/><TextBox Text="{Binding Editor.CropY}"/></StackPanel>
                                            <StackPanel Grid.Column="4"><TextBlock Text="Ширина" Style="{StaticResource FieldLabelStyle}"/><TextBox Text="{Binding Editor.CropWidth}"/></StackPanel>
                                            <StackPanel Grid.Column="6"><TextBlock Text="Высота" Style="{StaticResource FieldLabelStyle}"/><TextBox Text="{Binding Editor.CropHeight}"/></StackPanel>
                                        </Grid>
                                    </StackPanel>
                                </Expander>

                                <Expander Header="Водяной знак" IsExpanded="{Binding Editor.WatermarkEnabled}" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <CheckBox Content="Включить водяной знак" IsChecked="{Binding Editor.WatermarkEnabled}" Margin="0,0,0,8"/>
                                        <Grid Margin="0,0,0,8">
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="Auto"/>
                                            </Grid.ColumnDefinitions>
                                            <TextBox Text="{Binding Editor.WatermarkImagePath, Mode=OneWay}" IsReadOnly="True"/>
                                            <Button Grid.Column="1" Content="Обзор" Style="{StaticResource BtnSecondaryStyle}" Margin="8,0,0,0" Command="{Binding Editor.BrowseWatermarkImageCommand}"/>
                                        </Grid>
                                        <TextBlock Text="Позиция" Style="{StaticResource FieldLabelStyle}"/>
                                        <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,8">
                                            <StackPanel Orientation="Horizontal">
                                                <RadioButton Content="Слева сверху" GroupName="wmpos" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Editor.WatermarkPosition, Converter={StaticResource WatermarkPositionEqualsConverter}, ConverterParameter=TopLeft}"/>
                                                <RadioButton Content="Справа сверху" GroupName="wmpos" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.WatermarkPosition, Converter={StaticResource WatermarkPositionEqualsConverter}, ConverterParameter=TopRight}"/>
                                                <RadioButton Content="Центр" GroupName="wmpos" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.WatermarkPosition, Converter={StaticResource WatermarkPositionEqualsConverter}, ConverterParameter=Center}"/>
                                                <RadioButton Content="Слева снизу" GroupName="wmpos" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.WatermarkPosition, Converter={StaticResource WatermarkPositionEqualsConverter}, ConverterParameter=BottomLeft}"/>
                                                <RadioButton Content="Справа снизу" GroupName="wmpos" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.WatermarkPosition, Converter={StaticResource WatermarkPositionEqualsConverter}, ConverterParameter=BottomRight}"/>
                                            </StackPanel>
                                        </Border>
                                        <TextBlock Text="Масштаб (% от ширины кадра)" Style="{StaticResource FieldLabelStyle}"/>
                                        <Slider Minimum="5" Maximum="50" Value="{Binding Editor.WatermarkScalePercent}" Margin="0,0,0,8"/>
                                        <TextBlock Text="Непрозрачность (%)" Style="{StaticResource FieldLabelStyle}"/>
                                        <Slider Minimum="10" Maximum="100" Value="{Binding Editor.WatermarkOpacityPercent}"/>
                                    </StackPanel>
                                </Expander>

                                <Expander Header="Субтитры" IsExpanded="{Binding Editor.SubtitlesEnabled}" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <CheckBox Content="Вжигать субтитры в видео" IsChecked="{Binding Editor.SubtitlesEnabled}" Margin="0,0,0,8"/>
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="Auto"/>
                                            </Grid.ColumnDefinitions>
                                            <TextBox Text="{Binding Editor.SubtitleFilePath, Mode=OneWay}" IsReadOnly="True"/>
                                            <Button Grid.Column="1" Content="Обзор" Style="{StaticResource BtnSecondaryStyle}" Margin="8,0,0,0" Command="{Binding Editor.BrowseSubtitleFileCommand}"/>
                                        </Grid>
                                    </StackPanel>
                                </Expander>

                                <Expander Header="Аудио" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <TextBlock Text="{Binding Editor.AudioTrackCount, StringFormat='Найдено аудиодорожек: {0}'}" Style="{StaticResource BodyMutedStyle}" Margin="0,0,0,8"/>
                                        <TextBlock Text="Номер дорожки (пусто = по умолчанию)" Style="{StaticResource FieldLabelStyle}"/>
                                        <TextBox Text="{Binding Editor.AudioTrackIndex, TargetNullValue=''}" Margin="0,0,0,8"/>
                                        <CheckBox Content="Без звука" IsChecked="{Binding Editor.MuteAudio}" Margin="0,0,0,8"/>
                                        <Grid IsEnabled="{Binding Editor.MuteAudio, Converter={StaticResource InverseBoolConverter}}">
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width="*"/>
                                                <ColumnDefinition Width="Auto"/>
                                            </Grid.ColumnDefinitions>
                                            <TextBox Text="{Binding Editor.ReplacementAudioPath, Mode=OneWay}" IsReadOnly="True"/>
                                            <Button Grid.Column="1" Content="Заменить на файл…" Style="{StaticResource BtnSecondaryStyle}" Margin="8,0,0,0" Command="{Binding Editor.BrowseReplacementAudioCommand}"/>
                                        </Grid>
                                    </StackPanel>
                                </Expander>

                                <Expander Header="Фильтры" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <TextBlock Text="Яркость" Style="{StaticResource FieldLabelStyle}"/>
                                        <Slider Minimum="-100" Maximum="100" Value="{Binding Editor.BrightnessPercent}" Margin="0,0,0,8"/>
                                        <TextBlock Text="Контраст" Style="{StaticResource FieldLabelStyle}"/>
                                        <Slider Minimum="-100" Maximum="100" Value="{Binding Editor.ContrastPercent}" Margin="0,0,0,8"/>
                                        <TextBlock Text="Насыщенность" Style="{StaticResource FieldLabelStyle}"/>
                                        <Slider Minimum="-100" Maximum="100" Value="{Binding Editor.SaturationPercent}" Margin="0,0,0,12"/>
                                        <TextBlock Text="Поворот" Style="{StaticResource FieldLabelStyle}"/>
                                        <Border Style="{StaticResource SegContainerStyle}" HorizontalAlignment="Left" Margin="0,0,0,8">
                                            <StackPanel Orientation="Horizontal">
                                                <RadioButton Content="0°" GroupName="rot" Style="{StaticResource SegOptionFirstStyle}" IsChecked="{Binding Editor.Rotation, Converter={StaticResource RotationDegreesEqualsConverter}, ConverterParameter=None}"/>
                                                <RadioButton Content="90°" GroupName="rot" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.Rotation, Converter={StaticResource RotationDegreesEqualsConverter}, ConverterParameter=Rotate90}"/>
                                                <RadioButton Content="180°" GroupName="rot" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.Rotation, Converter={StaticResource RotationDegreesEqualsConverter}, ConverterParameter=Rotate180}"/>
                                                <RadioButton Content="270°" GroupName="rot" Style="{StaticResource SegOptionStyle}" IsChecked="{Binding Editor.Rotation, Converter={StaticResource RotationDegreesEqualsConverter}, ConverterParameter=Rotate270}"/>
                                            </StackPanel>
                                        </Border>
                                        <CheckBox Content="Зеркало по горизонтали" IsChecked="{Binding Editor.FlipHorizontal}" Margin="0,0,0,4"/>
                                        <CheckBox Content="Зеркало по вертикали" IsChecked="{Binding Editor.FlipVertical}"/>
                                    </StackPanel>
                                </Expander>

                            </StackPanel>
                        </ScrollViewer>
                    </Grid>
                </Grid>
```
This XAML references two new converters that don't exist yet — `WatermarkPositionEqualsConverter` and `RotationDegreesEqualsConverter`. `StringEqualsConverter` (already in the codebase) does a hard `value as string` cast in its `Convert` method — it returns `false` for any non-string `value`, so it does NOT work against the enum-typed `Editor.WatermarkPosition`/`Editor.Rotation` properties (confirmed by reading `src/ApriConverter.App/Converters/StringEqualsConverter.cs` during this plan's pre-flight review). The established codebase pattern for a segmented control bound to an enum is `ContainerEqualsConverter` (`src/ApriConverter.App/Converters/ContainerEqualsConverter.cs`, used for `OutputSettingsViewModel.Container`) — it uses `Enum.TryParse<T>` in both directions. Create two new converters following that exact pattern:

`src/ApriConverter.App/Converters/WatermarkPositionEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the watermark-position segmented control bound to EditViewModel.WatermarkPosition.</summary>
public sealed class WatermarkPositionEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not WatermarkPosition position || parameter is not string paramText) return false;
        return Enum.TryParse<WatermarkPosition>(paramText, out var paramValue) && position == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<WatermarkPosition>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
```

`src/ApriConverter.App/Converters/RotationDegreesEqualsConverter.cs`:
```csharp
using System.Globalization;
using System.Windows.Data;
using ApriConverter.Core.Models;

namespace ApriConverter.App.Converters;

/// <summary>Backs the rotation segmented control bound to EditViewModel.Rotation.</summary>
public sealed class RotationDegreesEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not RotationDegrees rotation || parameter is not string paramText) return false;
        return Enum.TryParse<RotationDegrees>(paramText, out var paramValue) && rotation == paramValue;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramText && Enum.TryParse<RotationDegrees>(paramText, out var paramValue))
            return paramValue;
        return Binding.DoNothing;
    }
}
```

Register both in `src/ApriConverter.App/Themes/Controls.xaml` alongside the other converters (next to `ContainerEqualsConverter`'s own registration):
```xml
    <conv:WatermarkPositionEqualsConverter x:Key="WatermarkPositionEqualsConverter"/>
    <conv:RotationDegreesEqualsConverter x:Key="RotationDegreesEqualsConverter"/>
```

The trim-validation warning `TextBlock` above uses `Foreground="{DynamicResource AccentBrush}"` — confirmed during pre-flight review that no `DangerBrush`/error-specific resource exists anywhere in this codebase, and that `AccentBrush` (`#EC3013`) is itself the app's red accent color from the Modernist design system, making it the correct (and only sensible existing) choice for a validation-warning message — do not invent a new brush resource for this.

- [ ] **Step 2: Build to verify the XAML parses**

Run: `dotnet build`
Expected: 0 errors. Then run the full test suite (`dotnet test`) to confirm nothing else regressed.

- [ ] **Step 3: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml src/ApriConverter.App/Converters/WatermarkPositionEqualsConverter.cs src/ApriConverter.App/Converters/RotationDegreesEqualsConverter.cs src/ApriConverter.App/Themes/Controls.xaml
git commit -m "feat(app): add the Редактировать screen (trim/crop/watermark/subtitles/audio/filters)"
```

---

### Task 11: Real end-to-end edit integration tests (trim/crop, real ffmpeg)

**Files:**
- Modify: `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs`

**Interfaces:**
- Consumes: `FFmpegProcessRunner.RunAsync` (Phase 1, extended Task 3), `EditSettings`/`CropRect` (Task 1), `FFprobeService`/`IMediaProbe` (Phase 1, extended Task 4).
- Produces: nothing new — this task only adds test coverage proving the argument-string logic from Task 3 produces a REAL output file with the actually-expected duration/resolution, per spec §5's requirement for real-ffmpeg integration tests (not just unit-tested argument strings). Task 3's own tests only assert the built argument list; this task is the one that actually runs ffmpeg and checks the resulting file.

- [ ] **Step 1: Write the failing integration tests**

Add to `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs` (inside the existing `[SkippableFact]`-using test class — follow the exact skip-guarding/clip-setup pattern of the existing `RunAsync_ConvertsGeneratedClip_ProducesOutputAndReportsProgress` test):
```csharp
    [SkippableFact]
    public async Task RunAsync_JobWithTrim_ProducesOutputOfExpectedShorterDuration()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var probe = new FFprobeService(locator);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath, Duration = TimeSpan.FromSeconds(5), Width = 320, Height = 240,
                VideoCodecName = "h264", BitrateBps = 500_000, FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Copy, VideoBitrateKbps = 500, AudioBitrateKbps = 0 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { TrimStart = TimeSpan.FromSeconds(1), TrimEnd = TimeSpan.FromSeconds(3) }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Duration.TotalSeconds.Should().BeApproximately(2.0, 0.5, "TrimStart=1s, TrimEnd=3s should produce a ~2s output");
    }

    [SkippableFact]
    public async Task RunAsync_JobWithCrop_ProducesOutputOfExpectedResolution()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        var locator = new FFmpegLocator(_repoRoot, new JsonSettingsStore(_settingsFile));
        var runner = new FFmpegProcessRunner(locator, NullLogger<FFmpegProcessRunner>.Instance);
        var probe = new FFprobeService(locator);
        var job = new ConversionJob
        {
            Source = new MediaFile
            {
                FilePath = _sampleVideoPath, Duration = TimeSpan.FromSeconds(3), Width = 320, Height = 240,
                VideoCodecName = "h264", BitrateBps = 500_000, FileSizeBytes = new FileInfo(_sampleVideoPath).Length
            },
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Copy, VideoBitrateKbps = 500, AudioBitrateKbps = 0 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { Crop = new CropRect(0, 0, 160, 120) }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Width.Should().Be(160);
        outputInfo.Height.Should().Be(120);
    }
```
(`_repoRoot`, `_sampleVideoPath`, `_outputPath`, `_settingsFile`, `_ffmpegAvailable` are the existing shared fields already set up by this test class's constructor from Phase 1 — reuse as-is, do not redeclare. Add `using ApriConverter.Core.Models;` if `EditSettings`/`CropRect` aren't already resolvable via an existing using in this file — they're in the same namespace as `EncodingSettings`/`ConversionJob`, already imported.)

- [ ] **Step 2: Run tests to verify they pass (or skip cleanly)**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegProcessRunnerTests`
Expected: PASS (2 new tests, real crop/trim verified via re-probing the actual output file), or SKIPPED if `tools/ffmpeg` binaries are absent.

- [ ] **Step 3: Commit**

```bash
git add tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs
git commit -m "test(ffmpeg): add real end-to-end trim/crop integration tests"
```

---

### Task 12: Manual end-to-end acceptance (user-run)

**Files:** none (verification only).

**Interfaces:** exercises the full Phase 3 stack.

- [ ] **Step 1: Build, test, and run**

```bash
dotnet build
dotnet test
dotnet run --project src/ApriConverter.App
```
Expected: 0 build errors, all tests pass (real ffmpeg-dependent ones will run for real if `tools/ffmpeg` binaries are present, or SKIP cleanly otherwise).

- [ ] **Step 2: Verify trim**

Add a file, click its edit icon, enable "Обрезка по времени", set start=00:00:05/end=00:00:10, Save, convert. Expected: output file is ~5 seconds long.

- [ ] **Step 3: Verify crop**

Add a file, edit it, enable "Кадрирование" with a rectangle smaller than the source, Save, convert. Expected: output resolution matches the crop width/height (or the encoding preset's own output resolution if one is also set — crop happens before that resize, per this plan's filter ordering).

- [ ] **Step 4: Verify watermark**

Add a file, edit it, enable watermark with a real PNG, pick a corner, Save, convert. Expected: the image appears baked into the corner of every frame of the output.

- [ ] **Step 5: Verify subtitles**

Add a file, edit it, enable subtitles with a real `.srt`, Save, convert. Expected: subtitle text appears burned into the video frames at the right timestamps.

- [ ] **Step 6: Verify audio mute/replace**

Add a file, edit it, enable "Без звука", Save, convert — expected: output has no audio track. Then try "Заменить на файл…" instead — expected: output's audio is the replacement file, not the original.

- [ ] **Step 7: Verify filters**

Add a file, edit it, move the brightness/contrast/saturation sliders and pick a rotation, Save, convert. Expected: the output is visibly brighter/rotated as configured.

- [ ] **Step 8: Verify the edit-icon indicator and Reset**

After saving edits on a file, confirm its queue-row pencil icon is now accent-colored. Open it again, click "Сбросить", confirm all toggles clear and the icon returns to neutral color once saved again with everything off.

- [ ] **Step 9: Report back**

Note anything that looks or behaves wrong — particularly the ffmpeg filter-graph ordering (crop→rotate/flip→eq→watermark→subtitles→output-scale) and the watermark/subtitles label-graph construction, since those are the parts a unit test can verify as *strings* but not as *actual correct pixels on screen*.
