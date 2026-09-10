using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.YtDlp;

public sealed class YtDlpService : ApriConverter.Core.Abstractions.IYtDlpService
{
    private readonly IYtDlpLocator _locator;
    private readonly string _ffmpegDirectory;
    private readonly YtDlpProgressParser _progressParser = new();
    private readonly ILogger<YtDlpService> _logger;

    /// <summary>ffmpegDirectory is passed straight to yt-dlp's own --ffmpeg-location so it uses
    /// this app's bundled ffmpeg (already required for conversion/compression) for merging
    /// separate video+audio streams and for --extract-audio, instead of requiring a second,
    /// separate system-wide ffmpeg install.</summary>
    public YtDlpService(IYtDlpLocator locator, string ffmpegDirectory, ILogger<YtDlpService>? logger = null)
    {
        _locator = locator;
        _ffmpegDirectory = ffmpegDirectory;
        _logger = logger ?? NullLogger<YtDlpService>.Instance;
    }

    /// <summary>Ceiling on the metadata lookup. DownloadQueueViewModel.AddUrlAsync calls this with
    /// no token and gives the user no way to cancel it — the "Add" button is simply disabled while
    /// IsFetchingInfo is true (see MainWindow.xaml). Without this, a stalled network read (a dead
    /// host, a captive portal, yt-dlp itself hanging on a slow extractor) would leave that spinner
    /// running forever with no recovery short of restarting the app — the same class of bug as
    /// Video2xService.IsUpscaleAvailableAsync's own missing timeout.</summary>
    private static readonly TimeSpan FetchInfoTimeout = TimeSpan.FromSeconds(60);

    public async Task<VideoInfo> FetchInfoAsync(string url, CancellationToken cancellationToken = default)
    {
        var ytDlpPath = _locator.Locate() ?? throw new YtDlpNotFoundException();

        var psi = new ProcessStartInfo(ytDlpPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // "--" marks the end of options for yt-dlp's argument parser — without it, a URL that
        // happens to start with "-" (a user pasting attacker-supplied text, e.g. from a malicious
        // page's "copy link" button) is parsed as an option/flag instead of the URL, which is a
        // real argument-injection surface (confirmed empirically: the same string is silently
        // swallowed as an unrecognized option without "--", and correctly rejected as "not a
        // valid URL" with it).
        foreach (var arg in new[] { "--dump-single-json", "--no-warnings", "--skip-download", "--flat-playlist", "--", url })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start yt-dlp");

        using var timeoutCts = new CancellationTokenSource(FetchInfoTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        var linkedToken = linkedCts.Token;

        await using var registration = linkedToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedToken);
            var stderrTask = process.StandardError.ReadToEndAsync(linkedToken);
            await Task.WhenAll(stdoutTask, stderrTask);
            await process.WaitForExitAsync(linkedToken);

            if (process.ExitCode != 0)
                throw new YtDlpDownloadException(stderrTask.Result);

            return ParseVideoInfoJson(stdoutTask.Result);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new YtDlpDownloadException($"Timed out after {FetchInfoTimeout.TotalSeconds:0}s waiting for yt-dlp to fetch video info");
        }
    }

    internal static VideoInfo ParseVideoInfoJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var isPlaylist = root.TryGetProperty("_type", out var typeEl) && typeEl.GetString() == "playlist";
        if (isPlaylist)
        {
            var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "Playlist" : "Playlist";
            var entries = new List<PlaylistEntry>();
            if (root.TryGetProperty("entries", out var entriesEl))
            {
                foreach (var entry in entriesEl.EnumerateArray())
                {
                    var entryTitle = entry.TryGetProperty("title", out var et) ? et.GetString() ?? "Video" : "Video";
                    // Flat-playlist entries carry either a full "url" or just an "id" depending
                    // on the extractor/yt-dlp version — id is the more reliable of the two.
                    string? entryUrl = null;
                    if (entry.TryGetProperty("id", out var idEl) && idEl.GetString() is string id)
                        entryUrl = $"https://www.youtube.com/watch?v={id}";
                    else if (entry.TryGetProperty("url", out var urlEl))
                        entryUrl = urlEl.GetString();
                    if (entryUrl is not null)
                        entries.Add(new PlaylistEntry(entryUrl, entryTitle, ExtractDuration(entry), ExtractThumbnailUrl(entry)));
                }
            }
            return new VideoInfo(title, TimeSpan.Zero, null, IsPlaylist: true, entries);
        }

        var videoTitle = root.TryGetProperty("title", out var vt) ? vt.GetString() ?? "Video" : "Video";
        var duration = ExtractDuration(root) ?? TimeSpan.Zero;
        var thumbnail = ExtractThumbnailUrl(root);

