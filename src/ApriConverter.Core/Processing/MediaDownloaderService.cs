using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Apriconverter.Core.Processing;

public sealed record DownloadMediaInfo(
    string Title,
    string Author,
    TimeSpan Duration,
    string Id,
    string Extractor);

public sealed record DownloadProgress(
    double Percent,
    string Speed,
    string Eta,
    string Stage);

public sealed record DownloadResult(string OutputPath);

[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001",
    Justification = "The process-wide cancellation source shares the application lifetime.")]
public sealed class MediaDownloaderService(ProcessingContext context)
{
    private readonly ConcurrentDictionary<int, Process> activeProcesses = new();
    private readonly CancellationTokenSource shutdownCancellation = new();
    private readonly object completedFileLock = new();

    public string OutputFolder { get; } = context.DownloadDirectory;

    public bool IsAvailable => File.Exists(YtDlpPath) && File.Exists(DenoPath) && File.Exists(FfmpegPath);
    public bool HasActiveJobs => !activeProcesses.IsEmpty;

    public async Task<DownloadMediaInfo> AnalyzeAsync(string url, CancellationToken cancellationToken)
    {
        using var serviceCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            shutdownCancellation.Token);
        cancellationToken = serviceCancellation.Token;
        ValidateUrl(url);
        EnsureTools();

        var startInfo = CreateStartInfo();
        AddCommonArguments(startInfo);
        startInfo.ArgumentList.Add("--dump-single-json");
        startInfo.ArgumentList.Add("--skip-download");
        startInfo.ArgumentList.Add(url);

        var result = await RunForResultAsync(startInfo, cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(BuildDownloaderError(result.StandardError));
        }

