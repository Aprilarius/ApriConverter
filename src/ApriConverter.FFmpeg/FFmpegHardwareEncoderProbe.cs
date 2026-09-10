using System.Diagnostics;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegHardwareEncoderProbe : IHardwareEncoderProbe
{
    private readonly IFFmpegLocator _locator;

    public FFmpegHardwareEncoderProbe(IFFmpegLocator locator)
    {
        _locator = locator;
    }

    public async Task<IReadOnlyList<HardwareEncoderKind>> DetectAvailableEncodersAsync(CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate();
        if (paths is null) return Array.Empty<HardwareEncoderKind>();

        var available = new List<HardwareEncoderKind>();
        foreach (var kind in HardwareEncoderNames.All)
        {
            if (await TryEncoderAsync(paths.FFmpegExePath, HardwareEncoderNames.For(kind), cancellationToken))
                available.Add(kind);
        }
        return available;
    }

    private static async Task<bool> TryEncoderAsync(string ffmpegExePath, string encoderName, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(ffmpegExePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-f", "lavfi", "-i", "testsrc=duration=1:size=320x240:rate=25", "-c:v", encoderName, "-f", "null", "-" })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process is null) return false;

        // Every other process-spawning service in this codebase kills its child on cancellation
        // (see FFprobeService, Video2xService, YtDlpService) — this one didn't, so if the caller's
        // token were ever actually cancelled (currently it never is in production; App.xaml.cs's
        // DetectHardwareCapabilitiesAsync passes none), the ffmpeg test-encode process would keep
        // running as an orphan instead of being torn down with the cancelled operation.
        await using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* already exited */ }
        });

        // Drain both streams concurrently — a one-second test encode can still emit enough
        // stderr chatter to fill the pipe buffer and deadlock WaitForExitAsync otherwise
        // (the exact footgun documented in Phase 1's FFprobeServiceIntegrationTests).
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        return process.ExitCode == 0;
    }
}
