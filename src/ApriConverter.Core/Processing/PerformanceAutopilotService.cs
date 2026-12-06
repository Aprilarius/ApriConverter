using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Apriconverter.Core.Processing;

public sealed record PerformanceAutopilotPlan(
    HardwareEncoderBackend Backend,
    bool PreferZeroCopy,
    int ParallelJobs,
    double MeasuredSpeed,
    string Encoder,
    string HardwareFingerprint,
    string Codec);

[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001",
    Justification = "The process-wide service and its gate share the application lifetime.")]
public sealed class PerformanceAutopilotService(ProcessingContext context)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly ConcurrentDictionary<int, Process> activeProcesses = new();
    private readonly SemaphoreSlim analysisGate = new(1, 1);
    private readonly object cacheLock = new();
    private PerformanceAutopilotPlan? cachedPlan;
    private readonly string profilePath = Path.Combine(context.DataDirectory, "performance-profile.json");

    public bool HasActiveJobs => analysisGate.CurrentCount == 0 || !activeProcesses.IsEmpty;

    public async Task<PerformanceAutopilotPlan?> AnalyzeAsync(
        string inputPath,
        ConversionSettings settings,
        IProgress<ConversionProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.EnablePerformanceAutopilot
            || !settings.UseGpuAcceleration
            || !File.Exists(inputPath))
        {
            return null;
        }

        await analysisGate.WaitAsync(cancellationToken);
        try
        {
            var candidates = context.Hardware
                .ResolveCandidates(settings.HardwareEncoder)
                .Distinct()
                .ToArray();
            if (candidates.Length == 0)
            {
                return null;
            }

            var fingerprint = BuildHardwareFingerprint() + $"|Threads:{settings.CpuThreadCount}|Priority:{settings.ProcessPriority}";
            var cached = LoadCachedPlan();
            if (cached is not null
                && cached.HardwareFingerprint.Equals(fingerprint, StringComparison.Ordinal)
                && cached.Codec.Equals(settings.Codec, StringComparison.OrdinalIgnoreCase)
                && candidates.Contains(cached.Backend))
            {
                return cached;
            }

            var ffmpegPath = Path.Combine(context.ToolsDirectory, "ffmpeg.exe");
            if (!File.Exists(ffmpegPath))
            {
                return null;
            }

            progress?.Report(new ConversionProgress(
                inputPath,
                Path.GetFileName(inputPath),
                0,
                0,
                "Performance Autopilot · calibrating hardware",
                null,
                "benchmarking",
                "No output file is written"));

            BenchmarkResult? fastest = null;
            foreach (var backend in candidates)
            {
                foreach (var zeroCopy in new[] { true, false })
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = await BenchmarkAsync(
                        ffmpegPath,
                        inputPath,
                        settings.Codec,
                        backend,
                        zeroCopy,
                        new EncodingResources(settings.CpuThreadCount, settings.ProcessPriority).Normalize(),
                        cancellationToken);
                    if (result is not null && (fastest is null || result.Speed > fastest.Speed))
                    {
                        fastest = result;
                    }
                }
            }

            if (fastest is null)
            {
                return null;
            }

            var plan = new PerformanceAutopilotPlan(
                fastest.Backend,
                fastest.ZeroCopy,
                RecommendParallelJobs(fastest.Backend, fastest.Speed),
                fastest.Speed,
                ConversionService.ResolveEncoderName(fastest.Backend, settings.Codec),
                fingerprint,
                settings.Codec);
            SaveCachedPlan(plan);
            return plan;
        }
        finally
        {
            analysisGate.Release();
        }
    }

    public void CancelAll()
    {
        foreach (var process in activeProcesses.Values)
        {
            TryKill(process);
        }
    }

    private async Task<BenchmarkResult?> BenchmarkAsync(
        string ffmpegPath,
        string inputPath,
        string codec,
        HardwareEncoderBackend backend,
        bool zeroCopy,
        EncodingResources resources,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-protocol_whitelist");
        startInfo.ArgumentList.Add("file,pipe");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        if (zeroCopy)
        {
            ConversionService.AddHardwareDecodeArguments(startInfo.ArgumentList, backend, true);
        }
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Insert(startInfo.ArgumentList.Count - 1, "-threads");
        startInfo.ArgumentList.Insert(startInfo.ArgumentList.Count - 1, resources.Threads.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(inputPath);
        startInfo.ArgumentList.Add("-threads"); startInfo.ArgumentList.Add(resources.Threads.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-filter_threads"); startInfo.ArgumentList.Add(resources.Threads.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-map");
        startInfo.ArgumentList.Add("0:V:0");
        startInfo.ArgumentList.Add("-an");
        startInfo.ArgumentList.Add("-sn");
        startInfo.ArgumentList.Add("-dn");
        startInfo.ArgumentList.Add("-t");
        startInfo.ArgumentList.Add("4");
        startInfo.ArgumentList.Add("-c:v");
        startInfo.ArgumentList.Add(ConversionService.ResolveEncoderName(backend, codec));
        AddFastEncoderOptions(startInfo.ArgumentList, backend, codec);
        startInfo.ArgumentList.Add("-progress");
        startInfo.ArgumentList.Add("pipe:1");
        startInfo.ArgumentList.Add("-stats_period");
        startInfo.ArgumentList.Add("0.25");
        startInfo.ArgumentList.Add("-nostats");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("null");
        startInfo.ArgumentList.Add("-");

        using var process = new Process { StartInfo = startInfo };
        var stopwatch = Stopwatch.StartNew();
        process.Start();
        activeProcesses[process.Id] = process;
        try
        {
            resources.Apply(process);
            using var registration = cancellationToken.Register(() => TryKill(process));
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var measuredSpeed = 0d;
            var outputSeconds = 0d;
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.StartsWith("speed=", StringComparison.Ordinal))
                {
                    measuredSpeed = Math.Max(measuredSpeed, ParseSpeed(line["speed=".Length..]));
                }
                else if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
                         && long.TryParse(
                             line.AsSpan("out_time_us=".Length),
                             NumberStyles.Integer,
                             CultureInfo.InvariantCulture,
                             out var microseconds))
                {
                    outputSeconds = Math.Max(outputSeconds, microseconds / 1_000_000d);
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            _ = await errorTask;
            if (process.ExitCode != 0)
            {
                return null;
            }

            var elapsedSpeed = stopwatch.Elapsed.TotalSeconds > 0
                ? outputSeconds / stopwatch.Elapsed.TotalSeconds
                : 0;
            return new BenchmarkResult(
                backend,
                zeroCopy,
                Math.Max(measuredSpeed, elapsedSpeed));
        }
        finally
        {
            try { TryKill(process); await process.WaitForExitAsync(CancellationToken.None); }
            finally { activeProcesses.TryRemove(process.Id, out _); }
        }
    }

    private static void AddFastEncoderOptions(
        System.Collections.ObjectModel.Collection<string> arguments,
        HardwareEncoderBackend backend,
        string codec)
    {
        switch (backend)
        {
            case HardwareEncoderBackend.NvidiaNvenc:
                arguments.Add("-preset");
                arguments.Add("p1");
                arguments.Add("-rc-lookahead");
                arguments.Add("0");
                break;
            case HardwareEncoderBackend.AmdAmf:
                arguments.Add("-usage");
                arguments.Add("transcoding");
                arguments.Add("-quality");
                arguments.Add("speed");
                break;
            case HardwareEncoderBackend.IntelQuickSync:
                arguments.Add("-preset");
                arguments.Add("veryfast");
                arguments.Add("-async_depth");
                arguments.Add("24");
                if (ConversionService.SupportsQuickSyncLookAhead(codec))
                {
                    arguments.Add("-look_ahead");
                    arguments.Add("false");
                }
                break;
        }
    }

    private PerformanceAutopilotPlan? LoadCachedPlan()
    {
        lock (cacheLock)
        {
            if (cachedPlan is not null)
            {
                return cachedPlan;
            }
        }

        try
        {
            var loaded = File.Exists(profilePath)
                ? JsonSerializer.Deserialize<PerformanceAutopilotPlan>(
                    File.ReadAllText(profilePath),
                    JsonOptions)
                : null;
            if (loaded != null && (string.IsNullOrWhiteSpace(loaded.HardwareFingerprint)
                || string.IsNullOrWhiteSpace(loaded.Codec) || string.IsNullOrWhiteSpace(loaded.Encoder)
                || !Enum.IsDefined(loaded.Backend) || loaded.Backend == HardwareEncoderBackend.Cpu
                || loaded.ParallelJobs is < 1 or > 4 || !double.IsFinite(loaded.MeasuredSpeed) || loaded.MeasuredSpeed <= 0))
                return null;
            lock (cacheLock)
            {
                cachedPlan = loaded;
            }
            return loaded;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void SaveCachedPlan(PerformanceAutopilotPlan plan)
    {
        lock (cacheLock)
        {
            cachedPlan = plan;
        }
        string? temporaryPath = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(profilePath)!);
            temporaryPath = profilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(plan, JsonOptions));
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Move(temporaryPath, profilePath, overwrite: true);
                    break;
                }
                catch (IOException) when (attempt < 4)
                {
                    Thread.Sleep(30);
                }
            }
        }
        catch (IOException)
        {
            // The in-memory plan remains valid for the current conversion.
        }
        catch (UnauthorizedAccessException)
        {
            // A locked profile must not block conversion.
        }
        finally
        {
            if (temporaryPath != null)
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public void Invalidate(HardwareEncoderBackend backend, string codec)
    {
        lock (cacheLock)
        {
            if (cachedPlan is not { } plan
                || plan.Backend != backend
                || !plan.Codec.Equals(codec, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            cachedPlan = null;
        }

        try
        {
            if (File.Exists(profilePath))
            {
                File.Delete(profilePath);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private string BuildHardwareFingerprint() =>
        string.Join(
            "|",
            context.Hardware.AvailableEncoders
                .Select(item => $"{item.Backend}:{item.AdapterName}")
                .Append($"CPU:{Environment.ProcessorCount}"));

    private static int RecommendParallelJobs(HardwareEncoderBackend backend, double speed)
    {
        var baseline = backend switch
        {
            HardwareEncoderBackend.IntelQuickSync => 3,
            HardwareEncoderBackend.NvidiaNvenc => 3,
            HardwareEncoderBackend.AmdAmf => 3,
            _ => 1
        };
        if (speed < 1.5)
        {
            baseline = Math.Min(baseline, 2);
        }
        return Math.Clamp(baseline, 1, Math.Min(4, Environment.ProcessorCount));
    }

    private static double ParseSpeed(string value)
    {
        var normalized = value.Trim().TrimEnd('x', '×');
        return double.TryParse(
            normalized,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var speed) && double.IsFinite(speed)
            ? Math.Max(0, speed)
            : 0;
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
        }
    }

    private sealed record BenchmarkResult(
        HardwareEncoderBackend Backend,
        bool ZeroCopy,
        double Speed);
}
