using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.Video2x;

public sealed class Video2xService : IVideo2xService
{
    private readonly IVideo2xLocator _locator;
    private readonly IMediaProbe? _mediaProbe;
    private readonly IFFmpegLocator? _ffmpegLocator;
    private readonly Video2xProgressParser _progressParser = new();
    private readonly FFmpegProgressParser _ffmpegProgressParser = new();
    private readonly ILogger<Video2xService> _logger;

    /// <summary>mediaProbe/ffmpegLocator are only needed for Target-resolution jobs (see
    /// UpscaleToTargetResolutionAsync) — optional/nullable so every existing caller that only
    /// exercises Multiplier mode (most of this class's own tests included) keeps compiling
    /// unchanged. A Target-resolution job run against an instance missing either throws a clear
    /// Video2xUpscaleException instead of silently building an invalid video2x command.
    ///
    /// ffmpegLocator is an IFFmpegLocator, not a pre-resolved path string — resolved fresh on
    /// every call (see FfmpegExePath below), matching every other ffmpeg-shelling service in this
    /// codebase (FFprobeService, FFmpegProcessRunner, FFmpegThumbnailService, etc.), all of which
    /// re-call Locate() per operation rather than capturing a path once. Capturing a path at
    /// construction time meant a missing-at-startup bundled ffmpeg stayed permanently unusable
    /// even after the user configured a working custom path in Settings, since this service is a
    /// singleton built once at DI-container startup.</summary>
    public Video2xService(IVideo2xLocator locator, IMediaProbe? mediaProbe = null, IFFmpegLocator? ffmpegLocator = null, ILogger<Video2xService>? logger = null)
    {
        _locator = locator;
        _mediaProbe = mediaProbe;
        _ffmpegLocator = ffmpegLocator;
        _logger = logger ?? NullLogger<Video2xService>.Instance;
    }

    private string? FfmpegExePath => _ffmpegLocator?.Locate()?.FFmpegExePath;

    public bool IsBinaryPresent() => _locator.Locate() is not null;

    /// <summary>Belt-and-suspenders ceiling on the "--list-devices" probe. A hung/broken Vulkan
    /// driver is a known real-world ncnn failure mode; without this, the probe (called with
    /// CancellationToken.None from App.xaml.cs's startup detection path) could hang forever,
    /// stranding the UI on "checking GPU support" with an orphaned video2x.exe. 15s is generous —
    /// a healthy probe returns in well under a second — while still bounding the worst case.</summary>
    private static readonly TimeSpan ListDevicesTimeout = TimeSpan.FromSeconds(15);

    public async Task<bool> IsUpscaleAvailableAsync(CancellationToken cancellationToken = default)
    {
        var exePath = _locator.Locate();
        if (exePath is null) return false;

        var psi = new ProcessStartInfo(exePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--list-devices");

        using var process = Process.Start(psi);
        if (process is null) return false;

        using var timeoutCts = new CancellationTokenSource(ListDevicesTimeout);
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

            var stdout = stdoutTask.Result;
            return stdout.Split('\n').Any(line => IsDeviceListLine(line.Trim()));
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The probe itself timed out (not an external cancellation) — treat exactly like
            // "no GPU found" rather than surfacing an exception from a purely diagnostic probe.
            _logger.LogWarning("video2x --list-devices did not complete within {Timeout} — treating as unavailable", ListDevicesTimeout);
            return false;
        }
    }

