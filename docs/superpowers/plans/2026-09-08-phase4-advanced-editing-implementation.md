# ApriConverter Phase 4 (Advanced Editing) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace Phase 3's single trim range with multiple hard-cut segments per file, and add a 0.5x–2x playback speed control — both still composed into a single ffmpeg pass.

**Architecture:** `EditSettings.TrimStart`/`TrimEnd` (a single nullable range) is replaced by `TrimSegments: IReadOnlyList<TrimSegment>` (a list of `Start`/`End` pairs). A hybrid strategy keeps the common single-trim case fast: exactly 1 segment still uses Phase 1-3's process-level `-ss`/`-t`; 2+ segments use ffmpeg's `select`/`aselect` filters (the only way to express multiple ranges from one input in one pass — necessarily slower since it decodes the whole file, but only paid when the user actually wants multiple segments). Speed is `setpts=PTS/{factor}` (video, always last in the chain so burned-in subtitles play back at the new speed rather than desyncing) and `atempo={factor}` (audio, the first real use of an `-af` argument in this codebase — Phase 1-3's audio handling was `-map`/`-an`/`-c:a` only).

**Tech Stack:** .NET 8 WPF, CommunityToolkit.Mvvm, xUnit + FluentAssertions, ffmpeg (unchanged from Phases 1-3).

**Spec:** docs/superpowers/specs/2026-09-08-phase4-advanced-editing-design.md

## Global Constraints

- .NET 8, nullable-reference-types enabled (matches existing projects).
- `ApriConverter.Core` stays pure domain logic — no WPF/FFmpeg/System.Management references.
- TDD: write the failing test, watch it fail for the right reason, then implement.
- `TrimSegment(TimeSpan Start, TimeSpan End)` always carries both bounds — there is no more "open-ended" trim (only-start or only-end) as Phase 3 briefly allowed; the segment-list UI naturally defaults `End` to the source's full duration when adding a segment, which covers that case without needing nullable bounds.
- Hybrid trim performance rule (spec §6.1): exactly 1 `TrimSegment` → fast `-ss`/`-t` process-level trim (no `select` filter at all). 2+ segments → `select`/`aselect` filter-based join. 0 segments → no trim.
- `SpeedFactor` (video `setpts`) is always the LAST video filter in the chain, after Phase 3's crop/rotate/eq/watermark/subtitles — subtitles must be burned in at the original timing before the whole stream is time-scaled.
- `SpeedFactor != 1.0` or 2+ `TrimSegments` requires audio re-encoding — both are incompatible with `AudioCodec.Copy`, mirroring Phase 3's existing `VideoCodec.Copy` + video-filter guard (throw a clear `InvalidOperationException`, don't let ffmpeg fail with an opaque error).
- `FFmpegErrorTranslator` needs no new patterns for this phase — the two new incompatibility guards throw in C# before any ffmpeg process starts, so there is no new ffmpeg error string to translate.

---

### Task 1: Core model — TrimSegment record, EditSettings.TrimSegments/SpeedFactor

**Files:**
- Create: `src/ApriConverter.Core/Models/TrimSegment.cs`
- Modify: `src/ApriConverter.Core/Models/EditSettings.cs`
- Modify: `tests/ApriConverter.Tests/EditSettingsTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: `TrimSegment(TimeSpan Start, TimeSpan End)` record, `EditSettings.TrimSegments` (`IReadOnlyList<TrimSegment>`, defaults to empty), `EditSettings.SpeedFactor` (`double`, defaults to `1.0`) — consumed by every later task in this plan.

- [ ] **Step 1: Write the failing tests**

Modify `tests/ApriConverter.Tests/EditSettingsTests.cs`'s existing `DefaultEditSettings_HasNoOperationsEnabled` test — replace:
```csharp
        edit.TrimStart.Should().BeNull();
        edit.TrimEnd.Should().BeNull();
```
with:
```csharp
        edit.TrimSegments.Should().BeEmpty();
        edit.SpeedFactor.Should().Be(1.0);
```
Then add a new test to the same class:
```csharp
    [Fact]
    public void TrimSegment_RecordEquality_ComparesByValue()
    {
        var a = new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        var b = new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));

        a.Should().Be(b);
        a.Start.Should().Be(TimeSpan.FromSeconds(1));
        a.End.Should().Be(TimeSpan.FromSeconds(5));
    }
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter EditSettingsTests`
Expected: FAIL — `TrimSegment` doesn't exist; `EditSettings.TrimStart`/`TrimEnd` still exist (compile error once Step 3 removes them, but first confirm the NEW assertions fail against the OLD model by temporarily noting `TrimSegments`/`SpeedFactor` are undefined members — this is a compile-time failure, which satisfies "run to see it fail for the right reason" for a model-addition task).

- [ ] **Step 3: Write the implementation**

`src/ApriConverter.Core/Models/TrimSegment.cs`:
```csharp
namespace ApriConverter.Core.Models;

public sealed record TrimSegment(TimeSpan Start, TimeSpan End);
```

Modify `src/ApriConverter.Core/Models/EditSettings.cs` — replace:
```csharp
    public TimeSpan? TrimStart { get; init; }
    public TimeSpan? TrimEnd { get; init; }
```
with:
```csharp
    public IReadOnlyList<TrimSegment> TrimSegments { get; init; } = Array.Empty<TrimSegment>();
