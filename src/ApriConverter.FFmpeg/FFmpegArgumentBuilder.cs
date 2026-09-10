using System.Globalization;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public static class FFmpegArgumentBuilder
{
    public static IReadOnlyList<string> Build(string inputFilePath, EncodingSettings encoding, string outputFilePath, EditSettings? edit = null, int sourceWidth = 0, int sourceHeight = 0)
    {
        var args = new List<string> { "-y" };

        var singleSegment = edit?.TrimSegments.Count == 1 ? edit.TrimSegments[0] : null;
        // A single-segment trim is argument-level (-ss/-t, no -vf), so it slips past the
        // finalVideoFilter-based Copy guard below. Verified empirically against real ffmpeg:
        // -ss before -i combined with -c:v copy can seek to a non-keyframe position, producing
        // an output whose leading frames reference a keyframe that was never copied into the
        // file — corrupted/undecodable until the next real keyframe. Multi-segment trims are
        // already safe here (they always go through the select filter, which the guard below
        // already blocks for Copy).
        if (singleSegment is not null && encoding.VideoCodec == VideoCodec.Copy)
            throw new InvalidOperationException("Нельзя обрезать видео при копировании видеопотока без перекодирования — точная обрезка требует перекодирования, иначе результат может начинаться не с ключевого кадра и быть повреждён. Выберите другой видеокодек.");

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
        // NOTE: "does the graph have explicit pad labels" is independently re-derived here from
        // the same rule FFmpegFilterGraphBuilder.Build uses internally (Watermark is not null is
        // currently the ONLY operation that introduces explicit labels). If a future operation
        // ever introduces a second label-requiring filter (another movie=-style source), this
        // condition and the one inside FFmpegFilterGraphBuilder.Build must be updated together —
        // flagged during Phase 4's final review as a documented duplication, not changed to a
        // shared return type, since that would require rewriting FFmpegFilterGraphBuilderTests'
        // string-based assertions across two tasks' worth of existing tests for a currently
        // zero-risk invariant.
        var finalVideoFilter = CombineWithOutputScale(editFilterChain, encoding.Width, encoding.Height, edit?.Watermark is not null);
        if (finalVideoFilter is not null && encoding.VideoCodec == VideoCodec.Copy)
            throw new InvalidOperationException("Нельзя применить видеофильтры (обрезка, кадрирование, водяной знак, фильтры, скорость) при копировании видеопотока без перекодирования — выберите другой видеокодек.");
        if (finalVideoFilter is not null)
        {
            args.Add("-vf");
            args.Add(finalVideoFilter);
        }

        var audioFilterChain = FFmpegFilterGraphBuilder.BuildAudio(edit, includeSegmentSelect: !hasReplacementAudio);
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

        // Without this, the moov atom (the index carrying duration and every seek point) is
        // written at the END of an MP4/MOV file, after all the frame data — the normal muxer
        // behavior, since it can't know the final atom offsets until encoding finishes. Any
        // player or preview control that doesn't fully random-access the file before reporting
        // duration (this was reported against a real converted file: playable, but stuck at
        // 0:00 and unseekable) reads only what's been written so far and never finds it. Moving
        // the index to the front of the file (a cheap remux pass, no re-encoding) fixes this for
        // every player. MKV/WebM/AVI/FLV/WMV muxers don't recognize -movflags at all — video2x's
        // and yt-dlp's own writers already default to sane behavior for those, so this is scoped
        // to exactly the two container families that actually have the problem.
        if (encoding.Container is ContainerFormat.Mp4 or ContainerFormat.Mov)
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        args.Add(outputFilePath);
        return args;
    }

    private static string? CombineWithOutputScale(string? editFilterChain, int? outputWidth, int? outputHeight, bool hasExplicitLabels)
    {
        if (outputWidth is not int w || outputHeight is not int h)
            return editFilterChain;

        var scale = FormattableString.Invariant($"scale={w}:{h}");
        if (editFilterChain is null)
            return scale;

        if (hasExplicitLabels)
        {
            // Explicit-label graph (watermark path) — retarget the final label to [prescale]
            // and append the output-resolution scale as the graph's new terminal step.
            var withoutFinalLabel = editFilterChain.Replace("[out]", "[prescale]");
            return $"{withoutFinalLabel};[prescale]{scale}[out]";
        }

        return $"{editFilterChain},{scale}";
    }

    private static string MapVideoCodec(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => "libx264",
        VideoCodec.H265 => "libx265",
        VideoCodec.Vp9 => "libvpx-vp9",
        VideoCodec.Av1 => "libaom-av1",
        VideoCodec.Copy => "copy",
        _ => throw new ArgumentOutOfRangeException(nameof(codec))
    };

    private static string MapAudioCodec(AudioCodec codec) => codec switch
    {
        AudioCodec.Aac => "aac",
        AudioCodec.Mp3 => "libmp3lame",
        AudioCodec.Opus => "libopus",
        AudioCodec.Copy => "copy",
        _ => throw new ArgumentOutOfRangeException(nameof(codec))
    };
}
