using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Apriconverter.Core.Processing;

public sealed partial class ConversionService
{
    private async Task<double> ProbeDurationAsync(
        string ffprobePath,
        string inputPath,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(ffprobePath);
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-show_entries");
        startInfo.ArgumentList.Add("format=duration");
        startInfo.ArgumentList.Add("-of");
        startInfo.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
        startInfo.ArgumentList.Add(inputPath);

        using var process = new Process { StartInfo = startInfo };
        StartTracked(process);
        try
        {
            using var registration = cancellationToken.Register(() => TryKill(process));
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var output = await outputTask;
            _ = await errorTask;

            return double.TryParse(output.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                ? Math.Max(0, seconds)
                : 0;
        }
        finally
        {
            await StopTrackedAsync(process);
        }
    }

    private async Task<string> ProbeVideoCodecAsync(
        string ffprobePath,
        string inputPath,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(ffprobePath);
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-select_streams");
        startInfo.ArgumentList.Add("V:0");
        startInfo.ArgumentList.Add("-show_entries");
        startInfo.ArgumentList.Add("stream=codec_name");
        startInfo.ArgumentList.Add("-of");
        startInfo.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
        startInfo.ArgumentList.Add(inputPath);

        using var process = new Process { StartInfo = startInfo };
        StartTracked(process);
        try
        {
            using var registration = cancellationToken.Register(() => TryKill(process));
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var output = await outputTask;
            _ = await errorTask;
            return process.ExitCode == 0 ? output.Trim().ToLowerInvariant() : string.Empty;
        }
        finally
        {
            await StopTrackedAsync(process);
        }
    }

    private async Task<ProcessResult> RunRemuxAsync(
        string ffmpegPath,
        string inputPath,
        string outputPath,
        ConversionSettings settings,
        double durationSeconds,
        long targetBytes,
        Action<EncoderProgress> reportProgress,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(Path.GetFullPath(ffmpegPath));
        if(settings.SubtitleRender!=null)startInfo.WorkingDirectory=settings.SubtitleRender.WorkingDirectory;
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add("-map");
        startInfo.ArgumentList.Add("0:v?");
        startInfo.ArgumentList.Add("-map");
        startInfo.ArgumentList.Add("0:a?");
        startInfo.ArgumentList.Add("-map"); startInfo.ArgumentList.Add("0:s?");
        startInfo.ArgumentList.Add("-map"); startInfo.ArgumentList.Add("0:t?");
        startInfo.ArgumentList.Add("-map_chapters"); startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("-map_metadata");
        startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("copy");
        MediaEngine.RemuxCover[] covers = [];
        var remux = new MediaEngine(context.ToolsDirectory, resources: new(settings.CpuThreadCount, settings.ProcessPriority));
        var stage = Path.GetDirectoryName(outputPath)!;
        if (settings.OutputFormat == "MKV") {
            var extra = new List<string>();
            covers = await remux.AddRemuxCoversAsync(inputPath, stage, extra, cancellationToken);
            foreach (var argument in extra) startInfo.ArgumentList.Add(argument);
        } else await remux.EnsureRemuxDataSupportedAsync(inputPath, cancellationToken);
        if (settings.OutputFormat.Equals("MP4", StringComparison.OrdinalIgnoreCase)
            || settings.OutputFormat.Equals("MOV", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add("-movflags");
            startInfo.ArgumentList.Add(ResolveMovFlags(settings));
        }
        startInfo.ArgumentList.Add("-progress");
        startInfo.ArgumentList.Add("pipe:1");
        startInfo.ArgumentList.Add("-stats_period");
        startInfo.ArgumentList.Add("0.25");
        startInfo.ArgumentList.Add("-nostats");
        startInfo.ArgumentList.Add(outputPath);

        using var process = new Process { StartInfo = startInfo };
        var stopwatch = Stopwatch.StartNew();
        StartTracked(process);
        TrySetPriority(process, settings.ProcessPriority);
        try
        {
            using var registration = cancellationToken.Register(() => TryKill(process));
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var outputSeconds = 0d;
            var outputBytes = 0L;
            var speed = 0d;

            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && long.TryParse(line.AsSpan("out_time_us=".Length), out var microseconds))
                {
                    outputSeconds = Math.Max(0, microseconds / 1_000_000d);
                }
                else if (line.StartsWith("speed=", StringComparison.Ordinal))
                {
                    speed = ParseSpeed(line["speed=".Length..]);
                }
                else if (line.StartsWith("total_size=", StringComparison.Ordinal)
                         && long.TryParse(line.AsSpan("total_size=".Length), out var totalSize))
                {
                    outputBytes = Math.Max(0, totalSize);
                }
                else if (line.Equals("progress=continue", StringComparison.Ordinal)
                         || line.Equals("progress=end", StringComparison.Ordinal))
                {
                    var percent = durationSeconds > 0
                        ? Math.Clamp(outputSeconds / durationSeconds * 100d, 0, 99.7d)
                        : targetBytes > 0
                            ? Math.Clamp(outputBytes / (double)targetBytes * 100d, 0, 99.7d)
                            : 0;
                    if (line.Equals("progress=end", StringComparison.Ordinal))
                    {
                        percent = 99.5;
                    }

                    reportProgress(new EncoderProgress(
                        percent,
                        CalculateRemaining(durationSeconds, outputSeconds, speed, stopwatch.Elapsed, percent),
                        speed > 0 ? $"{speed:0.00}×" : "—"));
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode == 0 && settings.OutputFormat == "MKV") await remux.VerifyRemuxCoversAsync(outputPath, stage, covers, cancellationToken);
            return new ProcessResult(process.ExitCode, await errorTask);
        }
        finally
        {
            await StopTrackedAsync(process);
        }
    }

    private async Task<ProcessResult> FinalizeMobileContainerAsync(
        string ffmpegPath,
        string inputPath,
        string outputPath,
        ConversionSettings settings,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(Path.GetFullPath(ffmpegPath));
        if(settings.SubtitleRender!=null)startInfo.WorkingDirectory=settings.SubtitleRender.WorkingDirectory;
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add("-map");
        startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("-map_metadata");
        startInfo.ArgumentList.Add("0");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("copy");
        startInfo.ArgumentList.Add("-movflags");
        startInfo.ArgumentList.Add("+faststart+disable_chpl");
        startInfo.ArgumentList.Add(outputPath);

        using var process = new Process { StartInfo = startInfo };
        StartTracked(process);
        TrySetPriority(process, settings.ProcessPriority);
        try
        {
            using var registration = cancellationToken.Register(() => TryKill(process));
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            await outputTask;
            return new ProcessResult(process.ExitCode, await errorTask);
        }
        finally
        {
            await StopTrackedAsync(process);
        }
    }

    private async Task<ProcessResult> RunFfmpegAsync(
        string ffmpegPath,
        string inputPath,
        string outputPath,
        ConversionSettings settings,
        int threadCount,
        double durationSeconds,
        long targetBytes,
        HardwareEncoderBackend backend,
        bool useHardwareDecode,
        Action<EncoderProgress> reportProgress,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(Path.GetFullPath(ffmpegPath));
        if(settings.SubtitleRender!=null)startInfo.WorkingDirectory=settings.SubtitleRender.WorkingDirectory;
        AddConversionArguments(
            startInfo.ArgumentList,
            inputPath,
            outputPath,
            settings,
            threadCount,
            durationSeconds,
            targetBytes,
            backend,
            useHardwareDecode);

        using var process = new Process { StartInfo = startInfo };
        var stopwatch = Stopwatch.StartNew();
        StartTracked(process);
        TrySetPriority(process, settings.ProcessPriority);
        try
        {
            using var registration = cancellationToken.Register(() => TryKill(process));
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var outputSeconds = 0d;
            var outputBytes = 0L;
            var speed = 0d;

            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && long.TryParse(line.AsSpan("out_time_us=".Length), out var microseconds))
                {
                    outputSeconds = Math.Max(0, microseconds / 1_000_000d);
                }
                else if (line.StartsWith("speed=", StringComparison.Ordinal))
                {
                    speed = ParseSpeed(line["speed=".Length..]);
                }
                else if (line.StartsWith("total_size=", StringComparison.Ordinal)
                         && long.TryParse(line.AsSpan("total_size=".Length), out var totalSize))
                {
                    outputBytes = Math.Max(0, totalSize);
                }
                else if (line.Equals("progress=continue", StringComparison.Ordinal)
                         || line.Equals("progress=end", StringComparison.Ordinal))
                {
                    var percent = durationSeconds > 0
                        ? Math.Clamp(outputSeconds / durationSeconds * 100d, 0, 99.7d)
                        : targetBytes > 0
                            ? Math.Clamp(outputBytes / (double)targetBytes * 100d, 0, 99.7d)
                            : 0;
                    if (line.Equals("progress=end", StringComparison.Ordinal))
                    {
                        percent = 99.5;
                    }

                    reportProgress(new EncoderProgress(
                        percent,
                        CalculateRemaining(durationSeconds, outputSeconds, speed, stopwatch.Elapsed, percent),
                        speed > 0 ? $"{speed:0.00}×" : "—"));
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            return new ProcessResult(process.ExitCode, await errorTask);
        }
        finally
        {
            await StopTrackedAsync(process);
        }
    }

    private static ProcessStartInfo CreateStartInfo(string executablePath)
    {
        var start = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("-protocol_whitelist");
        start.ArgumentList.Add("file,pipe");
        return start;
    }

    private async Task StopTrackedAsync(Process process)
    {
        try {
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None);
        } finally { activeProcesses.TryRemove(process.Id, out _); }
    }