    /// <summary>Real "--list-devices" output starts each GPU entry with "<index>. <name>", e.g.
    /// "0. AMD Radeon RX 9070" — a full structured parse of the GPU's name/specs isn't needed for
    /// this yes/no availability check (see the design spec for why). Internal (not private) so
    /// Video2xServiceTests can exercise the heuristic directly against fake stdout without
    /// spawning a real process — this project sets InternalsVisibleTo ApriConverter.Tests,
    /// mirroring YtDlpService.BuildArguments's visibility.</summary>
    internal static bool IsDeviceListLine(string line)
    {
        if (line.Length < 2 || !char.IsDigit(line[0])) return false;
        var dotIndex = line.IndexOf('.');
        // Require the digit(s)-then-dot to sit at the very start of the (already-trimmed) line
        // (e.g. "0." or "12."), all leading characters before the dot to be digits, AND the dot
        // to be immediately followed by a space — i.e. "<index>. <name>". That last check is what
        // rejects a bare version string like "6.4.0 changelog notes": its first dot ("6.4.0") is
        // followed by another digit ("4"), not a space, so it doesn't look like "<index>. <name>"
        // the way a real device line ("0. AMD Radeon RX 9070") does. Without it, a version-number
        // line sharing the leading digit-dot shape would false-positive.
        if (dotIndex <= 0 || dotIndex >= line.Length - 1) return false;
        if (line[dotIndex + 1] != ' ') return false;
        for (var i = 0; i < dotIndex; i++)
            if (!char.IsDigit(line[i])) return false;
        return true;
    }

