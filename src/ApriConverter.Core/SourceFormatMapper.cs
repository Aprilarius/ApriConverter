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

    /// <summary>Some containers can't hold arbitrary codec choices — WMV/ASF has no legitimate
    /// representation in this app's VideoCodec/AudioCodec enums (no native WMV3/VC-1/WMA), so
    /// anything we'd emit into it is a foreign codec many players/muxers mishandle. Fall back to
    /// Mp4, which accepts every codec this app can produce.</summary>
    public static ContainerFormat ReconcileContainer(ContainerFormat container) =>
        container == ContainerFormat.Wmv ? ContainerFormat.Mp4 : container;

    /// <summary>Coerces videoCodec/audioCodec to a combination the resolved container can
    /// actually mux. WebM's muxer only accepts VP8/VP9/AV1 video and Vorbis/Opus audio — since
    /// this app has no Vorbis/VP8 enum values, WebM output must always be VP9 (or AV1, if that's
    /// what MapVideoCodec already produced) video with Opus audio, regardless of what
    /// MapVideoCodec/MapAudioCodec independently decided. Every other container this app
    /// supports (Mp4/Mkv/Avi/Mov/Flv) accepts H264/H265/VP9/AV1 video and AAC/MP3/Opus audio
    /// without restriction, so no reconciliation is needed there — EXCEPT VP9/AV1 video, which
    /// is downgraded to H264 outside WebM: this app has no hardware-acceleration path for
    /// VP9/AV1 (HardwareAccelSelector only supports H264/H265), and their software encoders
    /// (libvpx-vp9/libaom-av1) are dramatically slower than real-time — a compression job would
    /// appear to hang with no explanation. Inside WebM, VP9/AV1 stays (it's the only way to keep
    /// the container legal); this is a known, accepted trade-off — compressing an already
    /// VP9/AV1-in-WebM source is inherently slow in this app.</summary>
    public static (VideoCodec VideoCodec, AudioCodec AudioCodec) ReconcileForContainer(ContainerFormat container, VideoCodec videoCodec, AudioCodec audioCodec)
    {
        if (container == ContainerFormat.WebM)
        {
            var video = videoCodec is VideoCodec.Vp9 or VideoCodec.Av1 ? videoCodec : VideoCodec.Vp9;
            return (video, AudioCodec.Opus);
        }

        var reconciledVideo = videoCodec is VideoCodec.Vp9 or VideoCodec.Av1 ? VideoCodec.H264 : videoCodec;
        return (reconciledVideo, audioCodec);
    }
}
