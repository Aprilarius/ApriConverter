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
/// faster process-level -ss/-t for that case) — this builder only ever sees 0 or 2+ segments.
/// Known limitation: `between(t,S,E)` is evaluated independently per video frame and per audio
/// sample-block, so each segment boundary can drift by up to one frame between the video and
/// audio streams — this can accumulate into audible/visible lip-sync drift across many short
/// segments. Inherent to the select/aselect approach (spec §2.1 chose it over concat
/// deliberately); not fixable without a fundamentally different join strategy.</summary>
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

    public static string? BuildAudio(EditSettings? edit, bool includeSegmentSelect = true)
    {
        if (edit is null) return null;

        var filters = new List<string>();
        if (includeSegmentSelect && edit.TrimSegments.Count >= 2)
        {
            filters.Add($"aselect='{SegmentConditions(edit.TrimSegments)}'");
            filters.Add("asetpts=N/SR/TB");
        }
        if (Math.Abs(edit.SpeedFactor - 1.0) > 0.001)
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
            var (x, y, w, h) = ClampedCrop(crop, sourceWidth, sourceHeight);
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

    private static string SegmentConditions(IReadOnlyList<TrimSegment> segments) =>
        string.Join("+", segments.OrderBy(s => s.Start).Select(s => FormattableString.Invariant($"between(t,{s.Start.TotalSeconds},{s.End.TotalSeconds})")));

    /// <summary>Clamps a possibly out-of-bounds CropRect (nothing in the Edit screen's plain
    /// numeric TextBoxes stops a user from typing an X/Y/Width/Height larger than the source
    /// frame, or negative) to something ffmpeg's crop filter can actually apply. Previously only
    /// Width/Height were clamped here — X/Y were passed straight through as `Math.Max(0, ...)`
    /// with no UPPER bound, so an offset larger than the source (e.g. X=999999 on a 1920px-wide
    /// video) produced an invalid `crop=w:h:999999:y` filter that ffmpeg rejects outright,
    /// failing the whole job — silently breaking the UI's own "Values are clamped to the frame
    /// bounds during conversion" promise (Edit_CropClampNotice).</summary>
    private static (int X, int Y, int Width, int Height) ClampedCrop(CropRect crop, int sourceWidth, int sourceHeight)
    {
        var x = Math.Clamp(crop.X, 0, Math.Max(0, sourceWidth - 1));
        var y = Math.Clamp(crop.Y, 0, Math.Max(0, sourceHeight - 1));
        var w = Math.Max(1, Math.Min(crop.Width, sourceWidth - x));
        var h = Math.Max(1, Math.Min(crop.Height, sourceHeight - y));
        return (x, y, w, h);
    }

    /// <summary>Computes the frame dimensions AFTER crop and rotation (the two pre-overlay
    /// operations that change frame size/orientation) — used so the watermark's Scale (a
    /// fraction of "the frame") is measured against the frame the overlay actually composites
    /// onto, not the untouched source. Flip and eq don't change dimensions, so they're ignored
    /// here.</summary>
    private static (int Width, int Height) EffectiveFrameSizeAfterPreFilters(EditSettings edit, int sourceWidth, int sourceHeight)
    {
        var width = sourceWidth;
        var height = sourceHeight;

        if (edit.Crop is CropRect crop)
            (_, _, width, height) = ClampedCrop(crop, sourceWidth, sourceHeight);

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
        if (Math.Abs(speedFactor - 1.0) <= 0.001) return graph;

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

    /// <summary>ffmpeg filter-option paths need forward slashes, and every ffmpeg filtergraph
    /// syntax character escaped with a backslash so it is treated as a literal path character
    /// instead of a filter separator: the Windows drive-letter colon, plus '\'' ',' ';' '[' ']'
    /// which are all valid in Windows filenames/folder names.</summary>
    private static string EscapeFilterPath(string path)
    {
        var normalized = path.Replace('\\', '/');
        var sb = new System.Text.StringBuilder(normalized.Length + 8);
        foreach (var c in normalized)
        {
            // '=' must be escaped too: ffmpeg's option parser decides named-vs-positional by
            // looking for an unescaped '=' in a token, so an unescaped '=' inside a path (e.g.
            // "C:\Media\cut=final\logo.png") makes movie=/subtitles= parse everything after it
            // as an unrelated "key=value" option instead of part of the path, and the job fails
            // with a generic "option not found" error.
            if (c is ':' or '\'' or ',' or ';' or '[' or ']' or '\\' or '=') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}