        using var document = JsonDocument.Parse(result.StandardOutput);
        var root = document.RootElement;
        var title = GetString(root, "title", "Untitled media");
        var author = GetString(root, "uploader", GetString(root, "channel", "Unknown creator"));
        var id = GetString(root, "id", string.Empty);
        var extractor = GetString(root, "extractor_key", GetString(root, "extractor", "Web"));
        var durationSeconds = root.TryGetProperty("duration", out var durationValue)
                              && durationValue.ValueKind == JsonValueKind.Number
                              && durationValue.TryGetDouble(out var duration)
                              && double.IsFinite(duration) && duration >= 0 && duration < TimeSpan.MaxValue.TotalSeconds
            ? duration
            : 0;
        return new DownloadMediaInfo(
            title,
            author,
            TimeSpan.FromSeconds(Math.Max(0, durationSeconds)),
            id,
            extractor);
    }

    public async Task<DownloadResult> DownloadAsync(
        string url,
        string quality,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken,
        bool downloadSubtitles = false)
    {
        ArgumentNullException.ThrowIfNull(quality);
        using var serviceCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            shutdownCancellation.Token);
        cancellationToken = serviceCancellation.Token;
        ValidateUrl(url);
        EnsureTools();
        Directory.CreateDirectory(OutputFolder);
        // Do not delete another application instances unfinished downloads.
        var jobFolder = Path.Combine(
            OutputFolder,
            $".nexa-download-{Guid.NewGuid():N}");
        Directory.CreateDirectory(jobFolder);

        var startInfo = CreateStartInfo();
        AddCommonArguments(startInfo);
        startInfo.ArgumentList.Add("--newline");
        startInfo.ArgumentList.Add("--progress");
        startInfo.ArgumentList.Add("--progress-template");
        startInfo.ArgumentList.Add(
            "download:NEXA_PROGRESS|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s");
        startInfo.ArgumentList.Add("--print");
        startInfo.ArgumentList.Add("after_move:NEXA_FILE|%(filepath)s");
        startInfo.ArgumentList.Add("--paths");
        startInfo.ArgumentList.Add(jobFolder);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add("%(title).160B [%(id)s].%(ext)s");
        AddFormatArguments(startInfo, quality);
        if (downloadSubtitles && !quality.StartsWith("Audio", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add("--write-subs");
            startInfo.ArgumentList.Add("--write-auto-subs");
            startInfo.ArgumentList.Add("--sub-langs");
            startInfo.ArgumentList.Add("ru,en");
            startInfo.ArgumentList.Add("--convert-subs");
            startInfo.ArgumentList.Add("srt");
        }
        startInfo.ArgumentList.Add(url);

        using var process = new Process { StartInfo = startInfo };
        var started = false;
        try
        {
            StartTracked(process);
            started = true;
            using var registration = cancellationToken.Register(() => TryKill(process));
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            string? outputPath = null;

            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.StartsWith("NEXA_PROGRESS|", StringComparison.Ordinal))
                {
                    var fields = line.Split('|');
                    if (fields.Length >= 4)
                    {
                        progress?.Report(new DownloadProgress(
                            ParsePercent(fields[1]),
                            NormalizeMetric(fields[2]),
                            NormalizeMetric(fields[3]),
                            "Downloading"));
                    }
                }
                else if (line.StartsWith("NEXA_FILE|", StringComparison.Ordinal))
                {
                    outputPath = line["NEXA_FILE|".Length..].Trim();
                    progress?.Report(new DownloadProgress(99.5, "—", "0:00", "Finalizing"));
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            var standardError = await errorTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(BuildDownloaderError(standardError));
            }

            if (string.IsNullOrWhiteSpace(outputPath)
                || !IsPathWithinFolder(outputPath, jobFolder)
                || !File.Exists(outputPath))
            {
                outputPath = Directory.EnumerateFiles(jobFolder)
                    .Where(path => !IsTemporaryDownloadFile(path) && !IsSubtitleDownloadFile(path))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            if (string.IsNullOrWhiteSpace(outputPath)
                || !IsPathWithinFolder(outputPath, jobFolder)
                || !File.Exists(outputPath))
            {
                throw new InvalidOperationException("The download finished but the output file could not be located.");
            }

            // Validate while the file still belongs to this job, before it receives a final name.
            var engine = new MediaEngine(context.ToolsDirectory);
            var downloaded = await engine.ProbeAsync(outputPath, cancellationToken);
            if (Path.GetExtension(outputPath).ToLowerInvariant() is ".mp4" or ".mov")
                await engine.ValidateMp4Async(outputPath, downloaded.Duration, cancellationToken, Math.Max(0, downloaded.VideoStart), requireH264: false);
            cancellationToken.ThrowIfCancellationRequested();
            var stagedSource = outputPath;
            outputPath = MoveCompletedDownload(outputPath);
            MoveCompletedSubtitles(jobFolder, stagedSource, outputPath);
            TryDeleteJobFolder(jobFolder);
            progress?.Report(new DownloadProgress(100, "—", "0:00", "Completed"));
            return new DownloadResult(outputPath);
        }
        catch
        {
            if (started) {
                TryKill(process);
                await process.WaitForExitAsync(CancellationToken.None);
            }
            throw;
        }
        finally
        {
            if (started) activeProcesses.TryRemove(process.Id, out _);
            TryDeleteJobFolder(jobFolder);
        }
    }

    private static void AddFormatArguments(ProcessStartInfo startInfo, string quality)
    {
        if (quality.Equals("Audio · MP3", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add("--extract-audio");
            startInfo.ArgumentList.Add("--audio-format");
            startInfo.ArgumentList.Add("mp3");
            startInfo.ArgumentList.Add("--audio-quality");
            startInfo.ArgumentList.Add("0");
            startInfo.ArgumentList.Add("--embed-thumbnail");
            startInfo.ArgumentList.Add("--add-metadata");
            return;
        }
        if (quality.Equals("Audio · FLAC", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add("--extract-audio");
            startInfo.ArgumentList.Add("--audio-format");
            startInfo.ArgumentList.Add("flac");
            startInfo.ArgumentList.Add("--embed-thumbnail");
            startInfo.ArgumentList.Add("--add-metadata");
            return;
        }

        startInfo.ArgumentList.Add("--format");
        startInfo.ArgumentList.Add(quality switch
        {
            "1080p" => "bv*[height<=1080]+ba/b[height<=1080]",
            "720p" => "bv*[height<=720]+ba/b[height<=720]",
            "480p" => "bv*[height<=480]+ba/b[height<=480]",
            _ => "bv*+ba/b"
        });
        startInfo.ArgumentList.Add("--merge-output-format");
        startInfo.ArgumentList.Add("mp4");
        startInfo.ArgumentList.Add("--postprocessor-args");
        startInfo.ArgumentList.Add("Merger+ffmpeg_o:-movflags +faststart");
    }

    private void AddCommonArguments(ProcessStartInfo startInfo)
    {
        startInfo.ArgumentList.Add("--ignore-config");
        startInfo.ArgumentList.Add("--no-playlist");
        startInfo.ArgumentList.Add("--no-colors");
        startInfo.ArgumentList.Add("--windows-filenames");
        startInfo.ArgumentList.Add("--ffmpeg-location");
        startInfo.ArgumentList.Add(Path.GetDirectoryName(FfmpegPath)!);
        startInfo.ArgumentList.Add("--js-runtimes");
        startInfo.ArgumentList.Add($"deno:{DenoPath}");
    }

    private ProcessStartInfo CreateStartInfo() =>
        new()
        {
            FileName = YtDlpPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

    public void CancelAll()
    {
        shutdownCancellation.Cancel();
        foreach (var process in activeProcesses.Values)
        {
            TryKill(process);
        }
    }

    private async Task<ProcessResult> RunForResultAsync(
        ProcessStartInfo startInfo,
        CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = startInfo };
        var started = false;
        try
        {
            StartTracked(process);
            started = true;
            using var registration = cancellationToken.Register(() => TryKill(process));
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return new ProcessResult(process.ExitCode, await outputTask, await errorTask);
        }
        catch
        {
            if (started)
            {
                TryKill(process);
                await process.WaitForExitAsync(CancellationToken.None);
            }
            throw;
        }
        finally
        {
            if (started) activeProcesses.TryRemove(process.Id, out _);
        }
    }

    private static void ValidateUrl(string url)
    {
        if (!IsSupportedUrl(url))
        {
            throw new ArgumentException(
                "Enter a valid HTTP or HTTPS media URL without embedded credentials.");
        }
    }

    public static bool IsSupportedUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.Length <= 8192
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrWhiteSpace(uri.Host)
        && string.IsNullOrEmpty(uri.UserInfo);

    private void EnsureTools()
    {
        if (!File.Exists(YtDlpPath) || !File.Exists(DenoPath) || !File.Exists(FfmpegPath))
        {
            throw new FileNotFoundException(
                "Downloader components are missing. Reinstall ApriConverter with the downloader, Deno, and FFmpeg folders.");
        }
    }

    private static string GetString(JsonElement root, string property, string fallback) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private static double ParsePercent(string value)
    {
        var normalized = value.Trim().TrimEnd('%');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
            ? Math.Clamp(percent, 0, 100)
            : 0;
    }

    private static string NormalizeMetric(string value)
    {
        var normalized = value.Trim();
        return string.IsNullOrWhiteSpace(normalized) || normalized.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            ? "—"
            : normalized;
    }

    private static string BuildDownloaderError(string standardError)
    {
        var detail = string.IsNullOrWhiteSpace(standardError)
            ? "The media provider did not return download information."
            : standardError.Trim();
        if (detail.Length > 1800)
        {
            detail = detail[^1800..];
        }

        if (detail.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("cookies", StringComparison.OrdinalIgnoreCase))
        {
            return "YouTube requires account verification for this video. Private, age-restricted, or protected media may require browser cookies and is not downloaded automatically.";
        }

        return detail;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
        catch (NotSupportedException)
        {
            // Cancellation is best-effort.
        }
    }

    private void StartTracked(Process process)
    {
        process.Start();
        activeProcesses[process.Id] = process;
    }

    private static bool IsSubtitleDownloadFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".srt" or ".vtt" or ".ass";

    private void MoveCompletedSubtitles(string jobFolder, string stagedMediaPath, string finalMediaPath)
    {
        try
        {
            var stagedStem = Path.GetFileNameWithoutExtension(stagedMediaPath);
            var finalStem = Path.GetFileNameWithoutExtension(finalMediaPath);
            foreach (var subPath in Directory.EnumerateFiles(jobFolder).Where(IsSubtitleDownloadFile))
            {
                var fileName = Path.GetFileName(subPath);
                var targetName = fileName.StartsWith(stagedStem, StringComparison.OrdinalIgnoreCase)
                    ? finalStem + fileName[stagedStem.Length..]
                    : fileName;
                var destination = Path.Combine(OutputFolder, targetName);
                for (var n = 2; File.Exists(destination); n++)
                {
                    destination = Path.Combine(OutputFolder, $"{Path.GetFileNameWithoutExtension(targetName)} ({n}){Path.GetExtension(targetName)}");
                }
                File.Move(subPath, destination, false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private string MoveCompletedDownload(string stagedPath)
    {
        lock (completedFileLock)
        {
            var fileName = Path.GetFileName(stagedPath);
            var baseName = Path.GetFileNameWithoutExtension(fileName);
            var extension = Path.GetExtension(fileName);
            var destination = Path.Combine(OutputFolder, fileName);
            for (var suffix = 2;
                 File.Exists(destination) || Directory.Exists(destination);
                 suffix++)
            {
                destination = Path.Combine(OutputFolder, $"{baseName} ({suffix}){extension}");
            }

            File.Move(stagedPath, destination);
            return destination;
        }
    }

    private static bool IsPathWithinFolder(string path, string folder)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var fullFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
                             + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static void TryDeleteJobFolder(string jobFolder)
    {
        try
        {
            var folderName = Path.GetFileName(jobFolder);
            if ((!folderName.StartsWith(".nexa-download-", StringComparison.Ordinal)
                 && !folderName.StartsWith(".apri-download-", StringComparison.Ordinal))
                || !IsPathWithinFolder(jobFolder, Path.GetDirectoryName(jobFolder)!))
            {
                return;
            }

            if (Directory.Exists(jobFolder))
            {
                Directory.Delete(jobFolder, recursive: true);
            }
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or NotSupportedException)
        {
            // Cleanup is isolated to this download job and can be retried later.
        }
    }

    private static bool IsTemporaryDownloadFile(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".part", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".ytdl", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    private string YtDlpPath =>
        Path.Combine(context.ToolsDirectory, "yt-dlp.exe");
    private string DenoPath =>
        Path.Combine(context.ToolsDirectory, "deno.exe");
    private string FfmpegPath =>
        Path.Combine(context.ToolsDirectory, "ffmpeg.exe");

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