        return new VideoInfo(videoTitle, duration, thumbnail, IsPlaylist: false, Array.Empty<PlaylistEntry>());
    }

    private static TimeSpan? ExtractDuration(JsonElement element) =>
        element.TryGetProperty("duration", out var d) && d.TryGetDouble(out var durationSeconds) && double.IsFinite(durationSeconds) && durationSeconds >= 0
            ? TimeSpan.FromSeconds(durationSeconds)
            : null;

    /// <summary>Prefers the singular "thumbnail" field (what a single-video --dump-single-json
    /// reliably returns), falling back to the last entry of the "thumbnails" array — yt-dlp lists
    /// those smallest-to-largest, so the last one is the highest-resolution option available.</summary>
    private static string? ExtractThumbnailUrl(JsonElement element)
    {
        if (element.TryGetProperty("thumbnail", out var th) && th.GetString() is string url)
            return url;

        if (element.TryGetProperty("thumbnails", out var thumbsEl) && thumbsEl.ValueKind == JsonValueKind.Array)
        {
            string? last = null;
            foreach (var thumb in thumbsEl.EnumerateArray())
            {
                if (thumb.TryGetProperty("url", out var thumbUrlEl) && thumbUrlEl.GetString() is string thumbUrl)
                    last = thumbUrl;
            }
            return last;
        }

        return null;
    }

    public async Task DownloadAsync(DownloadJob job, IProgress<DownloadProgress> progress, CancellationToken cancellationToken = default)
    {
        var ytDlpPath = _locator.Locate() ?? throw new YtDlpNotFoundException();

        var psi = new ProcessStartInfo(ytDlpPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildArguments(job))
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start yt-dlp");

        await using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        var stderrLines = new List<string>();
        var stderrTask = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync(cancellationToken)) != null)
                stderrLines.Add(line);
        }, cancellationToken);

        // yt-dlp writes its "[download]  NN.N% of ..." progress to STDOUT, not stderr (confirmed
        // against a real run — the opposite of ffmpeg, which writes its own stats to stderr).
        // Both streams still need draining concurrently regardless of which carries progress, for
        // the same reason FFprobeService/FFmpegProcessRunner do: a full pipe buffer on the
        // undrained stream would otherwise block yt-dlp and hang this call forever.
        string? stdoutLine;
        while ((stdoutLine = await process.StandardOutput.ReadLineAsync(cancellationToken)) != null)
        {
            var parsed = _progressParser.TryParse(stdoutLine);
            if (parsed is not null)
                progress.Report(parsed);
        }

        await stderrTask;
        await process.WaitForExitAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            var errorText = string.Join('\n', stderrLines.TakeLast(20));
            _logger.LogError("yt-dlp failed with exit code {ExitCode} for {Url}: {Error}", process.ExitCode, job.Url, errorText);
            throw new YtDlpDownloadException(errorText);
        }
    }

    internal IEnumerable<string> BuildArguments(DownloadJob job)
    {
        yield return "--newline";
        yield return "--no-warnings";
        yield return "--no-playlist"; // each playlist entry is already its own DownloadJob
        yield return "--ffmpeg-location";
        yield return _ffmpegDirectory;

        if (job.Format == DownloadFormat.AudioOnly)
        {
            yield return "-x";
            yield return "--audio-format";
            yield return "mp3";
            yield return "--audio-quality";
            yield return "0"; // best VBR
        }
        else
        {
            yield return "-f";
            yield return BuildVideoFormatSelector(job.Quality);
            yield return "--merge-output-format";
            yield return "mp4";
            // Same root cause, same fix, as the -movflags +faststart added to
            // FFmpegArgumentBuilder for Convert/Compress and to Video2xService for Upscale:
            // yt-dlp's Merger postprocessor (runs whenever "bestvideo+bestaudio" resolves to two
            // separate streams, the common case above the lowest quality tiers) shells to ffmpeg
            // with "-c copy" and no faststart flag, so the moov atom lands at the end of the
            // merged file — a downloaded video would play but be unseekable/stuck at 0:00 in
            // players that don't fully random-access before reporting duration (found in code
            // review: the same fix Convert/Compress/Upscale already got, missed for Download).
            // "_o" targets the OUTPUT side of the Merger's own ffmpeg invocation specifically —
            // confirmed against the real binary.
            yield return "--postprocessor-args";
            yield return "Merger+ffmpeg_o:-movflags +faststart";
        }

        yield return "-o";
        yield return job.OutputFilePath;
        // "--" ends option parsing before the URL — see the matching comment in FetchInfoAsync;
        // job.Url ultimately comes from the same untrusted URL-input textbox.
        yield return "--";
        yield return job.Url;
    }

    private static string BuildVideoFormatSelector(VideoQuality quality)
    {
        if (quality == VideoQuality.Best)
            return "bestvideo+bestaudio/best";

        var maxHeight = quality switch
        {
            VideoQuality.P2160 => 2160,
            VideoQuality.P1440 => 1440,
            VideoQuality.P1080 => 1080,
            VideoQuality.P720 => 720,
            VideoQuality.P360 => 360,
            _ => 480 // VideoQuality.P480 and any future default
        };
        return $"bestvideo[height<={maxHeight}]+bestaudio/best[height<={maxHeight}]";
    }
}
