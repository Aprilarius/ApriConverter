using System.Collections.ObjectModel;
using System.Globalization;

namespace Apriconverter.Core.Processing;

public sealed partial class ConversionService
{
    private static void AddConversionArguments(
        Collection<string> arguments,
        string inputPath,
        string outputPath,
        ConversionSettings settings,
        int threadCount,
        double durationSeconds,
        long targetBytes,
        HardwareEncoderBackend backend,
        bool useHardwareDecode)
    {
        arguments.Add("-hide_banner");
        arguments.Add("-loglevel");
        arguments.Add("error");
        arguments.Add("-y"); arguments.Add("-nostdin");
        arguments.Add("-threads");
        arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        arguments.Add("-filter_threads");
        arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        AddHardwareDecodeArguments(arguments, backend, useHardwareDecode);
        if (settings.TrimStart > 0) { arguments.Add("-ss"); arguments.Add(settings.TrimStart.ToString(CultureInfo.InvariantCulture)); }
        arguments.Add("-i");
        arguments.Add(inputPath);
        if (settings.TrimDuration is double clip) { arguments.Add("-t"); arguments.Add(clip.ToString(CultureInfo.InvariantCulture)); }
        arguments.Add("-threads"); arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        // Disable global/stream metadata only. An unqualified negative map also removes
        // chapter titles, causing FFmpeg to emit a dangling QuickTime chapter reference.
        arguments.Add("-map_metadata:g"); arguments.Add("-1:g");
        arguments.Add("-map_metadata:s"); arguments.Add("-1:s");
        var isAnimated = settings.OutputFormat.Equals("GIF", StringComparison.OrdinalIgnoreCase)
            || settings.OutputFormat.Equals("WEBP", StringComparison.OrdinalIgnoreCase);
        if (IsVideoOutput(settings.OutputFormat)) { arguments.Add("-map"); arguments.Add("0:V:0"); }
        if (isAnimated)
        {
            arguments.Add("-an");
        }
        else
        {
            EncodeRules.AddAudioMappingArguments(arguments, IsVideoOutput(settings.OutputFormat), settings.AudioTrack, settings.MuteAudio, settings.AudioSelection);
            if (settings.AudioChannels is int channels) { arguments.Add("-ac"); arguments.Add(channels.ToString(CultureInfo.InvariantCulture)); }
        }
        arguments.Add("-sn");

        if (isAnimated)
        {
            var dimensions = EncodeRules.ResolveScaleDimensions(settings.Resolution) ?? "720:720";
            var scale = EncodeRules.BuildScaleFilter(dimensions);
            var fps = settings.FrameRate switch { "60 fps" => "30", "30 fps" => "24", "24 fps" => "20", _ => "15" };
            var baseChain = EncodeRules.BuildVideoFilterChain(settings.SourceColorTransfer, settings.SourceColorPrimaries, settings.SourceColorSpace, settings.SourceColorRange, $"fps={fps},{scale}", settings.ToneMapHdr);
            if (settings.OutputFormat.Equals("GIF", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add("-vf");
                arguments.Add($"{baseChain},split[s0][s1];[s0]palettegen=stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=5");
                arguments.Add("-loop"); arguments.Add("0");
            }
            else
            {
                var q = Math.Clamp(100 - (int)Math.Round((settings.Quality ?? 23) * 1.4), 25, 95);
                arguments.Add("-vf"); arguments.Add(baseChain);
                arguments.Add("-c:v"); arguments.Add("libwebp");
                arguments.Add("-lossless"); arguments.Add("0");
                arguments.Add("-q:v"); arguments.Add(q.ToString(CultureInfo.InvariantCulture));
                arguments.Add("-preset"); arguments.Add("picture");
                arguments.Add("-loop"); arguments.Add("0");
            }
        }
        else if (!IsVideoOutput(settings.OutputFormat))
        {
            arguments.Add("-vn");
            arguments.Add("-c:a");
            switch (settings.OutputFormat.ToUpperInvariant())
            {
                case "AAC":
                    arguments.Add("aac");
                    arguments.Add("-b:a");
                    arguments.Add((settings.AudioBitrateKbps ?? 256).ToString(CultureInfo.InvariantCulture) + "k");
                    break;
                case "WAV":
                    arguments.Add("pcm_s16le");
                    break;
                case "FLAC":
                    arguments.Add("flac");
                    break;
                default:
                    arguments.Add("libmp3lame");
                    arguments.Add("-b:a");
                    arguments.Add((settings.AudioBitrateKbps ?? 192).ToString(CultureInfo.InvariantCulture) + "k");
                    break;
            }
        }
        else
        {
            AddVideoCodecArguments(
                arguments,
                settings,
                threadCount,
                durationSeconds,
                targetBytes,
                backend);
            // AVI does not carry the presentation timestamps needed for reordered H.264 frames.
            // Disable B-frames so the beginning remains decodable/seekable, including short clips.
            if(settings.OutputFormat.Equals("AVI",StringComparison.OrdinalIgnoreCase)) { arguments.Add("-bf"); arguments.Add("0"); }
            AddResolutionArguments(arguments, settings, backend, useHardwareDecode);
            if (settings.PreserveHdr10)
            {
                if (backend == HardwareEncoderBackend.Cpu) Hdr10Policy.AddColorArguments(arguments);
                else {
                    arguments.Add("-pix_fmt"); arguments.Add("p010le");
                    arguments.Add("-color_primaries"); arguments.Add("bt2020");
                    arguments.Add("-color_trc"); arguments.Add("smpte2084");
                    arguments.Add("-colorspace"); arguments.Add("bt2020nc");
                    arguments.Add("-color_range"); arguments.Add("tv");
                }
            }
            if (settings.ToneMapHdr)
            {
                EncodeRules.AddSdrColorMetadataArguments(arguments);
            }
            AddFrameRateArguments(arguments, settings.FrameRate);
            arguments.Add("-c:a");
            arguments.Add(settings.OutputFormat.Equals("AVI", StringComparison.OrdinalIgnoreCase)
                ? "libmp3lame"
                : "aac");
            arguments.Add("-b:a");
            arguments.Add((settings.AudioBitrateKbps ?? 192).ToString(CultureInfo.InvariantCulture) + "k");

            if (settings.OutputFormat.Equals("MP4", StringComparison.OrdinalIgnoreCase)
                || settings.OutputFormat.Equals("MOV", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add("-movflags");
                arguments.Add(ResolveMovFlags(settings));
            }
        }

        var audioOptions = new EncodeOptions(Path.GetTempPath(), Format: settings.OutputFormat.ToUpperInvariant() switch { "MKV" => 4, "MOV" => 5, "AVI" => 6, "AAC" => 8, "WAV" => 9, "FLAC" => 10, "MP3" => 7, _ => 0 }, AudioTrack: settings.AudioTrack, MuteAudio: settings.MuteAudio, AudioSelection: settings.AudioSelection, PrimaryAudioTrack: settings.PrimaryAudioTrack);
        EncodeRules.AddAudioMetadataArguments(arguments, new MediaInfo(inputPath, durationSeconds, 0, 0, 0, "", "", settings.AudioTracks, 0, false) { AudioStreams = settings.AudioMetadata }, audioOptions);
        arguments.Add("-progress");
        arguments.Add("pipe:1");
        arguments.Add("-stats_period");
        arguments.Add("0.5");
        arguments.Add("-nostats");
        arguments.Add(outputPath);
    }

    private static void AddVideoCodecArguments(
        Collection<string> arguments,
        ConversionSettings settings,
        int threadCount,
        double durationSeconds,
        long targetBytes,
        HardwareEncoderBackend backend)
    {
        var targetVideoKbps = ParseBitrate(settings.Bitrate)
                              ?? EncodeRules.CalculateTargetVideoKbps(targetBytes, durationSeconds, settings.AudioTracks, settings.AudioBitrateKbps ?? 192);
        if (settings.Quality is int quality && backend == HardwareEncoderBackend.Cpu)
        {
            var encoder = ResolveEncoderName(backend, settings.Codec);
            arguments.Add("-c:v"); arguments.Add(encoder);
            arguments.Add("-crf"); arguments.Add(Math.Clamp(quality, 0, 51).ToString(CultureInfo.InvariantCulture));
            if (encoder == "libaom-av1") { arguments.Add("-b:v"); arguments.Add("0"); arguments.Add("-cpu-used"); arguments.Add("8"); }
            else { arguments.Add("-preset"); arguments.Add(settings.EncodingPreset switch { "Turbo" => "ultrafast", "Maximum speed" => "veryfast", "Best quality" => "slow", _ => "medium" }); }
            arguments.Add("-pix_fmt"); arguments.Add(settings.PreserveHdr10 ? "yuv420p10le" : "yuv420p");
            if (encoder == "libx265") { arguments.Add("-x265-params"); arguments.Add($"pools={threadCount}:frame-threads=1" + (settings.PreserveHdr10 ? Hdr10Policy.X265Parameters(settings.Hdr10) : "")); }
            if (encoder == "libx265" && settings.OutputFormat is "MP4" or "MOV") { arguments.Add("-tag:v"); arguments.Add("hvc1"); }
            return;
        }
        var resolvedEncoder = ResolveEncoderName(backend, settings.Codec);
        arguments.Add("-c:v");
        arguments.Add(resolvedEncoder);
        var isHevcMp4Mov = resolvedEncoder is "hevc_nvenc" or "hevc_amf" or "hevc_qsv"
            && (settings.OutputFormat.Equals("MP4", StringComparison.OrdinalIgnoreCase)
                || settings.OutputFormat.Equals("MOV", StringComparison.OrdinalIgnoreCase));

        switch (backend)
        {
            case HardwareEncoderBackend.NvidiaNvenc:
                arguments.Add("-preset");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "p7",
                    "Balanced" => "p5",
                    "Turbo" => "p1",
                    _ => "p3"
                });
                if (settings.EncodingPreset == "Turbo")
                {
                    arguments.Add("-rc-lookahead");
                    arguments.Add("0");
                    arguments.Add("-surfaces");
                    arguments.Add("32");
                    arguments.Add("-bf");
                    arguments.Add("0");
                }
                if (settings.Quality is int nvencQuality)
                {
                    arguments.Add("-rc");
                    arguments.Add("vbr");
                    arguments.Add("-cq");
                    arguments.Add(Math.Clamp(nvencQuality, 0, 51).ToString(CultureInfo.InvariantCulture));
                    arguments.Add("-b:v");
                    arguments.Add("0");
                }
                else
                {
                    arguments.Add("-rc");
                    arguments.Add("cbr");
                    arguments.Add("-cbr_padding");
                    arguments.Add("true");
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                }
                if (settings.PreserveHdr10 && resolvedEncoder == "hevc_nvenc") { arguments.Add("-profile:v"); arguments.Add("main10"); }
                if (isHevcMp4Mov) { arguments.Add("-tag:v"); arguments.Add("hvc1"); }
                break;

            case HardwareEncoderBackend.AmdAmf:
                arguments.Add("-usage");
                arguments.Add("transcoding");
                arguments.Add("-quality");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "quality",
                    "Balanced" => "balanced",
                    _ => "speed"
                });
                if (settings.EncodingPreset == "Turbo")
                {
                    arguments.Add("-preencode");
                    arguments.Add("false");
                    arguments.Add("-async_depth");
                    arguments.Add("32");
                    arguments.Add("-high_motion_quality_boost_enable");
                    arguments.Add("false");
                    if (!settings.Codec.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                    {
                        arguments.Add("-vbaq");
                        arguments.Add("false");
                    }
                }
                if (settings.Quality is int amfQuality)
                {
                    var qp = Math.Clamp(amfQuality, 0, 51).ToString(CultureInfo.InvariantCulture);
                    if (resolvedEncoder == "av1_amf")
                    {
                        arguments.Add("-rc");
                        arguments.Add("qvbr");
                        arguments.Add("-qvbr_quality_level");
                        arguments.Add(qp);
                    }
                    else
                    {
                        arguments.Add("-rc");
                        arguments.Add("cqp");
                        arguments.Add("-qp_i");
                        arguments.Add(qp);
                        arguments.Add("-qp_p");
                        arguments.Add(qp);
                    }
                }
                else
                {
                    arguments.Add("-rc");
                    arguments.Add("cbr");
                    arguments.Add("-filler_data");
                    arguments.Add("true");
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                }
                if (settings.PreserveHdr10 && resolvedEncoder == "hevc_amf") { arguments.Add("-profile"); arguments.Add("main10"); }
                if (isHevcMp4Mov) { arguments.Add("-tag:v"); arguments.Add("hvc1"); }
                break;

            case HardwareEncoderBackend.IntelQuickSync:
                arguments.Add("-preset");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "slow",
                    "Balanced" => "medium",
                    _ => "veryfast"
                });
                arguments.Add("-async_depth");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "8",
                    "Balanced" => "12",
                    "Turbo" => "32",
                    _ => "24"
                });
                if (SupportsQuickSyncLookAhead(settings.Codec))
                {
                    // The bundled FFmpeg exposes look_ahead only for h264_qsv.
                    // Passing it to hevc_qsv or av1_qsv rejects the GPU pipeline.
                    arguments.Add("-look_ahead");
                    arguments.Add("false");
                }
                arguments.Add("-extbrc");
                arguments.Add("0");
                arguments.Add("-adaptive_i");
                arguments.Add("0");
                arguments.Add("-adaptive_b");
                arguments.Add("0");
                arguments.Add("-b_strategy");
                arguments.Add("0");
                if (!settings.Codec.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                {
                    arguments.Add("-scenario");
                    arguments.Add("archive");
                }
                if (settings.EncodingPreset == "Turbo")
                {
                    arguments.Add("-bf");
                    arguments.Add("0");
                }
                if (settings.Quality is int qsvQuality)
                {
                    arguments.Add("-global_quality");
                    arguments.Add(Math.Clamp(qsvQuality, 1, 51).ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                }
                if (settings.PreserveHdr10 && resolvedEncoder == "hevc_qsv") { arguments.Add("-profile:v"); arguments.Add("main10"); }
                if (isHevcMp4Mov) { arguments.Add("-tag:v"); arguments.Add("hvc1"); }
                break;

            default:
                arguments.Add("-threads");
                arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
                if (settings.Codec.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                {
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                    arguments.Add("-cpu-used");
                    arguments.Add(settings.EncodingPreset switch
                    {
                        "Best quality" => "2",
                        "Balanced" => "4",
                        "Turbo" => "8",
                        _ => "6"
                    });
                    arguments.Add("-undershoot-pct");
                    arguments.Add("0");
                    arguments.Add("-overshoot-pct");
                    arguments.Add("0");
                }
                else
                {
                    arguments.Add("-preset");
                    arguments.Add(settings.EncodingPreset switch
                    {
                        "Best quality" => "slow",
                        "Balanced" => "medium",
                        "Turbo" => "ultrafast",
                        _ => "veryfast"
                    });
                    var isH264 = !settings.Codec.Contains("H.265", StringComparison.OrdinalIgnoreCase)
                                 && !settings.Codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase);
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                    if (isH264)
                    {
                        // x264 emits filler data in HRD CBR mode, keeping a requested
                        // output-size target much closer even for low-complexity video.
                        arguments.Add("-x264-params");
                        arguments.Add("nal-hrd=cbr:force-cfr=1");
                    }
                    else
                    {
                        arguments.Add("-x265-params");
                        arguments.Add(
                            $"pools={threadCount}:frame-threads=1:strict-cbr=1:vbv-maxrate={targetVideoKbps}:vbv-bufsize={targetVideoKbps * 2}" + (settings.PreserveHdr10 ? Hdr10Policy.X265Parameters(settings.Hdr10) : ""));
                        if (settings.OutputFormat.Equals("MP4", StringComparison.OrdinalIgnoreCase)
                            || settings.OutputFormat.Equals("MOV", StringComparison.OrdinalIgnoreCase))
                        {
                            arguments.Add("-tag:v");
                            arguments.Add("hvc1");
                        }
                    }
                }
                if (!settings.PreserveHdr10)
                {
                    arguments.Add("-pix_fmt");
                    arguments.Add("yuv420p");
                }
                break;
        }
    }

    private static void AddTargetBitrateArguments(
        Collection<string> arguments,
        int videoKbps,
        bool constantRate)
    {
        arguments.Add("-b:v");
        arguments.Add($"{videoKbps}k");
        if (constantRate)
        {
            arguments.Add("-minrate");
            arguments.Add($"{videoKbps}k");
        }
        arguments.Add("-maxrate");
        arguments.Add($"{(constantRate ? videoKbps : Math.Max(videoKbps, (int)Math.Round(videoKbps * 1.08)))}k");
        arguments.Add("-bufsize");
        arguments.Add($"{videoKbps * 2}k");
    }

    internal static string ResolveEncoderName(HardwareEncoderBackend backend, string codec)
    {
        var isHevc = codec.Contains("H.265", StringComparison.OrdinalIgnoreCase)
                     || codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase);
        var isAv1 = codec.Contains("AV1", StringComparison.OrdinalIgnoreCase);
        return backend switch
        {
            HardwareEncoderBackend.NvidiaNvenc when isAv1 => "av1_nvenc",
            HardwareEncoderBackend.NvidiaNvenc when isHevc => "hevc_nvenc",
            HardwareEncoderBackend.NvidiaNvenc => "h264_nvenc",
            HardwareEncoderBackend.AmdAmf when isAv1 => "av1_amf",
            HardwareEncoderBackend.AmdAmf when isHevc => "hevc_amf",
            HardwareEncoderBackend.AmdAmf => "h264_amf",
            HardwareEncoderBackend.IntelQuickSync when isAv1 => "av1_qsv",
            HardwareEncoderBackend.IntelQuickSync when isHevc => "hevc_qsv",
            HardwareEncoderBackend.IntelQuickSync => "h264_qsv",
            HardwareEncoderBackend.Cpu when isAv1 => "libaom-av1",
            HardwareEncoderBackend.Cpu when isHevc => "libx265",
            _ => "libx264"
        };
    }

    internal static bool SupportsQuickSyncLookAhead(string codec) =>
        !codec.Contains("H.265", StringComparison.OrdinalIgnoreCase)
        && !codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase)
        && !codec.Contains("AV1", StringComparison.OrdinalIgnoreCase);

    private static string DescribeEncoder(
        HardwareEncoderBackend backend,
        string codec,
        bool zeroCopy = false)
    {
        var pipeline = zeroCopy ? " · zero-copy" : string.Empty;
        return backend switch
        {
            HardwareEncoderBackend.NvidiaNvenc =>
                $"NVIDIA NVENC ({ResolveEncoderName(backend, codec)}){pipeline}",
            HardwareEncoderBackend.AmdAmf =>
                $"AMD AMF ({ResolveEncoderName(backend, codec)}){pipeline}",
            HardwareEncoderBackend.IntelQuickSync =>
                $"Intel Quick Sync ({ResolveEncoderName(backend, codec)}){pipeline}",
            _ => $"CPU ({ResolveEncoderName(backend, codec)})"
        };
    }

    private static void AddResolutionArguments(
        Collection<string> arguments,
        ConversionSettings settings,
        HardwareEncoderBackend backend,
        bool useHardwareDecode)
    {
        var dimensions = EncodeRules.ResolveScaleDimensions(settings.Resolution);

        if (!useHardwareDecode)
        {
            arguments.Add("-vf");
            var scale = EncodeRules.BuildScaleFilter(dimensions);
            if (settings.PreserveHdr10) scale += ",format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc:range=limited";
            arguments.Add(EncodeRules.BuildVideoFilterChain(
                settings.SourceColorTransfer,
                settings.SourceColorPrimaries,
                settings.SourceColorSpace,
                settings.SourceColorRange,
                scale,
                settings.ToneMapHdr) + (settings.SubtitleRender==null ? "" : ","+SubtitleRenderContext.Filter));
            return;
        }

        if (dimensions is null)
        {
            return;
        }

        arguments.Add("-vf");
        arguments.Add(backend switch
        {
            HardwareEncoderBackend.AmdAmf =>
                $"vpp_amf=w={dimensions.Split(':')[0]}:h={dimensions.Split(':')[1]}:force_original_aspect_ratio=decrease:force_divisible_by=2",
            HardwareEncoderBackend.NvidiaNvenc =>
                $"scale_cuda=w='min(iw,{dimensions.Split(':')[0]})':h='min(ih,{dimensions.Split(':')[1]})':force_original_aspect_ratio=decrease:force_divisible_by=2",
            HardwareEncoderBackend.IntelQuickSync =>
                $"scale_qsv=w={dimensions.Split(':')[0]}:h=-2",
            _ => EncodeRules.BuildScaleFilter(dimensions)
        });
    }

    internal static void AddHardwareDecodeArguments(
        Collection<string> arguments,
        HardwareEncoderBackend backend,
        bool useHardwareDecode)
    {
        if (!useHardwareDecode)
        {
            return;
        }

        switch (backend)
        {
            case HardwareEncoderBackend.AmdAmf:
                arguments.Add("-init_hw_device");
                arguments.Add("d3d11va=amd:,vendor_id=0x1002");
                arguments.Add("-hwaccel");
                arguments.Add("d3d11va");
                arguments.Add("-hwaccel_device");
                arguments.Add("amd");
                arguments.Add("-hwaccel_output_format");
                arguments.Add("d3d11");
                break;
            case HardwareEncoderBackend.NvidiaNvenc:
                arguments.Add("-hwaccel");
                arguments.Add("cuda");
                arguments.Add("-hwaccel_output_format");
                arguments.Add("cuda");
                break;
            case HardwareEncoderBackend.IntelQuickSync:
                arguments.Add("-hwaccel");
                arguments.Add("qsv");
                arguments.Add("-hwaccel_output_format");
                arguments.Add("qsv");
                arguments.Add("-extra_hw_frames");
                arguments.Add("64");
                break;
        }
    }

    private static void AddFrameRateArguments(Collection<string> arguments, string frameRate)
    {
        var fps = frameRate switch
        {
            var value when value.StartsWith("60", StringComparison.Ordinal) => "60",
            var value when value.StartsWith("30", StringComparison.Ordinal) => "30",
            var value when value.StartsWith("24", StringComparison.Ordinal) => "24",
            _ => null
        };

        if (fps is null)
        {
            arguments.Add("-fps_mode");
            arguments.Add("passthrough");
            return;
        }

        arguments.Add("-r");
        arguments.Add(fps);
    }

    private static int? ParseBitrate(string bitrate)
    {
        if (string.IsNullOrWhiteSpace(bitrate)
            || bitrate.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var digits = new string(bitrate.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var kbps)
            ? Math.Clamp(kbps, 150, 200_000)
            : null;
    }
}