    private static double ParseSpeed(string value)
    {
        var normalized = value.Trim().TrimEnd('x', '×');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && double.IsFinite(speed)
            ? Math.Max(0, speed)
            : 0;
    }

    private static TimeSpan? CalculateRemaining(
        double durationSeconds,
        double outputSeconds,
        double speed,
        TimeSpan elapsed,
        double percent)
    {
        if (percent >= 100)
        {
            return TimeSpan.Zero;
        }

        const double maxRemainingSeconds = 365d * 24d * 3600d;

        if (durationSeconds > 0 && outputSeconds > 0 && speed > 0)
        {
            var remaining = Math.Max(0, durationSeconds - outputSeconds) / speed;
            return double.IsFinite(remaining) && remaining <= maxRemainingSeconds
                ? TimeSpan.FromSeconds(remaining)
                : null;
        }

        if (percent > 0.5)
        {
            var remaining = elapsed.TotalSeconds * (100 - percent) / percent;
            return double.IsFinite(remaining) && remaining >= 0 && remaining <= maxRemainingSeconds
                ? TimeSpan.FromSeconds(remaining)
                : null;
        }

        return null;
    }

    private string ResolveToolPath(string executableName) =>
        Path.Combine(context.ToolsDirectory, executableName);

    private void StartTracked(Process process)
    {
        process.Start();
        activeProcesses[process.Id] = process;
        lock (pauseLock)
        {
            if (isPaused)
            {
                TrySuspend(process);
            }
        }
    }

    private static void TrySuspend(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                _ = NtSuspendProcess(process.Handle);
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
        }
    }

    private static void TryResume(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                _ = NtResumeProcess(process.Handle);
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
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(nint processHandle);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(nint processHandle);

    private static void TrySetPriority(Process process, ProcessPriorityClass priority)
    {
        try
        {
            process.PriorityClass = priority;
        }
        catch (InvalidOperationException)
        {
            // A very short job can exit before its priority is assigned.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Restricted systems keep the default priority without failing the job.
        }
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
            // Cancellation is best-effort after the token is signaled.
        }
    }

    private static void DeletePartialOutput(string outputPath)
    {
        try
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
        catch (IOException)
        {
            // Preserve the original encoder error if cleanup is blocked.
        }
        catch (UnauthorizedAccessException)
        {
            // Preserve the original encoder error if cleanup is blocked.
        }
    }

    private static async Task DeleteFileWithRetryAsync(string path)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                return;
            }
            catch (Exception exception) when (
                attempt < 19
                && exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(100);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
