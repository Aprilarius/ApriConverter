using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegHardwareBenchmarkService : IHardwareBenchmarkService
{
    private const double ClipDurationSeconds = 3.0;

    private readonly IFFmpegLocator _locator;
    private readonly IHardwareEncoderProbe _encoderProbe;
    private readonly IHardwareInfoProvider _hardwareInfoProvider;
    private readonly HardwareCapabilities _hardwareCapabilities;

    public FFmpegHardwareBenchmarkService(IFFmpegLocator locator, IHardwareEncoderProbe encoderProbe, IHardwareInfoProvider hardwareInfoProvider, HardwareCapabilities hardwareCapabilities)
    {
        _locator = locator;
        _encoderProbe = encoderProbe;
        _hardwareInfoProvider = hardwareInfoProvider;
        _hardwareCapabilities = hardwareCapabilities;
    }

    public async Task<BenchmarkReport> RunAsync(IProgress<string> statusProgress, CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();
        var results = new List<BenchmarkResult>();

        // Reports just the encoder's own label, not a full sentence — ApriConverter.FFmpeg has no
        // localization dependency, so BenchmarkViewModel (which does) wraps this in a localized
        // "Testing {0}…" format instead of receiving pre-baked, always-Russian text.
        statusProgress.Report("CPU (libx264)");
        var softwareSpeed = await MeasureEncoderSpeedAsync(paths.FFmpegExePath, "libx264", cancellationToken);
        if (softwareSpeed is double swSpeed)
            results.Add(new BenchmarkResult("CPU (libx264)", swSpeed));

        var availableHardware = _hardwareCapabilities.AvailableEncoders.Count > 0
            ? _hardwareCapabilities.AvailableEncoders
            : await _encoderProbe.DetectAvailableEncodersAsync(cancellationToken);
        foreach (var kind in availableHardware)
        {
            statusProgress.Report(kind.ToString());
            var speed = await MeasureEncoderSpeedAsync(paths.FFmpegExePath, HardwareEncoderNames.For(kind), cancellationToken);
            if (speed is double hwSpeed)
                results.Add(new BenchmarkResult(kind.ToString(), hwSpeed));
        }

        var hardwareInfo = _hardwareInfoProvider.GetHardwareInfo();
        var recommended = BenchmarkRecommendation.RecommendedConcurrency(hardwareInfo.LogicalProcessorCount, availableHardware.Count > 0);

        return new BenchmarkReport(results, recommended);
    }

    private static async Task<double?> MeasureEncoderSpeedAsync(string ffmpegExePath, string encoderName, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpegExePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-f", "lavfi", "-i", $"testsrc=duration={ClipDurationSeconds.ToString(CultureInfo.InvariantCulture)}:size=1280x720:rate=30", "-c:v", encoderName, "-f", "null", "-" })
            psi.ArgumentList.Add(arg);

        var stopwatch = Stopwatch.StartNew();
        using var process = Process.Start(psi);
        if (process is null) return null;

        // Matches the Kill-on-cancel registration every other process-spawning service in this
        // codebase has (FFprobeService, Video2xService, YtDlpService) — without it, a cancelled
        // benchmark run would leave this test-encode process running as an orphan instead of
        // being torn down with the rest of the operation.
        await using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);
        stopwatch.Stop();

        if (process.ExitCode != 0) return null;
        var elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
        return elapsedSeconds > 0 ? ClipDurationSeconds / elapsedSeconds : null;
    }
}
