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
        if (video.TryGetProperty("side_data_list", out var list)) foreach (var data in list.EnumerateArray()) {
            var type = data.GetProperty("side_data_type").GetString();
            string Scaled(string key, int scale) {
                var parts = data.GetProperty(key).GetString()!.Split('/');
                var value = decimal.Parse(parts[0], CultureInfo.InvariantCulture) / decimal.Parse(parts[1], CultureInfo.InvariantCulture) * scale;
                return decimal.Round(value).ToString("0", CultureInfo.InvariantCulture);
            }
            if (type == "Mastering display metadata") master = $"G({Scaled("green_x", 50000)},{Scaled("green_y", 50000)})B({Scaled("blue_x", 50000)},{Scaled("blue_y", 50000)})R({Scaled("red_x", 50000)},{Scaled("red_y", 50000)})WP({Scaled("white_point_x", 50000)},{Scaled("white_point_y", 50000)})L({Scaled("max_luminance", 10000)},{Scaled("min_luminance", 10000)})";
            if (type == "Content light level metadata") cll = data.GetProperty("max_content").GetInt32().ToString(CultureInfo.InvariantCulture) + "," + data.GetProperty("max_average").GetInt32().ToString(CultureInfo.InvariantCulture);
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