```
and add, after `FlipVertical`:
```csharp
    public double SpeedFactor { get; init; } = 1.0;
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter EditSettingsTests`
Expected: FAIL initially with compile errors everywhere else `TrimStart`/`TrimEnd` are referenced (`EditViewModel.cs`, `FFmpegArgumentBuilder.cs`, `FFmpegFilterGraphBuilder.cs` doesn't reference them directly but check, `EditViewModelTests.cs`, `FFmpegArgumentBuilderTests.cs`, `FFmpegProcessRunnerTests.cs`) — **this task does NOT fix those other files**; that ripple is Tasks 2, 3, and 5's job. For THIS task, temporarily verify `EditSettingsTests.cs` alone compiles and passes by checking there are no other compile errors originating from `EditSettingsTests.cs` itself (there won't be — it only constructs `new EditSettings()` and the new `TrimSegment` record, neither of which touches the old fields). Run `dotnet build tests/ApriConverter.Tests` and confirm the ONLY errors are in the files this task's report should list as "will be fixed in a later task" — if `dotnet test --filter EditSettingsTests` itself won't run due to unrelated compile errors elsewhere in the same test project, that's expected and acceptable for this task; note it in the report rather than trying to fix those other files now.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.Core/Models/TrimSegment.cs src/ApriConverter.Core/Models/EditSettings.cs tests/ApriConverter.Tests/EditSettingsTests.cs
git commit -m "feat(core): replace EditSettings.TrimStart/TrimEnd with TrimSegments list, add SpeedFactor"
```

---

### Task 2: FFmpegFilterGraphBuilder — segment-select (2+ segments) and speed filters

**Files:**
- Modify: `src/ApriConverter.FFmpeg/FFmpegFilterGraphBuilder.cs`
- Modify: `tests/ApriConverter.Tests/FFmpegFilterGraphBuilderTests.cs`

**Interfaces:**
- Consumes: `EditSettings.TrimSegments`/`SpeedFactor`, `TrimSegment` (Task 1).
- Produces: `FFmpegFilterGraphBuilder.Build(EditSettings?, int, int) -> string?` (extended, same signature) — consumed by `FFmpegArgumentBuilder` (Task 3). New: `FFmpegFilterGraphBuilder.BuildAudio(EditSettings?) -> string?` — consumed by `FFmpegArgumentBuilder` (Task 3).

This is the highest-risk pure-logic task in this plan — exactly like Phase 3's equivalent task, ffmpeg filter-graph syntax has real footguns. This task does NOT need to touch the hybrid 1-segment case (that stays a process-level `-ss`/`-t` in `FFmpegArgumentBuilder`, Task 3) — `FFmpegFilterGraphBuilder` only ever sees the 2+-segment `select` path, since Task 3 will simply not call into the segment portion of this builder when `TrimSegments.Count <= 1`.

- [ ] **Step 1: Write the failing tests**

Add to `tests/ApriConverter.Tests/FFmpegFilterGraphBuilderTests.cs`:
```csharp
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
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegFilterGraphBuilderTests`
Expected: FAIL — `BuildAudio` doesn't exist; `Build` doesn't handle `TrimSegments`/`SpeedFactor` yet.

- [ ] **Step 3: Write the implementation**

Replace the full contents of `src/ApriConverter.FFmpeg/FFmpegFilterGraphBuilder.cs` with:
```csharp
using System.Globalization;
using System.Linq;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

/// <summary>Builds the `-vf`/`-af` filter-graph strings for FFmpegArgumentBuilder from an
/// EditSettings. Pure string construction — no process I/O, no file access. Watermark overlay
/// is the only operation needing explicit ffmpeg pad labels (movie= is a second source inside
/// the graph); every other operation is a plain comma-chained filter that ffmpeg auto-wraps
/// with implicit [in]/[out] labels. The 2+-segment `select` filter and the speed `setpts`/
/// `atempo` filters are both plain single-input filters too — only watermark ever needs labels.
/// Exactly 1 TrimSegment is deliberately NOT handled here (FFmpegArgumentBuilder uses the
/// faster process-level -ss/-t for that case) — this builder only ever sees 0 or 2+ segments.</summary>
public static class FFmpegFilterGraphBuilder
{
    public static string? Build(EditSettings? edit, int sourceWidth, int sourceHeight)
    {
        if (edit is null) return null;

        var preFilters = BuildPreOverlayFilters(edit, sourceWidth, sourceHeight);

        string? graph;
        if (edit.Watermark is WatermarkSettings watermark)
        {
            var (effectiveWidth, _) = EffectiveFrameSizeAfterPreFilters(edit, sourceWidth, sourceHeight);
            graph = BuildWithWatermark(edit, watermark, preFilters, effectiveWidth);
        }
        else
        {
            var allFilters = new List<string>(preFilters);
            if (edit.SubtitleFilePath is string subtitlePath)
                allFilters.Add($"subtitles={EscapeFilterPath(subtitlePath)}");
            graph = allFilters.Count > 0 ? string.Join(",", allFilters) : null;
        }

        return ApplySpeed(graph, edit.SpeedFactor, hasExplicitLabels: edit.Watermark is not null);
    }

    public static string? BuildAudio(EditSettings? edit)
    {
        if (edit is null) return null;

        var filters = new List<string>();
        if (edit.TrimSegments.Count >= 2)
        {
            filters.Add($"aselect='{SegmentConditions(edit.TrimSegments)}'");
            filters.Add("asetpts=N/SR/TB");
        }
        if (edit.SpeedFactor != 1.0)
            filters.Add(FormattableString.Invariant($"atempo={edit.SpeedFactor}"));

        return filters.Count > 0 ? string.Join(",", filters) : null;
    }

    private static List<string> BuildPreOverlayFilters(EditSettings edit, int sourceWidth, int sourceHeight)
    {
        var filters = new List<string>();

        if (edit.TrimSegments.Count >= 2)
            filters.Add($"select='{SegmentConditions(edit.TrimSegments)}',setpts=N/FRAME_RATE/TB");

        if (edit.Crop is CropRect crop)
        {
            var (w, h) = ClampedCropSize(crop, sourceWidth, sourceHeight);
            filters.Add(FormattableString.Invariant($"crop={w}:{h}:{Math.Max(0, crop.X)}:{Math.Max(0, crop.Y)}"));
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

    private static string SegmentConditions(IReadOnlyList<TrimSegment> segments) =>
        string.Join("+", segments.Select(s => FormattableString.Invariant($"between(t,{s.Start.TotalSeconds},{s.End.TotalSeconds})")));

    private static (int Width, int Height) ClampedCropSize(CropRect crop, int sourceWidth, int sourceHeight)
    {
        var x = Math.Max(0, crop.X);
        var y = Math.Max(0, crop.Y);
        var w = Math.Max(1, Math.Min(crop.Width, sourceWidth - x));
        var h = Math.Max(1, Math.Min(crop.Height, sourceHeight - y));
        return (w, h);
    }

    private static (int Width, int Height) EffectiveFrameSizeAfterPreFilters(EditSettings edit, int sourceWidth, int sourceHeight)
    {
        var width = sourceWidth;
        var height = sourceHeight;

        if (edit.Crop is CropRect crop)
            (width, height) = ClampedCropSize(crop, sourceWidth, sourceHeight);

        if (edit.Rotation is RotationDegrees.Rotate90 or RotationDegrees.Rotate270)
            (width, height) = (height, width);

        return (width, height);
    }

    private static string BuildWithWatermark(EditSettings edit, WatermarkSettings watermark, List<string> preFilters, int effectiveFrameWidth)
    {
        var targetWidthPx = Math.Max(1, (int)Math.Round(effectiveFrameWidth * watermark.Scale));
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

    private static string? ApplySpeed(string? graph, double speedFactor, bool hasExplicitLabels)
    {
        if (speedFactor == 1.0) return graph;

        var speedFilter = FormattableString.Invariant($"setpts=PTS/{speedFactor}");
        if (graph is null) return speedFilter;

        if (hasExplicitLabels)
        {
            var withoutFinalLabel = graph.Replace("[out]", "[prespeed]");
            return $"{withoutFinalLabel};[prespeed]{speedFilter}[out]";
        }

        return $"{graph},{speedFilter}";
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

    private static string EscapeFilterPath(string path)
    {
        var normalized = path.Replace('\\', '/');
        var sb = new System.Text.StringBuilder(normalized.Length + 8);
        foreach (var c in normalized)
        {
            if (c is ':' or '\'' or ',' or ';' or '[' or ']' or '\\') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegFilterGraphBuilderTests`
