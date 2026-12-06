using System.Globalization;
using System.Text.Json;

namespace Apriconverter.Core;

public sealed record Hdr10Metadata(string? MasterDisplay, string? MaxCll);

/// <summary>Explicit HDR10-only CPU route; fail closed before publishing an SDR/8-bit result.</summary>
public static class Hdr10Policy
{
    public static Hdr10Metadata Parse(JsonElement video)
    {
        string? master = null, cll = null;
        if (video.TryGetProperty("side_data_list", out var list) && list.ValueKind == JsonValueKind.Array) foreach (var data in list.EnumerateArray()) {
            if (!data.TryGetProperty("side_data_type", out var typeProp)) continue;
            var type = typeProp.GetString();
            bool TryScaled(string key, int scale, out string formatted) {
                formatted = "";
                if (!data.TryGetProperty(key, out var rawProp) || rawProp.GetString() is not { } raw) return false;
                var parts = raw.Split('/');
                if (parts.Length != 2
                    || !decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var num)
                    || !decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var den)
                    || den == 0) return false;
                formatted = decimal.Round(num / den * scale).ToString("0", CultureInfo.InvariantCulture);
                return true;
            }
            if (type == "Mastering display metadata"
                && TryScaled("green_x", 50000, out var gx) && TryScaled("green_y", 50000, out var gy)
                && TryScaled("blue_x", 50000, out var bx) && TryScaled("blue_y", 50000, out var by)
                && TryScaled("red_x", 50000, out var rx) && TryScaled("red_y", 50000, out var ry)
                && TryScaled("white_point_x", 50000, out var wx) && TryScaled("white_point_y", 50000, out var wy)
                && TryScaled("max_luminance", 10000, out var lmax) && TryScaled("min_luminance", 10000, out var lmin))
                master = $"G({gx},{gy})B({bx},{by})R({rx},{ry})WP({wx},{wy})L({lmax},{lmin})";
            if (type == "Content light level metadata"
                && data.TryGetProperty("max_content", out var maxContentProp) && maxContentProp.TryGetInt32(out var maxContent)
                && data.TryGetProperty("max_average", out var maxAverageProp) && maxAverageProp.TryGetInt32(out var maxAverage))
                cll = maxContent.ToString(CultureInfo.InvariantCulture) + "," + maxAverage.ToString(CultureInfo.InvariantCulture);
        }
        return new(master, cll);
    }
    public static void EnsureInput(MediaInfo media, EncodeOptions options)
    {
        if (!options.PreserveHdr10 || options.StreamCopy || UnifiedMediaEngine.IsAudioFormat(options.Format)) return;
        if (options.ToneMapHdr == true) throw new ArgumentException("Сохранение HDR10 несовместимо с HDR→SDR.");
        if (options.Format is not (2 or 3)) throw new ArgumentException("Сохранение HDR10: выберите MP4 · HEVC или MP4 · AV1. Для MKV используйте remux.");
        if (!media.IsHdr || media.ColorTransfer != "smpte2084" || media.ColorPrimaries != "bt2020" || media.ColorSpace != "bt2020nc"
            || media.ColorRange != "tv" || media.PixelFormat != "yuv420p10le" || media.HasDolbyVision || media.HasDynamicHdr)
            throw new InvalidOperationException("Сохранение поддерживает только HDR10 (PQ/BT.2020, 10-bit 4:2:0, limited). SDR, HLG, Dolby Vision и динамический HDR не поддерживаются; для сохранения исходных метаданных используйте MKV remux.");
    }
    public static void AddColorArguments(ICollection<string> args)
    {
        foreach (var value in new[] { "-pix_fmt", "yuv420p10le", "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-color_range", "tv" }) args.Add(value);
    }
    public static string X265Parameters(Hdr10Metadata? metadata) => ":hdr10=1:repeat-headers=1"
        + (metadata?.MasterDisplay is { } master ? ":master-display=" + master : "")
        + (metadata?.MaxCll is { } cll ? ":max-cll=" + cll : "");
    public static void EnsureOutput(MediaInfo source, EncodeOptions options, MediaInfo result)
    {
        if (!options.PreserveHdr10 || options.StreamCopy || UnifiedMediaEngine.IsAudioFormat(options.Format)) return;
        if (result.VideoCodec != (options.Format == 2 ? "hevc" : "av1") || result.PixelFormat != "yuv420p10le"
            || result.ColorTransfer != source.ColorTransfer || result.ColorPrimaries != source.ColorPrimaries || result.ColorSpace != source.ColorSpace || result.ColorRange != source.ColorRange
            || source.Hdr10?.MasterDisplay is { } master && result.Hdr10?.MasterDisplay != master
            || source.Hdr10?.MaxCll is { } cll && result.Hdr10?.MaxCll != cll)
            throw new InvalidOperationException("Результат не сохранил обязательные характеристики HDR10. Файл не опубликован.");
    }
}
