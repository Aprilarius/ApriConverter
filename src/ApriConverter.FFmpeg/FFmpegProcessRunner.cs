using System.Diagnostics;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Extensions.Logging;

namespace ApriConverter.FFmpeg;

public sealed class FFmpegProcessRunner : IConversionEngine
{
    private readonly IFFmpegLocator _locator;
    private readonly FFmpegProgressParser _progressParser = new();
    private readonly ILogger<FFmpegProcessRunner> _logger;

    public FFmpegProcessRunner(IFFmpegLocator locator, ILogger<FFmpegProcessRunner> logger)
    {
        _locator = locator;
        _logger = logger;
    }

    public async Task RunAsync(ConversionJob job, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        var paths = _locator.Locate() ?? throw new FFmpegNotFoundException();
        var args = FFmpegArgumentBuilder.Build(job.Source.FilePath, job.Encoding, job.OutputFilePath, job.Edit, job.Source.Width, job.Source.Height);

        var psi = new ProcessStartInfo(paths.FFmpegExePath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stderrLines = new List<string>();
        var expectedOutputDuration = job.Edit?.EffectiveOutputDuration(job.Source.Duration) ?? job.Source.Duration;

        process.Start();

        try
        {
            process.PriorityClass = job.Encoding.ProcessPriority;
        }
        catch (InvalidOperationException)
        {
            // Process may have already exited (e.g. immediate crash) — not fatal, the
            // exit-code check below will still catch and report the real failure.
        }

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

        string? line;
        while ((line = await process.StandardError.ReadLineAsync()) != null)
        {
            stderrLines.Add(line);
            var parsed = _progressParser.TryParse(line, expectedOutputDuration);
            if (parsed is not null)
                progress.Report(parsed);
        }

        await process.WaitForExitAsync(CancellationToken.None);

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (process.ExitCode != 0)
        {
            var errorText = string.Join('\n', stderrLines.TakeLast(20));
            _logger.LogError("FFmpeg failed with exit code {ExitCode}: {Error}", process.ExitCode, errorText);
            throw new FFmpegConversionException(errorText);
        }
    }
}
