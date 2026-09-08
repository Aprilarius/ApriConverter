using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed class FFprobeService : IMediaProbe
{
    private readonly IFFmpegLocator _locator;

    public FFprobeService(IFFmpegLocator locator)
    {
        _locator = locator;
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
            return CorruptedMediaFile(filePath);

        return ParseProbeJson(filePath, stdout);
    }

    internal static MediaFile ParseProbeJson(string filePath, string json)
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
                return CorruptedMediaFile(filePath);

            var durationSeconds = double.Parse(format.GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
            // A container reporting a non-finite or absurdly large duration (malformed/corrupt
            // metadata) would otherwise make TimeSpan.FromSeconds throw OverflowException —
            // outside this method's catch filter — escaping ParseProbeJson entirely instead of
            // degrading to CorruptedMediaFile like every other malformed-probe case.
            if (!double.IsFinite(durationSeconds) || durationSeconds < 0 || durationSeconds > TimeSpan.MaxValue.TotalSeconds)
                return CorruptedMediaFile(filePath);
            var bitrate = format.TryGetProperty("bit_rate", out var br) && long.TryParse(br.GetString(), out var brVal) ? brVal : 0L;
            var fileSize = format.TryGetProperty("size", out var sz) && long.TryParse(sz.GetString(), out var szVal)
                ? szVal
                : SafeFileLength(filePath);

            return new MediaFile
            {
                FilePath = filePath,
                Duration = TimeSpan.FromSeconds(durationSeconds),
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
            return CorruptedMediaFile(filePath);
        }
    }

    private static long SafeFileLength(string filePath) => File.Exists(filePath) ? new FileInfo(filePath).Length : 0;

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
