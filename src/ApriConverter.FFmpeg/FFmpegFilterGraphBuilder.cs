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