Expected: PASS — all pre-existing Phase 3 tests (crop/rotate/eq/watermark/subtitles combinations, unaffected by this change) plus the new ones above.

- [ ] **Step 5: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegFilterGraphBuilder.cs tests/ApriConverter.Tests/FFmpegFilterGraphBuilderTests.cs
git commit -m "feat(ffmpeg): add segment-select and speed filters to FFmpegFilterGraphBuilder"
```

---

### Task 3: FFmpegArgumentBuilder — hybrid trim, -af emission, Copy-codec guards

**Files:**
- Modify: `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`
- Modify: `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`

**Interfaces:**
- Consumes: `FFmpegFilterGraphBuilder.Build`/`BuildAudio` (Task 2), `EditSettings.TrimSegments`/`SpeedFactor`, `TrimSegment` (Task 1).
- Produces: `FFmpegArgumentBuilder.Build(string, EncodingSettings, string, EditSettings?, int, int) -> IReadOnlyList<string>` (same signature as Phase 3 — no new parameters) — consumed by `FFmpegProcessRunner` (unchanged call site, Phase 3).

- [ ] **Step 1: Fix the existing tests that reference the old TrimStart/TrimEnd fields**

In `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`, replace these 4 existing tests entirely:

Replace `Build_TrimStartOnly_AddsSsBeforeInput`:
```csharp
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
```

Replace `Build_TrimStartAndEnd_AddsSsBeforeInputAndComputedDurationAfter` — delete it entirely (the test above already covers exactly this case with the new model; there is no longer a separate "start and end both set" case since a `TrimSegment` always has both).

Replace `Build_TrimEndOnly_AddsDurationWithoutSs`:
```csharp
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
```

Replace `Build_TrimEndBeforeTrimStart_OmitsTArgumentInsteadOfEmittingNegativeDuration`:
```csharp
    [Fact]
    public void Build_OneTrimSegmentEndBeforeStart_OmitsTArgumentInsteadOfEmittingNegativeDuration()
    {
        var encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        var edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(10)) } };

        var args = FFmpegArgumentBuilder.Build("in.mp4", encoding, "out.mp4", edit, 1920, 1080);

        args.Should().NotContain("-t");
    }
