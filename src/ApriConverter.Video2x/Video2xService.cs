using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.Video2x;

public sealed class Video2xService : ApriConverter.Core.Abstractions.IVideo2xService
{
    private readonly IVideo2xLocator _locator;
    private readonly Video2xProgressParser _progressParser = new();
    private readonly ILogger<Video2xService> _logger;

    public Video2xService(IVideo2xLocator locator, ILogger<Video2xService>? logger = null)
    {
        _locator = locator;
        _logger = logger ?? NullLogger<Video2xService>.Instance;
    }

    public bool IsBinaryPresent() => _locator.Locate() is not null;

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

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        var stdout = stdoutTask.Result;
        return stdout.Split('\n').Any(line => IsDeviceListLine(line.Trim()));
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

    public async Task UpscaleAsync(UpscaleJob job, IProgress<UpscaleProgress> progress, CancellationToken cancellationToken = default)
    {
        var exePath = _locator.Locate() ?? throw new Video2xNotFoundException();

        var psi = new ProcessStartInfo(exePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildArguments(job))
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
            // The real diagnostic content (e.g. a GPU out-of-memory message) is on stdout, not
            // stderr — stderr only ever carries the Vulkan/ncnn device dump. Join both so the
            // failure reason and the device context are both present.
            var errorText = string.Join('\n', stdoutNonProgressLines.TakeLast(20).Concat(stderrLines.TakeLast(20)));
            _logger.LogError("video2x failed with exit code {ExitCode} for {File}: {Error}", process.ExitCode, job.SourceFilePath, errorText);
            throw new Video2xUpscaleException(errorText);
        }
    }

    internal IEnumerable<string> BuildArguments(UpscaleJob job)
    {
        yield return "-i";
        yield return job.SourceFilePath;
        yield return "-o";
        yield return job.OutputFilePath;
        yield return "-p";
        yield return "realesrgan";
        yield return "--realesrgan-model";
        yield return "realesr-animevideov3";

        if (job.Mode == UpscaleMode.Multiplier)
        {
            yield return "-s";
            yield return job.Multiplier == UpscaleMultiplier.X4 ? "4" : "2";
        }
        else
        {
            var (width, height) = ResolutionDimensions(job.Resolution);
            yield return "-w";
            yield return width.ToString(CultureInfo.InvariantCulture);
            yield return "-h";
            yield return height.ToString(CultureInfo.InvariantCulture);
        }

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
