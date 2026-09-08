using ApriConverter.Core.Models;

namespace ApriConverter.Core;

/// <summary>Derives output format/codec choices from a SOURCE file — used by the Compression
/// section, which has no format/codec picker of its own (output stays in the same container
/// and video/audio codec family as the input; only bitrate changes).</summary>
public static class SourceFormatMapper
{
    public static ContainerFormat MapContainer(string filePath)
    {
        var extension = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();
        return extension switch
        {
            "MP4" => ContainerFormat.Mp4,
            "MKV" => ContainerFormat.Mkv,
            "AVI" => ContainerFormat.Avi,
            "MOV" => ContainerFormat.Mov,
            "WEBM" => ContainerFormat.WebM,
            "FLV" => ContainerFormat.Flv,
            "WMV" => ContainerFormat.Wmv,
            _ => ContainerFormat.Mp4
        };
    }

    public static VideoCodec MapVideoCodec(string videoCodecName) => videoCodecName.ToUpperInvariant() switch
    {
        "H264" => VideoCodec.H264,
        "HEVC" or "H265" => VideoCodec.H265,
        "VP9" => VideoCodec.Vp9,
        "AV1" => VideoCodec.Av1,
        _ => VideoCodec.H264
    };

    public static AudioCodec MapAudioCodec(string? audioCodecName) => audioCodecName?.ToUpperInvariant() switch
    {
        "AAC" => AudioCodec.Aac,
        "MP3" => AudioCodec.Mp3,
        "OPUS" => AudioCodec.Opus,
        _ => AudioCodec.Aac
    };
}
