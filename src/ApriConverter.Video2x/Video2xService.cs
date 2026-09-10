using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.Video2x;

public sealed class Video2xService : IVideo2xService
{
    private readonly IVideo2xLocator _locator;
    private readonly IMediaProbe? _mediaProbe;
    private readonly string? _ffmpegExePath;
    private readonly Video2xProgressParser _progressParser = new();
    private readonly ILogger<Video2xService> _logger;

    /// <summary>mediaProbe/ffmpegExePath are only needed for Target-resolution jobs (see
    /// UpscaleToTargetResolutionAsync) — optional/nullable so every existing caller that only
    /// exercises Multiplier mode (most of this class's own tests included) keeps compiling
    /// unchanged. A Target-resolution job run against an instance missing either throws a clear
    /// Video2xUpscaleException instead of silently building an invalid video2x command.</summary>
    public Video2xService(IVideo2xLocator locator, IMediaProbe? mediaProbe = null, string? ffmpegExePath = null, ILogger<Video2xService>? logger = null)
    {
        _locator = locator;
        _mediaProbe = mediaProbe;
        _ffmpegExePath = ffmpegExePath;
        _logger = logger ?? NullLogger<Video2xService>.Instance;
    }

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
        if (_ffmpegExePath is null)
        {
            _logger.LogWarning("No ffmpeg configured — delivering {File} without a faststart remux (it will play, but may be unseekable/stuck at 0:00 in some players)", destinationPath);
            MoveOverwrite(sourcePath, destinationPath);
            return;
        }

        await RemuxWithFaststartAsync(sourcePath, destinationPath, cancellationToken);
    }

    /// <summary>RealESRGAN cannot target an arbitrary output size — confirmed against the real
    /// binary: passing "-w"/"-h" (this app's original, never-actually-tested implementation of
    /// Target-resolution mode) fails every single job with "Scaling factor must be set to 2, 3,
    /// or 4 for RealESRGAN." The model architecture only supports fixed integer scale factors, so
    /// the only correct way to honor a user-picked target resolution is: run video2x at whichever
    /// supported factor (2x or 4x — this app only ever offers those two, see UpscaleMultiplier)
    /// reaches or exceeds it, then have ffmpeg (already bundled for every other feature) resize
    /// the AI-upscaled result down to the exact requested pixel dimensions.</summary>
    private async Task UpscaleToTargetResolutionAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken)
    {
        if (_mediaProbe is null || _ffmpegExePath is null)
            throw new Video2xUpscaleException("Target-resolution upscaling requires this Video2xService to be configured with both a media prober and ffmpeg.");

        var source = await _mediaProbe.ProbeAsync(job.SourceFilePath, cancellationToken);
        var (targetWidth, targetHeight) = ResolutionDimensions(job.Resolution);
        var factor = RequiredScalingFactor(source.Width, source.Height, targetWidth, targetHeight);

        var tempPath = Path.Combine(Path.GetTempPath(), $"apriconverter-upscale-{job.Id}{Path.GetExtension(job.OutputFilePath)}");
        try
        {
            await RunVideo2xPassAsync(job.SourceFilePath, tempPath, factor, job.SourceFilePath, progress, cancellationToken);

            var (upscaledWidth, upscaledHeight) = (source.Width * factor, source.Height * factor);
            if (upscaledWidth == targetWidth && upscaledHeight == targetHeight)
            {
                await RemuxWithFaststartAsync(tempPath, job.OutputFilePath, cancellationToken);
            }
            else if (upscaledWidth >= targetWidth && upscaledHeight >= targetHeight)
            {
                // Only ever a downscale from here (the >= check above) — never stretching
                // already-AI-upscaled content back up, which would just blur out the detail
                // RealESRGAN just added. This re-encode pass already includes +faststart, so no
                // separate remux is needed afterward.
                await ResizeExactAsync(tempPath, job.OutputFilePath, targetWidth, targetHeight, cancellationToken);
            }
            else
            {
                // Even a 4x RealESRGAN pass couldn't reach the requested resolution from this
                // source (e.g. targeting 2160p from a 240p clip) — deliver the best AI-upscaled
                // result available rather than stretching the rest of the way with a plain scale
                // filter, which would defeat the entire point of using an AI upscaler.
                _logger.LogWarning(
                    "Target resolution {TargetWidth}x{TargetHeight} unreachable from {SourceWidth}x{SourceHeight} even at {Factor}x for {File} — delivering the {Factor}x result instead",
                    targetWidth, targetHeight, source.Width, source.Height, factor, job.SourceFilePath, factor);
                await RemuxWithFaststartAsync(tempPath, job.OutputFilePath, cancellationToken);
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
    /// UpscaleMultiplier) that reaches or exceeds the target in both dimensions. A source with an
    /// unknown/corrupted probe (width or height &lt;= 0) gets the best-effort maximum factor
    /// rather than a divide-by-zero.</summary>
    internal static int RequiredScalingFactor(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return 4;
        var neededFactor = Math.Max((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
        return neededFactor <= 2.0 ? 2 : 4;
    }

    private static void MoveOverwrite(string sourcePath, string destinationPath)
    {
        if (File.Exists(destinationPath)) File.Delete(destinationPath);
        File.Move(sourcePath, destinationPath);
    }

    /// <summary>Final exact-dimensions pass for Target-resolution mode, run via the app's own
    /// bundled ffmpeg (the same binary Convert/Compress/Edit already require) — mirrors the
    /// Kill-on-cancel/dual-stream-drain pattern every other process runner in this codebase
    /// uses.</summary>
    private async Task ResizeExactAsync(string inputPath, string outputPath, int width, int height, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(_ffmpegExePath!)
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
        psi.ArgumentList.Add(FormattableString.Invariant($"scale={width}:{height}"));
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

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            _logger.LogError("ffmpeg exact-resize to {Width}x{Height} failed with exit code {ExitCode}: {Error}", width, height, process.ExitCode, stderrTask.Result);
            throw new Video2xUpscaleException(stderrTask.Result);
        }
    }

    /// <summary>Cheap remux (no re-encode: -c copy) that moves the moov atom to the front of the
    /// file — see UpscaleAsync's remarks for why video2x's own output needs this. Same
    /// Kill-on-cancel/dual-stream-drain pattern as every other process runner here.</summary>
    private async Task RemuxWithFaststartAsync(string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(_ffmpegExePath!)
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

    private static (int Width, int Height) ResolutionDimensions(UpscaleResolution resolution) => resolution switch
    {
        UpscaleResolution.P720 => (1280, 720),
        UpscaleResolution.P1080 => (1920, 1080),
        UpscaleResolution.P1440 => (2560, 1440),
        UpscaleResolution.P2160 => (3840, 2160),
        _ => (1920, 1080)
    };
}
