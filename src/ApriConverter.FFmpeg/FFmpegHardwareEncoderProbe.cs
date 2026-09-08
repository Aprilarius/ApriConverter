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