```

- [ ] **Step 2: Write the new failing tests**

Add to `tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs`:
```csharp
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
```
Add `using ApriConverter.Core.Models;` if `TrimSegment` isn't already resolvable — it's in the same namespace already imported for `EditSettings`/`CropRect`, so no new using should be needed.

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: FAIL — compile errors from the old `TrimStart`/`TrimEnd`-referencing tests you haven't deleted yet (fix those first per Step 1), then the new tests fail because `Build` doesn't implement the hybrid trim/`-af`/guard logic yet.

- [ ] **Step 4: Modify the implementation**

Replace the full contents of `src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs`'s `Build` method (keep `CombineWithOutputScale`/`MapVideoCodec`/`MapAudioCodec` unchanged) with:
```csharp
    public static IReadOnlyList<string> Build(string inputFilePath, EncodingSettings encoding, string outputFilePath, EditSettings? edit = null, int sourceWidth = 0, int sourceHeight = 0)
    {
        var args = new List<string> { "-y" };

        var singleSegment = edit?.TrimSegments.Count == 1 ? edit.TrimSegments[0] : null;
        if (singleSegment is TrimSegment fastTrim)
        {
            args.Add("-ss");
            args.Add(fastTrim.Start.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture));
        }

        args.Add("-i");
        args.Add(inputFilePath);

        var hasReplacementAudio = edit?.MuteAudio != true && edit?.ReplacementAudioPath is not null;
        if (hasReplacementAudio)
        {
            args.Add("-i");
            args.Add(edit!.ReplacementAudioPath);
        }

        if (singleSegment is TrimSegment fastTrimForDuration)
        {
            var duration = fastTrimForDuration.End - fastTrimForDuration.Start;
            if (duration > TimeSpan.Zero)
            {
                args.Add("-t");
                args.Add(duration.TotalSeconds.ToString(CultureInfo.InvariantCulture));
            }
        }

        var editFilterChain = FFmpegFilterGraphBuilder.Build(edit, sourceWidth, sourceHeight);
        var finalVideoFilter = CombineWithOutputScale(editFilterChain, encoding.Width, encoding.Height, edit?.Watermark is not null);
        if (finalVideoFilter is not null && encoding.VideoCodec == VideoCodec.Copy)
            throw new InvalidOperationException("Нельзя применить видеофильтры (обрезка, кадрирование, водяной знак, фильтры, скорость) при копировании видеопотока без перекодирования — выберите другой видеокодек.");
        if (finalVideoFilter is not null)
        {
            args.Add("-vf");
            args.Add(finalVideoFilter);
        }

        var audioFilterChain = FFmpegFilterGraphBuilder.BuildAudio(edit);
        var needsAudioFilter = audioFilterChain is not null && edit?.MuteAudio != true;
        if (needsAudioFilter && encoding.AudioCodec == AudioCodec.Copy)
            throw new InvalidOperationException("Нельзя применить аудиофильтры (сегментная обрезка, изменение скорости) при копировании аудиопотока без перекодирования — выберите другой аудиокодек.");
        if (needsAudioFilter)
        {
            args.Add("-af");
            args.Add(audioFilterChain!);
        }

        if (hasReplacementAudio)
        {
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add("1:a:0");
        }
        else if (edit?.MuteAudio != true && edit?.AudioTrackIndex is int audioTrackIndex)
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
```
Note the `singleSegment is TrimSegment fastTrim` / `singleSegment is TrimSegment fastTrimForDuration` split into two separate pattern-match sites (rather than one variable reused across the `-i` insertion point) — this mirrors exactly where Phase 3's `TrimStart`/`TrimEnd` checks were positioned (one before `-i`, one after the replacement-audio `-i`), now both reading from the same single `TrimSegment` instead of two independent nullable fields.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegArgumentBuilderTests`
Expected: PASS — all pre-existing Phase 3 tests not touched by Step 1 (crop, watermark, mute, replacement-audio, audio-track-index, video-copy-guard tests, etc. — unaffected by this change) plus all the new/replaced ones above. Then run the FULL suite (`dotnet test`) to confirm `FFmpegProcessRunnerTests`/`FFmpegHardwareBenchmarkServiceTests` (which also call this method, unaffected since none pass `EditSettings`) still pass unchanged.

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.FFmpeg/FFmpegArgumentBuilder.cs tests/ApriConverter.Tests/FFmpegArgumentBuilderTests.cs
git commit -m "feat(ffmpeg): hybrid segment trim, -af emission, and Copy-codec guards in FFmpegArgumentBuilder"
```

---

### Task 4: Real end-to-end multi-segment and speed integration tests

**Files:**
- Modify: `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs`

**Interfaces:**
- Consumes: `FFmpegProcessRunner.RunAsync` (Phase 1, unchanged), `EditSettings.TrimSegments`/`SpeedFactor`, `TrimSegment` (Task 1), `FFprobeService`/`IMediaProbe` (Phase 1).
- Produces: nothing new — this task adds test coverage proving Task 3's argument-string logic produces a REAL output file with the actually-expected duration, per this plan's TDD-then-verify pattern (matching Phase 3's Task 11).

- [ ] **Step 1: Fix the existing test that references the old TrimStart/TrimEnd fields**

In `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs`, find the existing `RunAsync_JobWithTrim_ProducesOutputOfExpectedShorterDuration` test (from Phase 3) and change:
```csharp
            Edit = new EditSettings { TrimStart = TimeSpan.FromSeconds(1), TrimEnd = TimeSpan.FromSeconds(3) }
```
to:
```csharp
            Edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)) } }
```
(Leave the rest of that test, including its `"TrimStart=1s, TrimEnd=3s should produce a ~2s output"` assertion message string, exactly as-is — it's just a human-readable message, not a compiled reference to the old fields.)

- [ ] **Step 2: Write the new failing tests**

Add to `tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs` (same class, same `[SkippableFact]`/shared-field pattern as the existing trim/crop tests):
```csharp
    [SkippableFact]
    public async Task RunAsync_JobWithTwoTrimSegments_ProducesOutputWithCombinedSegmentDuration()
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
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 500, AudioBitrateKbps = 64 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { TrimSegments = new[] { new TrimSegment(TimeSpan.Zero, TimeSpan.FromSeconds(1)), new TrimSegment(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)) } }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Duration.TotalSeconds.Should().BeApproximately(2.0, 0.5, "two 1-second segments joined should produce a ~2s output");
    }

    [SkippableFact]
    public async Task RunAsync_JobWithDoubleSpeed_ProducesOutputOfHalfTheOriginalDuration()
    {
        Skip.If(!_ffmpegAvailable, "tools/ffmpeg binaries not present — see tools/ffmpeg/README.md");

        // _sampleVideoPath is a REAL 3-second clip (generated by this class's constructor via
        // `testsrc=duration=3`) — the MediaFile.Duration below is metadata only (used for
        // progress-percentage math, not validated against the real file), but the SpeedFactor
        // math in this assertion must be checked against the file's ACTUAL 3-second length,
        // not whatever Duration happens to say. 3s / 2.0x = ~1.5s expected output.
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
            Encoding = new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 500, AudioBitrateKbps = 64 },
            OutputFilePath = _outputPath,
            Edit = new EditSettings { SpeedFactor = 2.0 }
        };

        await runner.RunAsync(job, new Progress<ConversionProgress>(), CancellationToken.None);
        var outputInfo = await probe.ProbeAsync(_outputPath);

        outputInfo.IsCorrupted.Should().BeFalse();
        outputInfo.Duration.TotalSeconds.Should().BeApproximately(1.5, 0.5, "2x speed on the real 3s source clip should produce a ~1.5s output");
    }
