using System.Diagnostics;
using System.Globalization;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegThumbnailService : IThumbnailService
{
    private readonly IFFmpegLocator _locator;

    public FFmpegThumbnailService(IFFmpegLocator locator)
    {
        _locator = locator;
    }

    public async Task GenerateThumbnailAsync(string sourceFilePath, TimeSpan atTime, string outputImagePath, CancellationToken cancellationToken = default)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();

        var psi = new ProcessStartInfo(paths.FFmpegExePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-y", "-ss", atTime.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture), "-i", sourceFilePath, "-frames:v", "1", outputImagePath })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process is null) throw new InvalidOperationException("Failed to start ffmpeg for thumbnail generation");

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

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
            throw new FFmpegConversionException("Не удалось создать превью-кадр");
    }
}
