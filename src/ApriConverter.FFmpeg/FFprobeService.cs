using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.FFmpeg;

public sealed class FFprobeService : IMediaProbe
{
    private readonly IFFmpegLocator _locator;
    private readonly ILogger<FFprobeService> _logger;

    public FFprobeService(IFFmpegLocator locator, ILogger<FFprobeService>? logger = null)
    {
        _locator = locator;
        _logger = logger ?? NullLogger<FFprobeService>.Instance;
    }

    public async Task<MediaFile> ProbeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();

        var psi = new ProcessStartInfo(paths.FFprobeExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add(filePath);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffprobe");

        await using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already exited between the check and the kill; safe to ignore.
            }
        });

        // Both streams must be drained concurrently, not sequentially — ffprobe can write more
        // than the OS pipe buffer to stderr even under "-v quiet" (fatal errors and some
        // demuxer warnings bypass it), and if nothing is reading stderr while we await stdout,
        // ffprobe blocks on the write and this call hangs forever (no timeout, no cancellation
        // reaches it because it's stuck before WaitForExitAsync). Already handled this way in
        // FFmpegThumbnailService/FFmpegProcessRunner — this was the one place it wasn't.
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        var stdout = stdoutTask.Result;
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            _logger.LogWarning("ffprobe failed for {File} (exit code {ExitCode}); treating as corrupted. stderr: {Stderr}",
                filePath, process.ExitCode, stderrTask.Result);
            return CorruptedMediaFile(filePath);
        }

        return ParseProbeJson(filePath, stdout, _logger);
    }

    internal static MediaFile ParseProbeJson(string filePath, string json) => ParseProbeJson(filePath, json, NullLogger<FFprobeService>.Instance);

    private static MediaFile ParseProbeJson(string filePath, string json, ILogger logger)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var format = root.GetProperty("format");
            var streams = root.GetProperty("streams");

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

            if (videoStream is null)
            {
                logger.LogWarning("No video stream found for {File}; treating as corrupted", filePath);
                return CorruptedMediaFile(filePath);
            }

            var durationSeconds = ResolveDurationSeconds(format, videoStream.Value, filePath, logger);
            if (durationSeconds is null)
            {
                logger.LogWarning("Could not determine duration for {File} from any source (format.duration, " +
                    "stream.duration, duration_ts/time_base, or nb_frames/frame_rate); treating as corrupted. " +
                    "Progress reporting for this file would otherwise be permanently stuck at 0%.", filePath);
                return CorruptedMediaFile(filePath);
            }

            // TryGetPropertyString (not a raw GetString() call) — this file already treats
            // ffprobe's numeric-field type as inconsistent across builds/fields (that's the whole
            // reason duration_ts needed its own JsonValueKind.Number/.String-tolerant TryGetInt64
            // above); bit_rate/size deserve the same tolerance instead of risking an
            // InvalidOperationException from GetString() on a build that emits either as a bare
            // JSON number, which would mark an otherwise perfectly valid file as corrupted.
            var bitrate = TryGetPropertyString(format, "bit_rate") is string brText && long.TryParse(brText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var brVal)
                ? brVal
                : 0L;
            var fileSize = TryGetPropertyString(format, "size") is string szText && long.TryParse(szText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var szVal)
                ? szVal
                : SafeFileLength(filePath);

            return new MediaFile
            {
                FilePath = filePath,
                Duration = TimeSpan.FromSeconds(durationSeconds.Value),
                Width = videoStream.Value.GetProperty("width").GetInt32(),
                Height = videoStream.Value.GetProperty("height").GetInt32(),
                VideoCodecName = videoStream.Value.GetProperty("codec_name").GetString() ?? "unknown",
                AudioCodecName = audioStream?.GetProperty("codec_name").GetString(),
                AudioTrackCount = audioTrackCount,
                BitrateBps = bitrate,
                FileSizeBytes = fileSize,
                IsCorrupted = false
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            logger.LogWarning(ex, "Failed to parse ffprobe output for {File}; treating as corrupted", filePath);
            return CorruptedMediaFile(filePath);
        }
    }

    /// <summary>Tries every source of duration ffprobe can offer, in order of reliability, and
    /// returns the first one that produces a sane (finite, non-negative, representable) value.
    /// Getting this wrong isn't just cosmetic: FFmpegProgressParser treats a zero total duration
    /// as "can't compute a percentage", so a file that falls all the way through to Duration=0
    /// still converts/compresses correctly, but its progress bar and ETA stay stuck at 0% for the
    /// entire run — indistinguishable, from the user's side, from nothing happening at all.
    ///
    /// Container/tooling landscape this chain exists for: fragmented MP4, some WebM, and output
    /// from third-party tools (AI upscalers observed in practice) routinely omit the
    /// container-level "format.duration" field, or even the per-stream "duration" field, despite
    /// the file being perfectly valid and playable.</summary>
    private static double? ResolveDurationSeconds(JsonElement format, JsonElement videoStream, string filePath, ILogger logger)
    {
        if (TryGetFiniteDouble(format, "duration", out var formatDuration))
            return formatDuration;

        if (TryGetFiniteDouble(videoStream, "duration", out var streamDuration))
        {
            logger.LogInformation("{File}: format.duration missing, used the video stream's own duration instead", filePath);
            return streamDuration;
        }

        if (TryGetInt64(videoStream, "duration_ts", out var durationTicks)
            && TryParseRational(TryGetPropertyString(videoStream, "time_base"), out var timeBase)
            && timeBase > 0)
        {
            var computed = durationTicks * timeBase;
            if (double.IsFinite(computed) && computed >= 0)
            {
                logger.LogInformation("{File}: format/stream duration missing, computed from duration_ts * time_base instead", filePath);
                return computed;
            }
        }

        if (TryGetPropertyString(videoStream, "nb_frames") is string frameCountText
            && long.TryParse(frameCountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frameCount)
            && frameCount > 0
            && TryParseRational(TryGetPropertyString(videoStream, "avg_frame_rate") ?? TryGetPropertyString(videoStream, "r_frame_rate"), out var frameRate)
            && frameRate > 0)
        {
            var computed = frameCount / frameRate;
            if (double.IsFinite(computed) && computed >= 0)
            {
                logger.LogInformation("{File}: no duration field at all, estimated from nb_frames / frame_rate instead", filePath);
                return computed;
            }
        }

        return null;
    }

    private static bool TryGetFiniteDouble(JsonElement element, string propertyName, out double value)
    {
        value = 0;
        var text = TryGetPropertyString(element, propertyName);
        if (text is null || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return false;
        // A non-finite or absurdly large duration (malformed/corrupt metadata) would otherwise
        // make TimeSpan.FromSeconds throw OverflowException far from here — validated at the
        // point of parsing instead, for every duration source, not just format.duration.
        if (!double.IsFinite(parsed) || parsed < 0 || parsed > TimeSpan.MaxValue.TotalSeconds)
            return false;
        value = parsed;
        return true;
    }

    /// <summary>Parses ffprobe's "num/den" rational strings (time_base, r_frame_rate,
    /// avg_frame_rate — e.g. "1/30000", "30000/1001") into a plain double. Guards the den=0 case
    /// ffprobe uses for "unknown" (e.g. avg_frame_rate can legitimately be "0/0").</summary>
    private static bool TryParseRational(string? text, out double value)
    {
        value = 0;
        if (text is null) return false;
        var parts = text.Split('/');
        if (parts.Length != 2) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var num)) return false;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var den)) return false;
        if (den == 0) return false;
        value = num / den;
        return double.IsFinite(value);
    }

    private static long SafeFileLength(string filePath) => File.Exists(filePath) ? new FileInfo(filePath).Length : 0;

    /// <summary>Reads a string-valued JSON property if present, without throwing — ffprobe omits
    /// several optional fields (format-level or per-stream) depending on the container.</summary>
    private static string? TryGetPropertyString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Reads an integer JSON property whether ffprobe emitted it as a bare number
    /// (observed for "duration_ts") or, on some builds/fields, as a numeric string — ffprobe's
    /// own JSON writer is not fully consistent about which numeric fields it quotes.</summary>
    private static bool TryGetInt64(JsonElement element, string propertyName, out long value)
    {
        value = 0;
        if (!element.TryGetProperty(propertyName, out var property)) return false;
        return property.ValueKind switch
        {
            JsonValueKind.Number => property.TryGetInt64(out value),
            JsonValueKind.String => long.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
            _ => false
        };
    }

    private static MediaFile CorruptedMediaFile(string filePath) => new()
    {
        FilePath = filePath,
        Duration = TimeSpan.Zero,
        Width = 0,
        Height = 0,
        VideoCodecName = "unknown",
        AudioCodecName = null,
        BitrateBps = 0,
        FileSizeBytes = SafeFileLength(filePath),
        IsCorrupted = true
    };
}