```
(`_repoRoot`/`_sampleVideoPath`/`_outputPath`/`_settingsFile`/`_ffmpegAvailable` are the existing shared fields already set up by this test class's constructor — reuse as-is, do not redeclare. `_sampleVideoPath`'s generated clip duration comes from the constructor's own `-f lavfi testsrc=duration=...` setup — check the existing constructor for its actual configured duration and adjust these two new tests' segment/source-duration values if the generated clip is shorter than 5/4 seconds respectively; the values above assume a clip at least that long, matching what the pre-existing `RunAsync_JobWithTrim_...`/`RunAsync_JobWithCrop_...` tests already assume.)

- [ ] **Step 3: Run tests to verify they pass (or skip cleanly)**

Run: `dotnet test tests/ApriConverter.Tests --filter FFmpegProcessRunnerTests`
Expected: PASS (2 new tests, real multi-segment/speed output verified via re-probing), or SKIPPED if `tools/ffmpeg` binaries are absent.

- [ ] **Step 4: Commit**

```bash
git add tests/ApriConverter.Tests/FFmpegProcessRunnerTests.cs
git commit -m "test(ffmpeg): add real end-to-end multi-segment trim and speed integration tests"
```

---

### Task 5: EditViewModel — segment-list UI state, TrimSegmentViewModel, SpeedFactor

**Files:**
- Modify: `src/ApriConverter.App/ViewModels/EditViewModel.cs`
- Modify: `tests/ApriConverter.Tests/EditViewModelTests.cs`

**Interfaces:**
- Consumes: `EditSettings.TrimSegments`/`SpeedFactor`, `TrimSegment` (Task 1).
- Produces: `TrimSegmentViewModel` (public class, `Start`/`End` observable `TimeSpan` properties), `EditViewModel.TrimSegments` (`ObservableCollection<TrimSegmentViewModel>`), `AddSegmentCommand`, `RemoveSegmentCommand(TrimSegmentViewModel)`, `HasTrimSegments` (`bool`), `SpeedFactor` (`double`, observable) — consumed by `MainWindow.xaml`'s Edit section (Task 6).

- [ ] **Step 1: Fix the existing tests that reference the old TrimEnabled/TrimStart/TrimEnd properties**

In `tests/ApriConverter.Tests/EditViewModelTests.cs`, replace these 5 existing tests entirely:

Replace `Constructor_NoInitialEdit_DefaultsCropToFullFrameAndTrimEndToDuration`:
```csharp
    [Fact]
    public void Constructor_NoInitialEdit_DefaultsCropToFullFrameAndEmptyTrimSegments()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.CropWidth.Should().Be(1920);
        vm.CropHeight.Should().Be(1080);
        vm.CropEnabled.Should().BeFalse();
        vm.TrimSegments.Should().BeEmpty();
        vm.HasTrimSegments.Should().BeFalse();
        vm.SpeedFactor.Should().Be(1.0);
    }
```

Replace `Constructor_WithInitialEdit_LoadsAllFieldsAndEnablesTheirToggles` — remove the `TrimStart = ..., TrimEnd = ...,` line from the `edit` object initializer and add `SpeedFactor = 1.5,` to it instead, and replace the two trim assertions:
```csharp
    [Fact]
    public void Constructor_WithInitialEdit_LoadsAllFieldsAndEnablesTheirToggles()
    {
        var edit = new EditSettings
        {
            TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30)) },
            Crop = new CropRect(10, 20, 800, 600),
            Watermark = new WatermarkSettings { ImagePath = "C:\\logo.png", Position = WatermarkPosition.TopLeft, Scale = 0.25, Opacity = 0.5 },
            SubtitleFilePath = "C:\\subs.srt",
            AudioTrackIndex = 1, MuteAudio = false, ReplacementAudioPath = "C:\\music.mp3",
            Brightness = 0.2, Contrast = -0.1, Saturation = 0.3,
            Rotation = RotationDegrees.Rotate90, FlipHorizontal = true,
            SpeedFactor = 1.5
        };

        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), edit, new FakeThumbnailService(), _ => { }, () => { });

        vm.TrimSegments.Should().HaveCount(1);
        vm.TrimSegments[0].Start.Should().Be(TimeSpan.FromSeconds(2));
        vm.TrimSegments[0].End.Should().Be(TimeSpan.FromSeconds(30));
        vm.HasTrimSegments.Should().BeTrue();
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
        vm.SpeedFactor.Should().Be(1.5);
    }
```

Replace `CanSave_TrimDisabled_IsTrue`:
```csharp
    [Fact]
    public void CanSave_NoSegments_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.CanSave.Should().BeTrue();
    }
```

Replace `CanSave_TrimEnabledWithStartBeforeEnd_IsTrue`:
```csharp
    [Fact]
    public void CanSave_AllSegmentsValid_IsTrue()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(5);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);

        vm.CanSave.Should().BeTrue();
    }
```

Replace `CanSave_TrimEnabledWithStartAtOrAfterEnd_IsFalse`:
```csharp
    [Fact]
    public void CanSave_AnySegmentInvalid_IsFalse()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(20);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);

        vm.CanSave.Should().BeFalse();
    }