    public Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default) =>
        job.Mode == UpscaleMode.TargetResolution
            ? UpscaleToTargetResolutionAsync(job, progress, cancellationToken)
            : UpscaleWithMultiplierAsync(job, progress, cancellationToken);

    /// <summary>Confirmed against the real binary: video2x's own muxing writes the moov atom (the
    /// index carrying duration and every seek point) at the END of the output file, exactly like
    /// plain ffmpeg without "-movflags +faststart" — a real converted-then-upscaled file was
    /// reported playable but stuck at 0:00 and unseekable. video2x exposes no equivalent flag (see
    /// its own --help output: no --movflags or similar), so the fix runs video2x into a temp file
    /// and finishes with a fast remux (bundled ffmpeg, -c copy, no re-encode) that moves the atom
    /// to the front — the same fix already applied to Convert/Compress's own ffmpeg invocations.</summary>
    private async Task UpscaleWithMultiplierAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken)
    {
        var factor = job.Multiplier == UpscaleMultiplier.X4 ? 4 : 2;
        var tempPath = Path.Combine(Path.GetTempPath(), $"apriconverter-upscale-{job.Id}{Path.GetExtension(job.OutputFilePath)}");
        try
        {
            await RunVideo2xPassAsync(job.SourceFilePath, tempPath, factor, job.SourceFilePath, progress, cancellationToken);
            await FinalizeOutputAsync(tempPath, job.OutputFilePath, cancellationToken);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch (IOException) { /* best-effort — already moved off this path on the success path above */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
    }

    /// <summary>Moves video2x's raw output to its final destination, remuxing through ffmpeg
    /// (-c copy -movflags +faststart, no re-encode) when ffmpeg is available — best-effort: if
    /// this Video2xService instance has no ffmpeg configured, falls back to a plain file move so
    /// Multiplier-mode upscaling (which otherwise needs no ffmpeg at all) still works, just
    /// without the seek-index fix.</summary>
    private async Task FinalizeOutputAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        var ffmpegExePath = FfmpegExePath;
        if (ffmpegExePath is null)
        {
            _logger.LogWarning("No ffmpeg configured — delivering {File} without a faststart remux (it will play, but may be unseekable/stuck at 0:00 in some players)", destinationPath);
            MoveOverwrite(sourcePath, destinationPath);
            return;
        }

        await RemuxWithFaststartAsync(ffmpegExePath, sourcePath, destinationPath, cancellationToken);
    }

    /// <summary>Whether video2x's raw upscaled output already matches, still needs a downscale
    /// to, or can never reach (even at 4x) the requested target height. A pure decision — no
    /// process spawn — precisely so the three-way branch this drives can be unit-tested directly
    /// instead of only through a full end-to-end video2x+ffmpeg run.</summary>
    internal enum ResizeDecision { AlreadyExact, NeedsDownscale, Unreachable }

    internal static ResizeDecision DecideResize(int upscaledHeight, int targetHeight) => upscaledHeight == targetHeight
        ? ResizeDecision.AlreadyExact
        : upscaledHeight > targetHeight
            ? ResizeDecision.NeedsDownscale
            : ResizeDecision.Unreachable;

    /// <summary>RealESRGAN cannot target an arbitrary output size — confirmed against the real
    /// binary: passing "-w"/"-h" (this app's original, never-actually-tested implementation of
    /// Target-resolution mode) fails every single job with "Scaling factor must be set to 2, 3,
    /// or 4 for RealESRGAN." The model architecture only supports fixed integer scale factors, so
    /// the only correct way to honor a user-picked target resolution is: run video2x at whichever
    /// supported factor (2x or 4x — this app only ever offers those two, see UpscaleMultiplier)
    /// reaches or exceeds it, then have ffmpeg (already bundled for every other feature) resize
    /// the AI-upscaled result down to the exact requested HEIGHT.
    ///
    /// Height only, not a forced W:H canvas — the four resolution choices (720p/1080p/1440p/2160p)
    /// name a height, exactly like every video tool's own quality picker (YouTube, HandBrake).
    /// The original implementation forced a 16:9 W AND H pair regardless of the source's own
    /// aspect ratio, so a portrait phone clip (the single most common upscale source) or any 4:3
    /// source came out geometrically squashed into a 16:9 frame. Scaling to "-2:height" instead
    /// keeps the source's own aspect ratio and only forces the height (the "-2" asks ffmpeg to
    /// pick the nearest even width automatically, since yuv420p needs an even width).</summary>
    private async Task UpscaleToTargetResolutionAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken)
    {
        var ffmpegExePath = FfmpegExePath;
        if (_mediaProbe is null || ffmpegExePath is null)
            throw new Video2xUpscaleException("Target-resolution upscaling requires this Video2xService to be configured with both a media prober and ffmpeg.");

        var source = await _mediaProbe.ProbeAsync(job.SourceFilePath, cancellationToken);
        var targetHeight = TargetHeight(job.Resolution);
        var factor = RequiredScalingFactor(source.Height, targetHeight);
        var decision = DecideResize(source.Height * factor, targetHeight);

        var tempPath = Path.Combine(Path.GetTempPath(), $"apriconverter-upscale-{job.Id}{Path.GetExtension(job.OutputFilePath)}");
        try
        {
            // When a resize pass follows, reserve its own slice of the progress range (90-100%)
            // instead of leaving the UI pinned at whatever percentage video2x's own pass last
            // reported through a full libx264 re-encode of an already-upscaled frame — on a large
            // source that re-encode is not instant, and an unmoving progress bar reads as a hang.
            var video2xProgress = decision == ResizeDecision.NeedsDownscale
                ? new Progress<UpscaleProgress>(p => progress.Report(p with { PercentComplete = p.PercentComplete * 0.9 }))
                : progress;

            await RunVideo2xPassAsync(job.SourceFilePath, tempPath, factor, job.SourceFilePath, video2xProgress, cancellationToken);

            switch (decision)
            {
                case ResizeDecision.AlreadyExact:
                    await RemuxWithFaststartAsync(ffmpegExePath, tempPath, job.OutputFilePath, cancellationToken);
                    break;
                case ResizeDecision.NeedsDownscale:
                    // Only ever a downscale from here — never stretching already-AI-upscaled
                    // content back up, which would just blur out the detail RealESRGAN just
                    // added. This re-encode pass already includes +faststart, so no separate
                    // remux is needed afterward.
                    await ResizeExactAsync(ffmpegExePath, tempPath, job.OutputFilePath, targetHeight, source.Duration, progress, cancellationToken);
                    break;
                default:
                    // Even a 4x RealESRGAN pass couldn't reach the requested height from this
                    // source (e.g. targeting 2160p from a 240p clip) — deliver the best
                    // AI-upscaled result available rather than stretching the rest of the way
                    // with a plain scale filter, which would defeat the entire point of using an
                    // AI upscaler.
                    _logger.LogWarning(
                        "Target height {TargetHeight} unreachable from source height {SourceHeight} even at {Factor}x for {File} — delivering the {Factor}x result instead",
                        targetHeight, source.Height, factor, job.SourceFilePath, factor);
                    await RemuxWithFaststartAsync(ffmpegExePath, tempPath, job.OutputFilePath, cancellationToken);
                    break;
            }
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch (IOException) { /* best-effort — already moved off this path on the success paths above */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
    }

    /// <summary>Smallest of this app's two supported RealESRGAN factors (2x/4x — see
    /// UpscaleMultiplier) that reaches or exceeds the target HEIGHT (see
    /// UpscaleToTargetResolutionAsync's remarks for why height-only, not width+height). A source
    /// with an unknown/corrupted probe (height &lt;= 0) gets the best-effort maximum factor
    /// rather than a divide-by-zero.</summary>
    internal static int RequiredScalingFactor(int sourceHeight, int targetHeight)
    {
        if (sourceHeight <= 0) return 4;
        var neededFactor = (double)targetHeight / sourceHeight;
        return neededFactor <= 2.0 ? 2 : 4;
    }

    private static void MoveOverwrite(string sourcePath, string destinationPath)
    {
        if (File.Exists(destinationPath)) File.Delete(destinationPath);
        File.Move(sourcePath, destinationPath);
    }

    /// <summary>Final exact-height pass for Target-resolution mode ("-2:height" keeps the
    /// source's own aspect ratio — see UpscaleToTargetResolutionAsync's remarks), run via the
    /// app's own bundled ffmpeg — mirrors the Kill-on-cancel/dual-stream-drain pattern every other
    /// process runner in this codebase uses, and reports real progress (scaled into the 90-100%
    /// tail of the job) via the same FFmpegProgressParser Convert/Compress already use, instead of
    /// leaving the UI pinned through what can be a multi-minute re-encode of a large upscaled
    /// frame.</summary>
    private async Task ResizeExactAsync(string ffmpegExePath, string inputPath, string outputPath, int targetHeight, TimeSpan totalDuration, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpegExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add(FormattableString.Invariant($"scale=-2:{targetHeight}"));
        psi.ArgumentList.Add("-c:v");
        psi.ArgumentList.Add("libx264");
        psi.ArgumentList.Add("-c:a");
        psi.ArgumentList.Add("copy");
        psi.ArgumentList.Add("-movflags");
        psi.ArgumentList.Add("+faststart");
        psi.ArgumentList.Add(outputPath);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg for target-resolution resize");

        await using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        // ffmpeg writes its own "frame=...time=...speed=..." progress to stderr (the opposite of
        // video2x's stdout convention — each process runner in this codebase documents its own
        // binary's actual behavior rather than assuming they match).
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrLines = new List<string>();
        string? stderrLine;
        while ((stderrLine = await process.StandardError.ReadLineAsync(cancellationToken)) != null)
        {
            stderrLines.Add(stderrLine);
            var parsed = _ffmpegProgressParser.TryParse(stderrLine, totalDuration);
            if (parsed is not null)
                progress.Report(new UpscaleProgress(90.0 + parsed.PercentComplete * 0.1, 0, 0, parsed.Fps, parsed.Eta));
        }

        await stdoutTask;
        await process.WaitForExitAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            var errorText = string.Join('\n', stderrLines.TakeLast(20));
            _logger.LogError("ffmpeg exact-resize to height {Height} failed with exit code {ExitCode}: {Error}", targetHeight, process.ExitCode, errorText);
            throw new Video2xUpscaleException(errorText);
        }
    }

    /// <summary>Cheap remux (no re-encode: -c copy) that moves the moov atom to the front of the
    /// file — see UpscaleAsync's remarks for why video2x's own output needs this. Same
    /// Kill-on-cancel/dual-stream-drain pattern as every other process runner here.</summary>
    private async Task RemuxWithFaststartAsync(string ffmpegExePath, string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpegExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("copy");
        psi.ArgumentList.Add("-movflags");
        psi.ArgumentList.Add("+faststart");
        psi.ArgumentList.Add(outputPath);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg for faststart remux");

        await using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            // Remuxing a file video2x itself just produced successfully failing is unexpected —
            // best-effort fall back to delivering the un-remuxed result rather than losing the
            // whole job over a cosmetic seek-index step.
            _logger.LogWarning("ffmpeg faststart remux failed with exit code {ExitCode}: {Error} — delivering the un-remuxed result instead", process.ExitCode, stderrTask.Result);
            MoveOverwrite(inputPath, outputPath);
        }
    }

    private async Task RunVideo2xPassAsync(string sourcePath, string outputPath, int scalingFactor, string logFilePath, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken)
    {
        var exePath = _locator.Locate() ?? throw new Video2xNotFoundException();

        var psi = new ProcessStartInfo(exePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildArguments(sourcePath, outputPath, scalingFactor))
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start video2x");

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

        // video2x writes ALL its progress and log output to STDOUT (confirmed against the real
        // binary — see the design spec) — stderr only carries the Vulkan/ncnn device capability
        // dump at process start. Both streams still need draining concurrently regardless, for
        // the same "undrained pipe buffer hangs the process" reason every other process runner
        // in this codebase already documents.
        var stdoutNonProgressLines = new List<string>();
        string? stdoutLine;
        while ((stdoutLine = await process.StandardOutput.ReadLineAsync(cancellationToken)) != null)
        {
            var parsed = _progressParser.TryParse(stdoutLine);
            if (parsed is not null)
                progress.Report(parsed);
            else
                stdoutNonProgressLines.Add(stdoutLine);
        }

        await stderrTask;
        await process.WaitForExitAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            // The real diagnostic content (e.g. a GPU out-of-memory message, or — the bug this
            // exact plumbing surfaced — "Scaling factor must be set to 2, 3, or 4 for
            // RealESRGAN") is on stdout, not stderr — stderr only ever carries the Vulkan/ncnn
            // device dump. Join both so the failure reason and the device context are both
            // present.
            var errorText = string.Join('\n', stdoutNonProgressLines.TakeLast(20).Concat(stderrLines.TakeLast(20)));
            _logger.LogError("video2x failed with exit code {ExitCode} for {File}: {Error}", process.ExitCode, logFilePath, errorText);
            throw new Video2xUpscaleException(errorText);
        }
    }

    /// <summary>Always uses "-s" (RealESRGAN's only supported way to scale — see
    /// UpscaleToTargetResolutionAsync's remarks for why "-w"/"-h" never worked here). Static, not
    /// job-shaped, so both the Multiplier-mode single pass and the Target-resolution mode's
    /// intermediate pass can share it.</summary>
    internal static IEnumerable<string> BuildArguments(string sourcePath, string outputPath, int scalingFactor)
    {
        yield return "-i";
        yield return sourcePath;
        yield return "-o";
        yield return outputPath;
        yield return "-p";
        yield return "realesrgan";
        yield return "--realesrgan-model";
        yield return "realesr-animevideov3";
        yield return "-s";
        yield return scalingFactor.ToString(CultureInfo.InvariantCulture);
        yield return "-c";
        yield return "libx264";
    }

    private static int TargetHeight(UpscaleResolution resolution) => resolution switch
    {
        UpscaleResolution.P720 => 720,
        UpscaleResolution.P1080 => 1080,
        UpscaleResolution.P1440 => 1440,
        UpscaleResolution.P2160 => 2160,
        _ => 1080
    };
}