```

Replace `SaveCommand_CanExecute_ReflectsCanSaveAfterTrimRangeBecomesInvalid`:
```csharp
    [Fact]
    public void SaveCommand_CanExecute_ReflectsCanSaveAfterASegmentBecomesInvalid()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(5);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);
        vm.SaveCommand.CanExecute(null).Should().BeTrue();

        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(20);

        vm.SaveCommand.CanExecute(null).Should().BeFalse("SaveCommand.NotifyCanExecuteChanged() must fire from a segment's own PropertyChanged, not just the collection changing");
    }
```

- [ ] **Step 2: Write the new failing tests**

Add to `tests/ApriConverter.Tests/EditViewModelTests.cs`:
```csharp
    [Fact]
    public void AddSegmentCommand_FirstSegment_DefaultsToZeroThroughSourceDuration()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.AddSegmentCommand.Execute(null);

        vm.TrimSegments.Should().HaveCount(1);
        vm.TrimSegments[0].Start.Should().Be(TimeSpan.Zero);
        vm.TrimSegments[0].End.Should().Be(TimeSpan.FromSeconds(60));
        vm.HasTrimSegments.Should().BeTrue();
    }

    [Fact]
    public void AddSegmentCommand_SecondSegment_DefaultsStartToPreviousSegmentsEnd()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(20);

        vm.AddSegmentCommand.Execute(null);

        vm.TrimSegments.Should().HaveCount(2);
        vm.TrimSegments[1].Start.Should().Be(TimeSpan.FromSeconds(20));
        vm.TrimSegments[1].End.Should().Be(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void RemoveSegmentCommand_RemovesTheGivenSegmentAndClearsHasTrimSegments()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });
        vm.AddSegmentCommand.Execute(null);
        var segment = vm.TrimSegments[0];

        vm.RemoveSegmentCommand.Execute(segment);

        vm.TrimSegments.Should().BeEmpty();
        vm.HasTrimSegments.Should().BeFalse();
    }

    [Fact]
    public void SaveCommand_WithSegments_PassesEditSettingsWithTrimSegmentsSet()
    {
        EditSettings? saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { });
        vm.AddSegmentCommand.Execute(null);
        vm.TrimSegments[0].Start = TimeSpan.FromSeconds(5);
        vm.TrimSegments[0].End = TimeSpan.FromSeconds(10);

        vm.SaveCommand.Execute(null);

        saved.Should().NotBeNull();
        saved!.TrimSegments.Should().Equal(new TrimSegment(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void SpeedFactor_DefaultsToOne()
    {
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), _ => { }, () => { });

        vm.SpeedFactor.Should().Be(1.0);
    }

    [Fact]
    public void SaveCommand_SpeedFactorChanged_PassesEditSettingsWithSpeedFactorSet()
    {
        EditSettings? saved = null;
        var vm = new EditViewModel(Guid.NewGuid(), MakeSource(), null, new FakeThumbnailService(), e => saved = e, () => { })
        {
            SpeedFactor = 1.5
        };

        vm.SaveCommand.Execute(null);

        saved.Should().NotBeNull();
        saved!.SpeedFactor.Should().Be(1.5);
    }
```
Also extend the existing `ResetCommand_AfterLoadingAnEdit_RevertsAllTogglesToOff` test — change its `edit` object initializer to also include `TrimSegments = new[] { new TrimSegment(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)) }, SpeedFactor = 1.5,` and add two assertions after the existing ones:
```csharp
        vm.TrimSegments.Should().BeEmpty();
        vm.SpeedFactor.Should().Be(1.0);
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/ApriConverter.Tests --filter EditViewModelTests`
Expected: FAIL — compile errors from the old `TrimEnabled`/`TrimStart`/`TrimEnd` references you haven't replaced yet (fix per Step 1 first), then the new tests fail because `TrimSegments`/`AddSegmentCommand`/`RemoveSegmentCommand`/`HasTrimSegments`/`SpeedFactor` don't exist yet.

- [ ] **Step 4: Write the implementation**

In `src/ApriConverter.App/ViewModels/EditViewModel.cs`, add `using System.Collections.ObjectModel;` to the usings (`using System.Linq;` is already present, added by Phase 3's `AudioTrackOptions` — do not add it a second time).

Add this new public class at the bottom of the file (after the closing `}` of `EditViewModel`):
```csharp
public partial class TrimSegmentViewModel : ObservableObject
{
    [ObservableProperty] private TimeSpan _start;
    [ObservableProperty] private TimeSpan _end;
}
```

In `EditViewModel`, remove these three fields:
```csharp
    [ObservableProperty] private bool _trimEnabled;
    [ObservableProperty] private TimeSpan _trimStart;
    [ObservableProperty] private TimeSpan _trimEnd;
```
and replace them with:
```csharp
    public ObservableCollection<TrimSegmentViewModel> TrimSegments { get; } = new();
    [ObservableProperty] private double _speedFactor = 1.0;
```

Change `CanSave` from:
```csharp
    public bool CanSave => !TrimEnabled || TrimStart < TrimEnd;
```
to:
```csharp
    public bool CanSave => TrimSegments.All(s => s.Start < s.End);

    public bool HasTrimSegments => TrimSegments.Count > 0;
```

Remove these three partial methods:
```csharp
    partial void OnTrimEnabledChanged(bool value) => RaiseCanSaveChanged();
    partial void OnTrimStartChanged(TimeSpan value) => RaiseCanSaveChanged();
    partial void OnTrimEndChanged(TimeSpan value) => RaiseCanSaveChanged();
```
(`RaiseCanSaveChanged` itself stays — it's still used elsewhere and by the new segment-change wiring below.)

In the constructor, remove:
```csharp
        TrimEnd = source.Duration;
```
and add, right after the field assignments (before the `if (initialEdit is EditSettings edit)` check):
```csharp
        TrimSegments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasTrimSegments));
            RaiseCanSaveChanged();
        };
```

In `LoadFrom`, replace:
```csharp
        if (edit.TrimStart is TimeSpan ts) { TrimEnabled = true; TrimStart = ts; }
        if (edit.TrimEnd is TimeSpan te) { TrimEnabled = true; TrimEnd = te; }
```
with:
```csharp
        foreach (var segment in edit.TrimSegments)
            AddSegmentViewModel(segment.Start, segment.End);
```
and add, at the very end of `LoadFrom` (after `FlipVertical = edit.FlipVertical;`):
```csharp
        SpeedFactor = edit.SpeedFactor;
```

Add this new private helper (used by both `LoadFrom` and `AddSegment`):
```csharp
    private void AddSegmentViewModel(TimeSpan start, TimeSpan end)
    {
        var segment = new TrimSegmentViewModel { Start = start, End = end };
        segment.PropertyChanged += (_, _) => RaiseCanSaveChanged();
        TrimSegments.Add(segment);
    }
```

Add two new commands (near the other `[RelayCommand]`-attributed methods):
```csharp
    [RelayCommand]
    private void AddSegment()
    {
        var start = TrimSegments.Count > 0 ? TrimSegments[^1].End : TimeSpan.Zero;
        AddSegmentViewModel(start, Source.Duration);
    }

    [RelayCommand]
    private void RemoveSegment(TrimSegmentViewModel segment) => TrimSegments.Remove(segment);
```

In `Reset()`, replace:
```csharp
        TrimEnabled = false; TrimStart = TimeSpan.Zero; TrimEnd = Source.Duration;
```
with:
```csharp
        TrimSegments.Clear();
        SpeedFactor = 1.0;
```

In `BuildEditSettings()`, replace:
```csharp
        var hasAnyEdit = TrimEnabled || CropEnabled
            || (WatermarkEnabled && WatermarkImagePath is not null)
            || (SubtitlesEnabled && SubtitleFilePath is not null)
            || AudioTrackIndex is not null || MuteAudio || ReplacementAudioPath is not null
            || BrightnessPercent != 0 || ContrastPercent != 0 || SaturationPercent != 0
            || Rotation != RotationDegrees.None || FlipHorizontal || FlipVertical;
```
with:
```csharp
        var hasAnyEdit = TrimSegments.Count > 0 || CropEnabled
            || (WatermarkEnabled && WatermarkImagePath is not null)
            || (SubtitlesEnabled && SubtitleFilePath is not null)
            || AudioTrackIndex is not null || MuteAudio || ReplacementAudioPath is not null
            || BrightnessPercent != 0 || ContrastPercent != 0 || SaturationPercent != 0
            || Rotation != RotationDegrees.None || FlipHorizontal || FlipVertical
            || SpeedFactor != 1.0;
```
and replace:
```csharp
            TrimStart = TrimEnabled ? TrimStart : null,
            TrimEnd = TrimEnabled ? TrimEnd : null,
```
with:
```csharp
            TrimSegments = TrimSegments.Select(s => new TrimSegment(s.Start, s.End)).ToList(),
```
and add, as the last property in the `new EditSettings { ... }` initializer (after `FlipVertical = FlipVertical`):
```csharp
            SpeedFactor = SpeedFactor
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/ApriConverter.Tests --filter EditViewModelTests`
Expected: PASS — all pre-existing tests not touched by Step 1 (crop, watermark, subtitles, audio, preview, reset-of-non-trim-fields, etc.) plus all new/replaced ones above.

- [ ] **Step 6: Commit**

```bash
git add src/ApriConverter.App/ViewModels/EditViewModel.cs tests/ApriConverter.Tests/EditViewModelTests.cs
git commit -m "feat(app): replace single trim range with segment list, add SpeedFactor to EditViewModel"
```

---

### Task 6: MainWindow.xaml — segment-list Trim UI and Speed section

**Files:**
- Modify: `src/ApriConverter.App/MainWindow.xaml`

**Interfaces:**
- Consumes: `EditViewModel.TrimSegments`/`HasTrimSegments`/`SpeedFactor`/`AddSegmentCommand`/`RemoveSegmentCommand` (Task 5), `TrimSegmentViewModel.Start`/`End` (Task 5).

Verified only by the user running the app (no GUI access in this environment) — build success and a full test-suite pass are this task's own automated gate.

- [ ] **Step 1: Replace the Trim expander's contents**

In `src/ApriConverter.App/MainWindow.xaml`, find the "Обрезка по времени" `Expander` (its `IsExpanded` is currently bound to `Editor.TrimEnabled`) and replace its ENTIRE contents (the `Expander` element itself, from its opening `<Expander Header="Обрезка по времени" ...>` tag through its matching closing `</Expander>`) with:
```xml
                                <Expander Header="Обрезка по времени" IsExpanded="{Binding Editor.HasTrimSegments, Mode=OneWay}" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <ItemsControl ItemsSource="{Binding Editor.TrimSegments}">
                                            <ItemsControl.ItemTemplate>
                                                <DataTemplate>
                                                    <Grid Margin="0,0,0,8">
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width="*"/>
                                                            <ColumnDefinition Width="12"/>
                                                            <ColumnDefinition Width="*"/>
                                                            <ColumnDefinition Width="8"/>
                                                            <ColumnDefinition Width="Auto"/>
                                                        </Grid.ColumnDefinitions>
                                                        <StackPanel>
                                                            <TextBlock Text="Начало" Style="{StaticResource FieldLabelStyle}"/>
                                                            <TextBox Text="{Binding Start, StringFormat=hh\\:mm\\:ss}"/>
                                                        </StackPanel>
                                                        <StackPanel Grid.Column="2">
                                                            <TextBlock Text="Конец" Style="{StaticResource FieldLabelStyle}"/>
                                                            <TextBox Text="{Binding End, StringFormat=hh\\:mm\\:ss}"/>
                                                        </StackPanel>
                                                        <Button Grid.Column="4" Style="{StaticResource BtnIconStyle}" VerticalAlignment="Bottom"
                                                                Command="{Binding DataContext.Editor.RemoveSegmentCommand, RelativeSource={RelativeSource AncestorType=Window}}"
                                                                CommandParameter="{Binding}">
                                                            <Path Width="14" Height="14" Stretch="Uniform" Stroke="{Binding RelativeSource={RelativeSource AncestorType=Button}, Path=Foreground}" StrokeThickness="2"
                                                                  Data="M18 6 L6 18 M6 6 L18 18"/>
                                                        </Button>
                                                    </Grid>
                                                </DataTemplate>
                                            </ItemsControl.ItemTemplate>
                                        </ItemsControl>
                                        <Button Content="Добавить отрезок" Style="{StaticResource BtnSecondaryStyle}" HorizontalAlignment="Left" Margin="0,0,0,8" Command="{Binding Editor.AddSegmentCommand}"/>
                                        <TextBlock Text="Начало отрезка должно быть раньше конца" Foreground="{DynamicResource AccentBrush}" FontSize="12"
                                                   Visibility="{Binding Editor.CanSave, Converter={StaticResource InverseBoolToVisibilityConverter}}"/>
                                    </StackPanel>
                                </Expander>
```
(The `CommandParameter="{Binding}"` on the remove button binds to the `TrimSegmentViewModel` item itself, matching `RemoveSegmentCommand(TrimSegmentViewModel segment)`'s parameter type — CommunityToolkit's generated `IRelayCommand` accepts `object?` and casts internally, so no converter is needed. This mirrors the existing `DataContext.OutputSettings.SelectedPreset` / `DataContext.Queue.CancelJobCommand` `RelativeSource AncestorType=Window` pattern already used elsewhere in this file to reach the top-level `MainViewModel` from inside an `ItemsControl.ItemTemplate`, where `DataContext` is otherwise the list item, not the window's view model.)

- [ ] **Step 2: Add the new Speed expander**

In the same "Редактировать" section, after the "Фильтры" `Expander`'s closing `</Expander>` tag (the last of the six groups from Phase 3) and before the closing `</StackPanel>`/`</ScrollViewer>` of the settings-groups column, add a new expander:
```xml
                                <Expander Header="Скорость" Margin="0,0,0,12">
                                    <StackPanel Margin="0,12,0,0">
                                        <TextBlock Text="{Binding Editor.SpeedFactor, StringFormat='Скорость: {0:F2}x'}" Style="{StaticResource FieldLabelStyle}"/>
                                        <Slider Minimum="0.5" Maximum="2.0" Value="{Binding Editor.SpeedFactor}" TickFrequency="0.1"/>
                                    </StackPanel>
                                </Expander>
```

- [ ] **Step 3: Build to verify the XAML parses**

Run: `dotnet build`
Expected: 0 errors. Then run the full test suite (`dotnet test`) to confirm nothing else regressed.

- [ ] **Step 4: Commit**

```bash
git add src/ApriConverter.App/MainWindow.xaml
git commit -m "feat(app): replace trim UI with a segment list, add the Скорость speed section"
```

---

### Task 7: Manual end-to-end acceptance (user-run)

**Files:** none (verification only).

**Interfaces:** exercises the full Phase 4 stack.

- [ ] **Step 1: Build, test, and run**

```bash
dotnet build
dotnet test
dotnet run --project src/ApriConverter.App
```
Expected: 0 build errors, all tests pass (real ffmpeg-dependent ones will run for real if `tools/ffmpeg` binaries are present, or SKIP cleanly otherwise).

- [ ] **Step 2: Verify single-segment trim (the fast path)**

Add a file, edit it, add exactly one segment (e.g. 5s–15s), Save, convert. Expected: output is ~10 seconds — behaves exactly like Phase 3's single trim did (verify there's no unexpected slowdown from decoding the whole file — this case should still use `-ss`/`-t`, not `select`).

- [ ] **Step 3: Verify multi-segment trim**

Add a file, edit it, add two or three segments (non-overlapping, in time order), Save, convert. Expected: output duration is the sum of the segments' individual durations, and the content is genuinely those segments joined back-to-back with a hard cut (no crossfade).

- [ ] **Step 4: Verify segment removal**

With 2+ segments added, click the remove (×) button on one row. Expected: that row disappears from the list; Save/convert only applies the remaining segment(s).

- [ ] **Step 5: Verify speed**

Add a file, edit it, set the Скорость slider to 2.0x, Save, convert (no trim/other edits). Expected: output plays back twice as fast and is roughly half the original duration, with audio pitch-corrected (not a chipmunk-voice pitch shift — `atempo` preserves pitch, unlike a naive resample).

- [ ] **Step 6: Verify speed combined with subtitles**

Add a file, edit it, enable subtitle burn-in with a real `.srt` AND set speed to 1.5x or 0.5x, Save, convert. Expected: the burned-in subtitle text appears at the correct (sped-up/slowed-down) moments in the output — i.e. still synced to what's happening on screen, not to the original untouched timestamps.

- [ ] **Step 7: Verify the Copy-codec guards**

If any output preset uses "copy" for video or audio codec (check Settings/Output Settings for such an option), try combining it with any edit operation. Expected: a clear Russian-language error rather than a generic ffmpeg failure or a corrupted silent/blank output.

- [ ] **Step 8: Report back**

Note anything that looks or behaves wrong — particularly the hybrid trim path (does 1-segment still feel as fast as Phase 3's trim did? does 2+ segments visibly take longer to convert, as expected?) and the speed+subtitle timing interaction, since those are the parts a unit test can verify as *strings* but not as *actual synced audio/video on screen*.
