using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Apriconverter.Core.Processing;

public sealed record ConversionProgress(
    string SourcePath,
    string FileName,
    double Percent,
    double FilePercent,
    string Stage,
    TimeSpan? TimeRemaining,
    string Speed,
    string Encoder,
    string? OutputPath = null);

public sealed record ConversionResult(
    string SourcePath,
    string OutputPath,
    long OutputBytes,
    bool UsedGpu,
    string Encoder,
    bool WasRemuxed = false);

public sealed class ConversionBatchBusyException : InvalidOperationException
{
    public ConversionBatchBusyException()
        : base("Another conversion or compression batch is already running.")
    {
    }
}

public sealed class ConversionBatchCanceledException : OperationCanceledException
{
    public ConversionBatchCanceledException(
        IReadOnlyList<ConversionResult> completedResults,
        IReadOnlyList<string> incompleteOutputPaths,
        CancellationToken cancellationToken)
        : base("Conversion was cancelled.", cancellationToken)
    {
        CompletedResults = completedResults;
        IncompleteOutputPaths = incompleteOutputPaths;
    }

    public IReadOnlyList<ConversionResult> CompletedResults { get; }
    public IReadOnlyList<string> IncompleteOutputPaths { get; }
}

public sealed class ConversionBatchFailedException : Exception
{
    public ConversionBatchFailedException(
        string message,
        IReadOnlyList<ConversionResult> completedResults,
        IReadOnlyList<string> incompleteOutputPaths,
        Exception innerException)
        : base(message, innerException)
    {
        CompletedResults = completedResults;
        IncompleteOutputPaths = incompleteOutputPaths;
    }

    public IReadOnlyList<ConversionResult> CompletedResults { get; }
    public IReadOnlyList<string> IncompleteOutputPaths { get; }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001",
    Justification = "The process-wide cancellation source shares the application lifetime.")]
public sealed class ConversionService(ProcessingContext context)
{
    public const string FinalizingOutputStage = "Finalizing mobile-compatible file";

    private readonly ConcurrentDictionary<int, Process> activeProcesses = new();
    private readonly CancellationTokenSource shutdownCancellation = new();
    private readonly SemaphoreSlim batchGate = new(1, 1);
    private readonly object pauseLock = new();
    private bool isPaused;

    public bool HasActiveJobs => batchGate.CurrentCount == 0 || !activeProcesses.IsEmpty;
    public bool IsPaused
    {
        get
        {
            lock (pauseLock)
            {
                return isPaused;
            }
        }
    }

    public async Task<IReadOnlyList<ConversionResult>> ConvertAsync(
        IReadOnlyList<MediaFileItem> files,
        ConversionSettings settings,
        string outputFolder,
        IProgress<ConversionProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(settings);
        if (!await batchGate.WaitAsync(0, cancellationToken))
        {
            throw new ConversionBatchBusyException();
        }

        try
        {
            return await ConvertCoreAsync(
                files,
                settings,
                outputFolder,
                progress,
                cancellationToken);
        }
        finally
        {
            batchGate.Release();
        }
    }

    private async Task<IReadOnlyList<ConversionResult>> ConvertCoreAsync(
        IReadOnlyList<MediaFileItem> files,
        ConversionSettings settings,
        string outputFolder,
        IProgress<ConversionProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var serviceCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            shutdownCancellation.Token);
        var serviceToken = serviceCancellation.Token;
        settings = SnapshotAndValidateSettings(settings);
        if (string.IsNullOrWhiteSpace(outputFolder)
            || !Path.IsPathFullyQualified(outputFolder))
        {
            throw new ArgumentException("Choose a fully qualified output folder.", nameof(outputFolder));
        }
        outputFolder = Path.GetFullPath(outputFolder);

        // Longest-processing-time first keeps parallel hardware sessions balanced
        // and avoids one long file becoming the tail of a large batch.
        var selectedFiles = files
            .Where(file => file.IsSelected)
            .OrderByDescending(file => file.DurationSeconds > 0
                ? file.DurationSeconds
                : file.FileSizeBytes / (1024d * 1024d))
            .ToArray();
        if (selectedFiles.Length == 0)
        {
            throw new InvalidOperationException("Select at least one media file.");
        }
        foreach (var file in selectedFiles)
        {
            if (string.IsNullOrWhiteSpace(file.SourcePath) || !File.Exists(file.SourcePath))
            {
                throw new FileNotFoundException($"The source file “{file.Name}” is no longer available.");
            }
            if (IsVideoOutput(settings.OutputFormat)
                && MediaFileItem.IsAudio(file.SourcePath))
            {
                throw new InvalidOperationException(
                    $"“{file.Name}” is audio-only. Choose MP3, AAC, WAV, or FLAC as the output format.");
            }
        }

        var ffmpegPath = ResolveToolPath("ffmpeg.exe");
        var ffprobePath = ResolveToolPath("ffprobe.exe");
        if (!File.Exists(ffmpegPath) || !File.Exists(ffprobePath))
        {
            throw new FileNotFoundException(
                "The bundled FFmpeg tools are missing. Reinstall ApriConverter or restore the ffmpeg\\bin folder.");
        }

        Directory.CreateDirectory(outputFolder);
        var hardwareCandidates = context.Hardware
            .ResolveCandidates(settings.HardwareEncoder)
            .Distinct()
            .ToList();
        PerformanceAutopilotPlan? autopilotPlan = null;
        if (settings.EnablePerformanceAutopilot
            && settings.UseGpuAcceleration
            && IsVideoOutput(settings.OutputFormat)
            && selectedFiles.Any(file => !CanAttemptSmartRemux(file, settings)))
        {
            autopilotPlan = await context.Autopilot.AnalyzeAsync(
                selectedFiles[0].SourcePath,
                settings,
                progress,
                serviceToken);
            if (autopilotPlan is not null && hardwareCandidates.Remove(autopilotPlan.Backend))
            {
                hardwareCandidates.Insert(0, autopilotPlan.Backend);
            }
        }

        var outputPaths = PlanOutputPaths(outputFolder, selectedFiles, settings.OutputFormat);
        var activeOutputPaths = new string?[selectedFiles.Length];
        var results = new ConversionResult?[selectedFiles.Length];
        var fileProgress = new double[selectedFiles.Length];
        var progressLock = new object();
        var unavailablePipelines =
            new ConcurrentDictionary<(HardwareEncoderBackend Backend, bool ZeroCopy), byte>();
        var requestedParallelJobs = autopilotPlan?.ParallelJobs ?? settings.ParallelJobs;
        var parallelJobs = Math.Clamp(requestedParallelJobs, 1, selectedFiles.Length);
        var threadsPerJob = Math.Max(1, settings.CpuThreadCount / parallelJobs);
        using var semaphore = new SemaphoreSlim(parallelJobs);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(serviceToken);
        var operationToken = linkedCancellation.Token;
        Exception? firstFailure = null;

        var jobs = selectedFiles.Select((file, index) => ProcessFileAsync(index, file)).ToArray();
        try
        {
            await Task.WhenAll(jobs);
        }
        catch (Exception) when (
            cancellationToken.IsCancellationRequested
            || shutdownCancellation.IsCancellationRequested)
        {
            var completedResults = results.OfType<ConversionResult>().ToArray();
            var completedPaths = completedResults
                .Select(result => result.OutputPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            throw new ConversionBatchCanceledException(
                completedResults,
                activeOutputPaths.OfType<string>()
                    .Where(path => settings.PreserveIncompleteOutputs && !completedPaths.Contains(path) && File.Exists(path))
                    .ToArray(),
                serviceToken);
        }
        catch (Exception exception)
        {
            await linkedCancellation.CancelAsync();
            var reportedException = firstFailure ?? exception;
            var completedResults = results.OfType<ConversionResult>().ToArray();
            var completedPaths = completedResults
                .Select(result => result.OutputPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            throw new ConversionBatchFailedException(
                reportedException.Message,
                completedResults,
                activeOutputPaths.OfType<string>()
                    .Where(path => settings.PreserveIncompleteOutputs && !completedPaths.Contains(path) && File.Exists(path))
                    .ToArray(),
                reportedException);
        }

        return results.Select(result => result!).ToArray();

        async Task ProcessFileAsync(int index, MediaFileItem file)
        {
            await semaphore.WaitAsync(operationToken);
            string? jobStage = null;
            try
            {
                operationToken.ThrowIfCancellationRequested();
                var plannedPath = outputPaths[index];
                jobStage = Path.Combine(outputFolder, ".apri-job-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(jobStage);
                var outputPath = Path.Combine(jobStage, Path.GetFileName(plannedPath));
                var workingPath = RequiresMobileFinalization(settings)
                    ? CreateLivePreviewPath(outputPath)
                    : outputPath;
                activeOutputPaths[index] = workingPath;
                var duration = file.DurationSeconds > 0
                    ? file.DurationSeconds
                    : await ProbeDurationAsync(ffprobePath, file.SourcePath, operationToken);
                var targetBytes = settings.TargetBytes ?? MediaSizeEstimator.EstimateVideoOutputBytes(
                    file.FileSizeBytes,
                    file.CompressionLevel,
                    duration, settings.AudioTracks * (settings.AudioBitrateKbps ?? 192));
                context.Recovery.Begin(file.Name, workingPath);

                void Report(EncoderProgress update, string stage, string encoder)
                {
                    double overall;
                    lock (progressLock)
                    {
                        fileProgress[index] = Math.Clamp(update.Percent, 0, 100);
                        overall = fileProgress.Average();
                    }

                    progress?.Report(new ConversionProgress(
                        file.SourcePath,
                        file.Name,
                        overall,
                        update.Percent,
                        stage,
                        update.TimeRemaining,
                        update.Speed,
                        encoder,
                        stage.Equals("Completed", StringComparison.OrdinalIgnoreCase)
                        || stage.Equals("Verifying output", StringComparison.OrdinalIgnoreCase)
                            ? results[index]?.OutputPath ?? outputPath
                            : workingPath));
                }

                Report(new(0, null, "—"), "Preparing", "Detecting encoder");
                var selectedBackend = HardwareEncoderBackend.Cpu;
                var selectedZeroCopy = false;
                var wasRemuxed = false;
                ProcessResult? processResult = null;

                if (CanAttemptSmartRemux(file, settings))
                {
                    var sourceCodec = await ProbeVideoCodecAsync(
                        ffprobePath,
                        file.SourcePath,
                        operationToken);
                    if (IsCodecCompatibleWithContainer(sourceCodec, settings.OutputFormat)
                        && SourceCodecMatchesRequested(sourceCodec, settings.Codec))
                    {
                        const string remuxEncoder = "Smart Remux · stream copy";
                        Report(new(0, null, "—"), "Starting SuperSpeed remux", remuxEncoder);
                        processResult = await RunRemuxAsync(
                            ffmpegPath,
                            file.SourcePath,
                            workingPath,
                            settings,
                            duration,
                            targetBytes,
                            update => Report(update, "SuperSpeed remux", remuxEncoder),
                            operationToken);
                        if (processResult.ExitCode == 0)
                        {
                            wasRemuxed = true;
                        }
                        else
                        {
                            DeletePartialOutput(workingPath);
                            processResult = null;
                            Report(
                                new(0, null, "—"),
                                "Remux unavailable · switching to encoded conversion",
                                "Automatic fallback");
                        }
                    }
                }

                if (!wasRemuxed
                    && settings.UseGpuAcceleration
                    && IsVideoOutput(settings.OutputFormat))
                {
                    foreach (var backend in hardwareCandidates)
                    {
                        var zeroCopyOrder = settings.ToneMapHdr
                            ? new[] { false }
                            : autopilotPlan?.Backend == backend
                                ? new[] { autopilotPlan.PreferZeroCopy, !autopilotPlan.PreferZeroCopy }
                                : new[] { true, false };
                        foreach (var zeroCopy in zeroCopyOrder)
                        {
                            if (unavailablePipelines.ContainsKey((backend, zeroCopy)))
                            {
                                continue;
                            }

                            var encoder = DescribeEncoder(backend, settings.Codec, zeroCopy);
                            var startStage = zeroCopy
                                ? $"Starting zero-copy {encoder}"
                                : $"Starting {encoder} with CPU decode";
                            Report(new(0, null, "—"), startStage, encoder);
                            processResult = await RunFfmpegAsync(
                                ffmpegPath,
                                file.SourcePath,
                                workingPath,
                                settings,
                                threadsPerJob,
                                duration,
                                targetBytes,
                                backend,
                                zeroCopy,
                                update => Report(update, $"Encoding with {encoder}", encoder),
                                operationToken);

                            if (processResult.ExitCode == 0)
                            {
                                selectedBackend = backend;
                                selectedZeroCopy = zeroCopy;
                                break;
                            }

                            DeletePartialOutput(workingPath);
                            if (IsHardwarePipelineFailure(processResult.StandardError))
                            {
                                unavailablePipelines.TryAdd((backend, zeroCopy), 0);
                            }
                            var fallbackStage = zeroCopy
                                ? $"{encoder} unavailable — retrying GPU encode with CPU decode"
                                : $"{encoder} unavailable — trying another encoder";
                            Report(new(0, null, "—"), fallbackStage, encoder);
                        }

                        if (processResult?.ExitCode == 0)
                        {
                            break;
                        }
                        if (autopilotPlan?.Backend == backend
                            && unavailablePipelines.ContainsKey((backend, true))
                            && unavailablePipelines.ContainsKey((backend, false)))
                        {
                            context.Autopilot.Invalidate(backend, settings.Codec);
                        }
                    }
                }

                if (!wasRemuxed && (processResult is null || processResult.ExitCode != 0))
                {
                    const string cpuEncoder = "CPU software encoder";
                    processResult = await RunFfmpegAsync(
                        ffmpegPath,
                        file.SourcePath,
                        workingPath,
                        settings,
                        threadsPerJob,
                        duration,
                        targetBytes,
                        HardwareEncoderBackend.Cpu,
                        false,
                        update => Report(update, "Encoding with CPU", cpuEncoder),
                        operationToken);
                    selectedBackend = HardwareEncoderBackend.Cpu;
                }

                if (processResult is null || processResult.ExitCode != 0)
                {
                    var partialPath = settings.PreserveIncompleteOutputs ? PreservePartialOutput(workingPath) : null;
                    context.Recovery.Complete(workingPath);
                    if (partialPath is not null)
                    {
                        activeOutputPaths[index] = partialPath;
                        context.Recovery.Begin(file.Name, partialPath);
                    }
                    var partialMessage = partialPath is null
                        ? string.Empty
                        : $" The converted portion was kept at: {partialPath}";
                    throw new InvalidOperationException(
                        BuildFfmpegError(file.Name, processResult?.StandardError ?? string.Empty) + partialMessage);
                }

                if (!string.Equals(workingPath, outputPath, StringComparison.OrdinalIgnoreCase))
                {
                    Report(
                        new(99.7, TimeSpan.Zero, "—"),
                        FinalizingOutputStage,
                        wasRemuxed
                            ? "Smart Remux · mobile-compatible MP4"
                            : DescribeEncoder(selectedBackend, settings.Codec, selectedZeroCopy));
                    ProcessResult finalizationResult;
                    try
                    {
                        finalizationResult = await FinalizeMobileContainerAsync(
                            ffmpegPath,
                            workingPath,
                            outputPath,
                            settings,
                            operationToken);
                    }
                    catch
                    {
                        DeletePartialOutput(outputPath);
                        throw;
                    }

                    if (finalizationResult.ExitCode != 0)
                    {
                        DeletePartialOutput(outputPath);
                        var partialPath = settings.PreserveIncompleteOutputs ? PreservePartialOutput(workingPath) : null;
                        context.Recovery.Complete(workingPath);
                        if (partialPath is not null)
                        {
                            activeOutputPaths[index] = partialPath;
                            context.Recovery.Begin(file.Name, partialPath);
                        }
                        var partialMessage = partialPath is null
                            ? string.Empty
                            : $" The converted portion was kept at: {partialPath}";
                        throw new InvalidOperationException(
                            BuildFfmpegError(file.Name, finalizationResult.StandardError) + partialMessage);
                    }

                    await DeleteFileWithRetryAsync(workingPath);
                    context.Recovery.Complete(workingPath);
                    activeOutputPaths[index] = outputPath;
                }

                if (settings.VerifyOutput && IsVideoOutput(settings.OutputFormat) && duration > 0)
                {
                    Report(
                        new(99.7, TimeSpan.Zero, "—"),
                        "Verifying output",
                        wasRemuxed
                            ? "Smart Remux · stream copy"
                            : DescribeEncoder(selectedBackend, settings.Codec, selectedZeroCopy));
                    var outputDuration = await ProbeDurationAsync(ffprobePath, outputPath, operationToken);
                    var durationTolerance = Math.Max(1, duration * 0.02);
                    if (outputDuration <= 0 || outputDuration + durationTolerance < duration)
                    {
                        throw new InvalidOperationException($"The output for “{file.Name}” could not be verified.");
                    }
                }

                if (settings.ValidateBeforePublication && IsVideoOutput(settings.OutputFormat) && settings.OutputFormat is "MP4" or "MOV") {
                    var validator = new MediaEngine(context.ToolsDirectory, resources: new(threadsPerJob, settings.ProcessPriority));
                    var input = await validator.ProbeAsync(file.SourcePath, operationToken);
                    await validator.ValidateMp4Async(outputPath, duration, operationToken, Math.Max(0, input.VideoStart - settings.TrimStart),
                        requireH264: ResolveEncoderName(HardwareEncoderBackend.Cpu, settings.Codec) == "libx264");
                }

                var outputInfo = new FileInfo(outputPath);
                if (!outputInfo.Exists || outputInfo.Length == 0)
                {
                    throw new InvalidOperationException($"FFmpeg did not create a valid output for “{file.Name}”.");
                }
                var outputBytes = outputInfo.Length;
                var finalEncoder = wasRemuxed
                    ? "Smart Remux · stream copy"
                    : DescribeEncoder(selectedBackend, settings.Codec, selectedZeroCopy);
                operationToken.ThrowIfCancellationRequested();
                var publishedPath = PublishOutput(outputPath, plannedPath, operationToken);
                activeOutputPaths[index] = publishedPath;
                results[index] = new ConversionResult(
                    file.SourcePath,
                    publishedPath,
                    outputBytes,
                    selectedBackend != HardwareEncoderBackend.Cpu,
                    finalEncoder,
                    wasRemuxed);
                context.Recovery.Complete(outputPath);
                Report(new(100, TimeSpan.Zero, "—"), "Completed", finalEncoder);
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref firstFailure, exception, null);
                await linkedCancellation.CancelAsync();
                throw;
            }
            finally
            {
                if (jobStage != null) {
                    try {
                        // Direct callers keep recovery files; adapters own cleanup and opt out.
                        foreach (var path in Directory.EnumerateFiles(jobStage)) {
                            if (settings.PreserveIncompleteOutputs && string.Equals(path, activeOutputPaths[index], StringComparison.OrdinalIgnoreCase)) continue;
                            DeletePartialOutput(path); context.Recovery.Complete(path);
                        }
                        Directory.Delete(jobStage, false);
                    } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
                semaphore.Release();
            }
        }
    }

    private static string PublishOutput(string stagedPath, string plannedPath, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(plannedPath)!;
        var stem = Path.GetFileNameWithoutExtension(plannedPath);
        var extension = Path.GetExtension(plannedPath);
        var destination = plannedPath;
        for (var suffix = 2; ; suffix++) {
            token.ThrowIfCancellationRequested();
            try { File.Move(stagedPath, destination, false); return destination; }
            catch (IOException) when (File.Exists(destination) || Directory.Exists(destination)) {
                destination = OutputNames.Combine(directory, stem, "_" + suffix.ToString(CultureInfo.InvariantCulture), extension);
            }
        }
    }

    public void CancelAll()
    {
        ResumeAll();
        shutdownCancellation.Cancel();
        foreach (var process in activeProcesses.Values)
        {
            TryKill(process);
        }
    }

    public void PauseAll()
    {
        lock (pauseLock)
        {
            isPaused = true;
            foreach (var process in activeProcesses.Values)
            {
                TrySuspend(process);
            }
        }
    }

    public void ResumeAll()
    {
        lock (pauseLock)
        {
            if (!isPaused)
            {
                return;
            }

            isPaused = false;
            foreach (var process in activeProcesses.Values)
            {
                TryResume(process);
            }
        }
    }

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

    private static void AddConversionArguments(
        Collection<string> arguments,
        string inputPath,
        string outputPath,
        ConversionSettings settings,
        int threadCount,
        double durationSeconds,
        long targetBytes,
        HardwareEncoderBackend backend,
        bool useHardwareDecode)
    {
        arguments.Add("-hide_banner");
        arguments.Add("-loglevel");
        arguments.Add("error");
        arguments.Add("-y"); arguments.Add("-nostdin");
        arguments.Add("-threads");
        arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        arguments.Add("-filter_threads");
        arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        AddHardwareDecodeArguments(arguments, backend, useHardwareDecode);
        if (settings.TrimStart > 0) { arguments.Add("-ss"); arguments.Add(settings.TrimStart.ToString(CultureInfo.InvariantCulture)); }
        arguments.Add("-i");
        arguments.Add(inputPath);
        if (settings.TrimDuration is double clip) { arguments.Add("-t"); arguments.Add(clip.ToString(CultureInfo.InvariantCulture)); }
        arguments.Add("-threads"); arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
        // Disable global/stream metadata only. An unqualified negative map also removes
        // chapter titles, causing FFmpeg to emit a dangling QuickTime chapter reference.
        arguments.Add("-map_metadata:g"); arguments.Add("-1:g");
        arguments.Add("-map_metadata:s"); arguments.Add("-1:s");
        if (IsVideoOutput(settings.OutputFormat)) { arguments.Add("-map"); arguments.Add("0:V:0"); }
        EncodeRules.AddAudioMappingArguments(arguments, IsVideoOutput(settings.OutputFormat), settings.AudioTrack, settings.MuteAudio, settings.AudioSelection);
        if (settings.AudioChannels is int channels) { arguments.Add("-ac"); arguments.Add(channels.ToString(CultureInfo.InvariantCulture)); }
        arguments.Add("-sn");

        if (!IsVideoOutput(settings.OutputFormat))
        {
            arguments.Add("-vn");
            arguments.Add("-c:a");
            switch (settings.OutputFormat.ToUpperInvariant())
            {
                case "AAC":
                    arguments.Add("aac");
                    arguments.Add("-b:a");
                    arguments.Add((settings.AudioBitrateKbps ?? 256).ToString(CultureInfo.InvariantCulture) + "k");
                    break;
                case "WAV":
                    arguments.Add("pcm_s16le");
                    break;
                case "FLAC":
                    arguments.Add("flac");
                    break;
                default:
                    arguments.Add("libmp3lame");
                    arguments.Add("-b:a");
                    arguments.Add((settings.AudioBitrateKbps ?? 192).ToString(CultureInfo.InvariantCulture) + "k");
                    break;
            }
        }
        else
        {
            AddVideoCodecArguments(
                arguments,
                settings,
                threadCount,
                durationSeconds,
                targetBytes,
                backend);
            // AVI does not carry the presentation timestamps needed for reordered H.264 frames.
            // Disable B-frames so the beginning remains decodable/seekable, including short clips.
            if(settings.OutputFormat.Equals("AVI",StringComparison.OrdinalIgnoreCase)) { arguments.Add("-bf"); arguments.Add("0"); }
            AddResolutionArguments(arguments, settings, backend, useHardwareDecode);
            if (settings.PreserveHdr10) Hdr10Policy.AddColorArguments(arguments);
            if (settings.ToneMapHdr)
            {
                EncodeRules.AddSdrColorMetadataArguments(arguments);
            }
            AddFrameRateArguments(arguments, settings.FrameRate);
            arguments.Add("-c:a");
            arguments.Add(settings.OutputFormat.Equals("AVI", StringComparison.OrdinalIgnoreCase)
                ? "libmp3lame"
                : "aac");
            arguments.Add("-b:a");
            arguments.Add((settings.AudioBitrateKbps ?? 192).ToString(CultureInfo.InvariantCulture) + "k");

            if (settings.OutputFormat.Equals("MP4", StringComparison.OrdinalIgnoreCase)
                || settings.OutputFormat.Equals("MOV", StringComparison.OrdinalIgnoreCase))
            {
                arguments.Add("-movflags");
                arguments.Add(ResolveMovFlags(settings));
            }
        }

        var audioOptions = new EncodeOptions(Path.GetTempPath(), Format: settings.OutputFormat.ToUpperInvariant() switch { "MKV" => 4, "MOV" => 5, "AVI" => 6, "AAC" => 8, "WAV" => 9, "FLAC" => 10, "MP3" => 7, _ => 0 }, AudioTrack: settings.AudioTrack, MuteAudio: settings.MuteAudio, AudioSelection: settings.AudioSelection, PrimaryAudioTrack: settings.PrimaryAudioTrack);
        EncodeRules.AddAudioMetadataArguments(arguments, new MediaInfo(inputPath, durationSeconds, 0, 0, 0, "", "", settings.AudioTracks, 0, false) { AudioStreams = settings.AudioMetadata }, audioOptions);
        arguments.Add("-progress");
        arguments.Add("pipe:1");
        arguments.Add("-stats_period");
        arguments.Add("0.5");
        arguments.Add("-nostats");
        arguments.Add(outputPath);
    }

    private static void AddVideoCodecArguments(
        Collection<string> arguments,
        ConversionSettings settings,
        int threadCount,
        double durationSeconds,
        long targetBytes,
        HardwareEncoderBackend backend)
    {
        var targetVideoKbps = ParseBitrate(settings.Bitrate)
                              ?? EncodeRules.CalculateTargetVideoKbps(targetBytes, durationSeconds, settings.AudioTracks, settings.AudioBitrateKbps ?? 192);
        if (settings.Quality is int quality && backend == HardwareEncoderBackend.Cpu)
        {
            var encoder = ResolveEncoderName(backend, settings.Codec);
            arguments.Add("-c:v"); arguments.Add(encoder);
            arguments.Add("-crf"); arguments.Add(Math.Clamp(quality, 0, 51).ToString(CultureInfo.InvariantCulture));
            if (encoder == "libaom-av1") { arguments.Add("-b:v"); arguments.Add("0"); arguments.Add("-cpu-used"); arguments.Add("8"); }
            else { arguments.Add("-preset"); arguments.Add(settings.EncodingPreset switch { "Turbo" => "ultrafast", "Maximum speed" => "veryfast", "Best quality" => "slow", _ => "medium" }); }
            arguments.Add("-pix_fmt"); arguments.Add(settings.PreserveHdr10 ? "yuv420p10le" : "yuv420p");
            if (encoder == "libx265") { arguments.Add("-x265-params"); arguments.Add($"pools={threadCount}:frame-threads=1" + (settings.PreserveHdr10 ? Hdr10Policy.X265Parameters(settings.Hdr10) : "")); }
            if (encoder == "libx265" && settings.OutputFormat is "MP4" or "MOV") { arguments.Add("-tag:v"); arguments.Add("hvc1"); }
            return;
        }
        arguments.Add("-c:v");
        arguments.Add(ResolveEncoderName(backend, settings.Codec));

        switch (backend)
        {
            case HardwareEncoderBackend.NvidiaNvenc:
                arguments.Add("-preset");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "p7",
                    "Balanced" => "p5",
                    "Turbo" => "p1",
                    _ => "p3"
                });
                if (settings.EncodingPreset == "Turbo")
                {
                    arguments.Add("-rc-lookahead");
                    arguments.Add("0");
                    arguments.Add("-surfaces");
                    arguments.Add("32");
                    arguments.Add("-bf");
                    arguments.Add("0");
                }
                arguments.Add("-rc");
                arguments.Add("cbr");
                arguments.Add("-cbr_padding");
                arguments.Add("true");
                AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                break;

            case HardwareEncoderBackend.AmdAmf:
                arguments.Add("-usage");
                arguments.Add("transcoding");
                arguments.Add("-quality");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "quality",
                    "Balanced" => "balanced",
                    _ => "speed"
                });
                if (settings.EncodingPreset == "Turbo")
                {
                    arguments.Add("-preencode");
                    arguments.Add("false");
                    arguments.Add("-async_depth");
                    arguments.Add("32");
                    arguments.Add("-high_motion_quality_boost_enable");
                    arguments.Add("false");
                    if (!settings.Codec.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                    {
                        arguments.Add("-vbaq");
                        arguments.Add("false");
                    }
                }
                arguments.Add("-rc");
                arguments.Add("cbr");
                arguments.Add("-filler_data");
                arguments.Add("true");
                AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                break;

            case HardwareEncoderBackend.IntelQuickSync:
                arguments.Add("-preset");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "slow",
                    "Balanced" => "medium",
                    _ => "veryfast"
                });
                arguments.Add("-async_depth");
                arguments.Add(settings.EncodingPreset switch
                {
                    "Best quality" => "8",
                    "Balanced" => "12",
                    "Turbo" => "32",
                    _ => "24"
                });
                if (SupportsQuickSyncLookAhead(settings.Codec))
                {
                    // The bundled FFmpeg exposes look_ahead only for h264_qsv.
                    // Passing it to hevc_qsv or av1_qsv rejects the GPU pipeline.
                    arguments.Add("-look_ahead");
                    arguments.Add("false");
                }
                arguments.Add("-extbrc");
                arguments.Add("0");
                arguments.Add("-adaptive_i");
                arguments.Add("0");
                arguments.Add("-adaptive_b");
                arguments.Add("0");
                arguments.Add("-b_strategy");
                arguments.Add("0");
                if (!settings.Codec.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                {
                    arguments.Add("-scenario");
                    arguments.Add("archive");
                }
                if (settings.EncodingPreset == "Turbo")
                {
                    arguments.Add("-bf");
                    arguments.Add("0");
                }
                AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                break;

            default:
                arguments.Add("-threads");
                arguments.Add(threadCount.ToString(CultureInfo.InvariantCulture));
                if (settings.Codec.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                {
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                    arguments.Add("-cpu-used");
                    arguments.Add(settings.EncodingPreset switch
                    {
                        "Best quality" => "2",
                        "Balanced" => "4",
                        "Turbo" => "8",
                        _ => "6"
                    });
                    arguments.Add("-undershoot-pct");
                    arguments.Add("0");
                    arguments.Add("-overshoot-pct");
                    arguments.Add("0");
                }
                else
                {
                    arguments.Add("-preset");
                    arguments.Add(settings.EncodingPreset switch
                    {
                        "Best quality" => "slow",
                        "Balanced" => "medium",
                        "Turbo" => "ultrafast",
                        _ => "veryfast"
                    });
                    var isH264 = !settings.Codec.Contains("H.265", StringComparison.OrdinalIgnoreCase)
                                 && !settings.Codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase);
                    AddTargetBitrateArguments(arguments, targetVideoKbps, constantRate: true);
                    if (isH264)
                    {
                        // x264 emits filler data in HRD CBR mode, keeping a requested
                        // output-size target much closer even for low-complexity video.
                        arguments.Add("-x264-params");
                        arguments.Add("nal-hrd=cbr:force-cfr=1");
                    }
                    else
                    {
                        arguments.Add("-x265-params");
                        arguments.Add(
                            $"pools={threadCount}:frame-threads=1:strict-cbr=1:vbv-maxrate={targetVideoKbps}:vbv-bufsize={targetVideoKbps * 2}" + (settings.PreserveHdr10 ? Hdr10Policy.X265Parameters(settings.Hdr10) : ""));
                    }
                }
                break;
        }
    }

    private static void AddTargetBitrateArguments(
        Collection<string> arguments,
        int videoKbps,
        bool constantRate)
    {
        arguments.Add("-b:v");
        arguments.Add($"{videoKbps}k");
        if (constantRate)
        {
            arguments.Add("-minrate");
            arguments.Add($"{videoKbps}k");
        }
        arguments.Add("-maxrate");
        arguments.Add($"{(constantRate ? videoKbps : Math.Max(videoKbps, (int)Math.Round(videoKbps * 1.08)))}k");
        arguments.Add("-bufsize");
        arguments.Add($"{videoKbps * 2}k");
    }

    internal static string ResolveEncoderName(HardwareEncoderBackend backend, string codec)
    {
        var isHevc = codec.Contains("H.265", StringComparison.OrdinalIgnoreCase)
                     || codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase);
        var isAv1 = codec.Contains("AV1", StringComparison.OrdinalIgnoreCase);
        return backend switch
        {
            HardwareEncoderBackend.NvidiaNvenc when isAv1 => "av1_nvenc",
            HardwareEncoderBackend.NvidiaNvenc when isHevc => "hevc_nvenc",
            HardwareEncoderBackend.NvidiaNvenc => "h264_nvenc",
            HardwareEncoderBackend.AmdAmf when isAv1 => "av1_amf",
            HardwareEncoderBackend.AmdAmf when isHevc => "hevc_amf",
            HardwareEncoderBackend.AmdAmf => "h264_amf",
            HardwareEncoderBackend.IntelQuickSync when isAv1 => "av1_qsv",
            HardwareEncoderBackend.IntelQuickSync when isHevc => "hevc_qsv",
            HardwareEncoderBackend.IntelQuickSync => "h264_qsv",
            HardwareEncoderBackend.Cpu when isAv1 => "libaom-av1",
            HardwareEncoderBackend.Cpu when isHevc => "libx265",
            _ => "libx264"
        };
    }

    internal static bool SupportsQuickSyncLookAhead(string codec) =>
        !codec.Contains("H.265", StringComparison.OrdinalIgnoreCase)
        && !codec.Contains("HEVC", StringComparison.OrdinalIgnoreCase)
        && !codec.Contains("AV1", StringComparison.OrdinalIgnoreCase);

    private static string DescribeEncoder(
        HardwareEncoderBackend backend,
        string codec,
        bool zeroCopy = false)
    {
        var pipeline = zeroCopy ? " · zero-copy" : string.Empty;
        return backend switch
        {
            HardwareEncoderBackend.NvidiaNvenc =>
                $"NVIDIA NVENC ({ResolveEncoderName(backend, codec)}){pipeline}",
            HardwareEncoderBackend.AmdAmf =>
                $"AMD AMF ({ResolveEncoderName(backend, codec)}){pipeline}",
            HardwareEncoderBackend.IntelQuickSync =>
                $"Intel Quick Sync ({ResolveEncoderName(backend, codec)}){pipeline}",
            _ => $"CPU ({ResolveEncoderName(backend, codec)})"
        };
    }

    private static void AddResolutionArguments(
        Collection<string> arguments,
        ConversionSettings settings,
        HardwareEncoderBackend backend,
        bool useHardwareDecode)
    {
        var dimensions = EncodeRules.ResolveScaleDimensions(settings.Resolution);

        if (!useHardwareDecode)
        {
            arguments.Add("-vf");
            var scale = EncodeRules.BuildScaleFilter(dimensions);
            if (settings.PreserveHdr10) scale += ",format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc:range=limited";
            arguments.Add(EncodeRules.BuildVideoFilterChain(
                settings.SourceColorTransfer,
                settings.SourceColorPrimaries,
                settings.SourceColorSpace,
                settings.SourceColorRange,
                scale,
                settings.ToneMapHdr) + (settings.SubtitleRender==null ? "" : ","+SubtitleRenderContext.Filter));
            return;
        }

        if (dimensions is null)
        {
            return;
        }

        arguments.Add("-vf");
        arguments.Add(backend switch
        {
            HardwareEncoderBackend.AmdAmf =>
                $"vpp_amf=w={dimensions.Split(':')[0]}:h={dimensions.Split(':')[1]}:force_original_aspect_ratio=decrease:force_divisible_by=2",
            HardwareEncoderBackend.NvidiaNvenc =>
                $"scale_cuda=w={dimensions.Split(':')[0]}:h={dimensions.Split(':')[1]}:force_original_aspect_ratio=decrease:force_divisible_by=2",
            HardwareEncoderBackend.IntelQuickSync =>
                $"scale_qsv=w={dimensions.Split(':')[0]}:h=-2",
            _ => EncodeRules.BuildScaleFilter(dimensions)
        });
    }

    internal static void AddHardwareDecodeArguments(
        Collection<string> arguments,
        HardwareEncoderBackend backend,
        bool useHardwareDecode)
    {
        if (!useHardwareDecode)
        {
            return;
        }

        switch (backend)
        {
            case HardwareEncoderBackend.AmdAmf:
                arguments.Add("-init_hw_device");
                arguments.Add("d3d11va=amd:,vendor_id=0x1002");
                arguments.Add("-hwaccel");
                arguments.Add("d3d11va");
                arguments.Add("-hwaccel_device");
                arguments.Add("amd");
                arguments.Add("-hwaccel_output_format");
                arguments.Add("d3d11");
                break;
            case HardwareEncoderBackend.NvidiaNvenc:
                arguments.Add("-hwaccel");
                arguments.Add("cuda");
                arguments.Add("-hwaccel_output_format");
                arguments.Add("cuda");
                break;
            case HardwareEncoderBackend.IntelQuickSync:
                arguments.Add("-hwaccel");
                arguments.Add("qsv");
                arguments.Add("-hwaccel_output_format");
                arguments.Add("qsv");
                arguments.Add("-extra_hw_frames");
                arguments.Add("64");
                break;
        }
    }

    private static void AddFrameRateArguments(Collection<string> arguments, string frameRate)
    {
        var fps = frameRate switch
        {
            var value when value.StartsWith("60", StringComparison.Ordinal) => "60",
            var value when value.StartsWith("30", StringComparison.Ordinal) => "30",
            var value when value.StartsWith("24", StringComparison.Ordinal) => "24",
            _ => null
        };

        if (fps is null)
        {
            arguments.Add("-fps_mode");
            arguments.Add("passthrough");
            return;
        }

        arguments.Add("-r");
        arguments.Add(fps);
    }

    private static string[] PlanOutputPaths(
        string outputFolder,
        IReadOnlyList<MediaFileItem> files,
        string format)
    {
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new string[files.Count];
        for (var index = 0; index < files.Count; index++)
        {
            var extension = NormalizeExtension(format);
            var baseName = Path.GetFileNameWithoutExtension(files[index].Name);
            var suffix = 1;
            string candidate;
            do
            {
                var suffixText = suffix == 1 ? "_converted" : $"_converted_{suffix}";
                candidate = OutputNames.Combine(outputFolder, baseName, suffixText, "." + extension);
                suffix++;
            } while (File.Exists(candidate) || !reserved.Add(candidate));

            paths[index] = candidate;
        }

        return paths;
    }

    private static string NormalizeExtension(string format) =>
        format.Trim().ToLowerInvariant() switch
        {
            "mp4" => "mp4",
            "mkv" => "mkv",
            "mov" => "mov",
            "avi" => "avi",
            "mp3" => "mp3",
            "aac" => "aac",
            "wav" => "wav",
            "flac" => "flac",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported output format.")
        };

    private static bool RequiresMobileFinalization(ConversionSettings settings) =>
        settings.EnableLivePreview
        && (settings.OutputFormat.Equals("MP4", StringComparison.OrdinalIgnoreCase)
            || settings.OutputFormat.Equals("MOV", StringComparison.OrdinalIgnoreCase));

    private static string ResolveMovFlags(ConversionSettings settings) =>
        settings.EnableLivePreview
            ? "+frag_keyframe+empty_moov+default_base_moof"
            : "+faststart+disable_chpl";

    private static string CreateLivePreviewPath(string outputPath)
    {
        var directory = Path.GetDirectoryName(outputPath)
                        ?? throw new ArgumentException("The output path has no directory.", nameof(outputPath));
        var extension = Path.GetExtension(outputPath);
        var baseName = Path.GetFileNameWithoutExtension(outputPath);
        var candidate = OutputNames.Combine(directory, baseName, ".nexaconvert-preview", extension);
        for (var suffix = 2; File.Exists(candidate); suffix++)
        {
            candidate = OutputNames.Combine(directory, baseName, $".nexaconvert-preview-{suffix}", extension);
        }

        return candidate;
    }

    private static bool IsVideoOutput(string format) =>
        !format.Equals("MP3", StringComparison.OrdinalIgnoreCase)
        && !format.Equals("AAC", StringComparison.OrdinalIgnoreCase)
        && !format.Equals("WAV", StringComparison.OrdinalIgnoreCase)
        && !format.Equals("FLAC", StringComparison.OrdinalIgnoreCase);

    private static bool CanAttemptSmartRemux(MediaFileItem file, ConversionSettings settings) =>
        settings.EnableSmartRemux
        && settings.PrimaryAudioTrack == null && settings.AudioTrack == null && !settings.MuteAudio && settings.AudioSelection == null && settings.AudioBitrateKbps == null && settings.AudioChannels == null
        && IsVideoOutput(settings.OutputFormat)
        && file.CompressionLevel <= 0.5
        && settings.TrimStart == 0 && settings.TrimDuration is null
        && settings.Resolution.StartsWith("Same as source", StringComparison.OrdinalIgnoreCase)
        && settings.FrameRate.StartsWith("Same as source", StringComparison.OrdinalIgnoreCase)
        && settings.Bitrate.Equals("Auto", StringComparison.OrdinalIgnoreCase);

    private static bool IsCodecCompatibleWithContainer(string codec, string format)
    {
        if (string.IsNullOrWhiteSpace(codec))
        {
            return false;
        }

        return format.ToUpperInvariant() switch
        {
            "MKV" => codec is "h264" or "hevc" or "av1" or "vp8" or "vp9"
                or "mpeg2video" or "mpeg4",
            "MP4" or "MOV" => codec is "h264" or "hevc" or "av1" or "mpeg4",
            "AVI" => codec is "h264" or "mpeg4" or "mpeg2video" or "mjpeg",
            _ => false
        };
    }

    private static bool SourceCodecMatchesRequested(string sourceCodec, string requestedCodec) =>
        requestedCodec switch
        {
            var value when value.StartsWith("H.264", StringComparison.OrdinalIgnoreCase) =>
                sourceCodec.Equals("h264", StringComparison.OrdinalIgnoreCase),
            var value when value.StartsWith("H.265", StringComparison.OrdinalIgnoreCase)
                           || value.StartsWith("HEVC", StringComparison.OrdinalIgnoreCase) =>
                sourceCodec.Equals("hevc", StringComparison.OrdinalIgnoreCase),
            var value when value.StartsWith("AV1", StringComparison.OrdinalIgnoreCase) =>
                sourceCodec.Equals("av1", StringComparison.OrdinalIgnoreCase),
            _ => false
        };

    private static double ParseSpeed(string value)
    {
        var normalized = value.Trim().TrimEnd('x', '×');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed)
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

        if (durationSeconds > 0 && outputSeconds > 0 && speed > 0)
        {
            return TimeSpan.FromSeconds(Math.Max(0, durationSeconds - outputSeconds) / speed);
        }

        if (percent > 0.5)
        {
            return TimeSpan.FromSeconds(elapsed.TotalSeconds * (100 - percent) / percent);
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

    private static int? ParseBitrate(string bitrate)
    {
        if (string.IsNullOrWhiteSpace(bitrate)
            || bitrate.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var digits = new string(bitrate.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var kbps)
            ? Math.Clamp(kbps, 150, 200_000)
            : null;
    }

    private static ConversionSettings SnapshotAndValidateSettings(ConversionSettings source)
    {
        var audioSelection = EncodeRules.ParseAudioSelection(source.AudioSelection);
        if (source.AudioBitrateKbps is < 32 or > 320 || source.AudioChannels is not (null or 1 or 2)) throw new ArgumentException("Проверьте битрейт и число аудиоканалов.");
        if (!IsVideoOutput(source.OutputFormat) && audioSelection?.Length > 1) throw new ArgumentException("Для аудиоэкспорта выберите одну дорожку.");
        var format = source.OutputFormat.Trim().ToUpperInvariant();
        _ = NormalizeExtension(format);
        var codec = string.IsNullOrWhiteSpace(source.Codec) ? "H.264 (AVC)" : source.Codec;
        if (format == "AVI"
            && !codec.StartsWith("H.264", StringComparison.OrdinalIgnoreCase))
        {
            codec = "H.264 (AVC)";
        }

        return new ConversionSettings
        {
            SubtitleRender = source.SubtitleRender,
            Quality = source.Quality, TargetBytes = source.TargetBytes, TrimStart = source.TrimStart, TrimDuration = source.TrimDuration,
            AudioTracks = IsVideoOutput(format) && source.MuteAudio ? 0 : EncodeRules.ParseAudioSelection(source.AudioSelection)?.Length ?? (source.AudioTrack != null ? 1 : source.AudioTracks),
            AudioTrack = source.AudioTrack, PrimaryAudioTrack = source.PrimaryAudioTrack, MuteAudio = source.MuteAudio,
            AudioSelection = source.AudioSelection, AudioBitrateKbps = source.AudioBitrateKbps, AudioChannels = source.AudioChannels, AudioMetadata = source.AudioMetadata.ToArray(),
            OutputFormat = format,
            Resolution = source.Resolution,
            Codec = codec,
            Bitrate = source.Bitrate,
            FrameRate = source.FrameRate,
            CompressionLevel = Math.Clamp(source.CompressionLevel, 0, 92),
            UseGpuAcceleration = source.UseGpuAcceleration,
            HardwareEncoder = source.HardwareEncoder,
            CpuThreadCount = Math.Clamp(source.CpuThreadCount, 1, Environment.ProcessorCount),
            ProcessPriority = new EncodingResources(1, source.ProcessPriority).Normalize().Priority,
            EncodingPreset = source.EncodingPreset is "Turbo" or "Maximum speed" or "Balanced" or "Best quality"
                ? source.EncodingPreset
                : "Maximum speed",
            ParallelJobs = Math.Clamp(
                source.ParallelJobs,
                1,
                Math.Clamp(Environment.ProcessorCount, 1, 8)),
            VerifyOutput = source.VerifyOutput,
            PreserveIncompleteOutputs = source.PreserveIncompleteOutputs,
            ValidateBeforePublication = source.ValidateBeforePublication,
            EnableLivePreview = source.EnableLivePreview,
            EnableSmartRemux = source.EnableSmartRemux,
            EnablePerformanceAutopilot = source.EnablePerformanceAutopilot,
            ToneMapHdr = source.ToneMapHdr,
            PreserveHdr10 = source.PreserveHdr10, Hdr10 = source.Hdr10,
            SourceColorTransfer = source.SourceColorTransfer,
            SourceColorPrimaries = source.SourceColorPrimaries,
            SourceColorSpace = source.SourceColorSpace,
            SourceColorRange = source.SourceColorRange
        };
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

    public static string? PreservePartialOutput(string outputPath)
    {
        try
        {
            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 64 * 1024)
            {
                return null;
            }

            var directory = Path.GetDirectoryName(outputPath)!;
            var extension = Path.GetExtension(outputPath);
            var baseName = Path.GetFileNameWithoutExtension(outputPath);
            var candidate = OutputNames.Combine(directory, baseName, "_partial", extension);
            for (var suffix = 2; File.Exists(candidate); suffix++)
            {
                candidate = OutputNames.Combine(directory, baseName, $"_partial_{suffix}", extension);
            }

            File.Move(outputPath, candidate);
            return candidate;
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or NotSupportedException)
        {
            try
            {
                return File.Exists(outputPath) ? outputPath : null;
            }
            catch (Exception fallbackException) when (
                fallbackException is IOException
                    or UnauthorizedAccessException
                    or ArgumentException
                    or NotSupportedException)
            {
                return null;
            }
        }
    }

    private static string BuildFfmpegError(string fileName, string standardError)
    {
        var detail = string.IsNullOrWhiteSpace(standardError)
            ? "FFmpeg exited without diagnostic output."
            : standardError.Trim();
        if (detail.Length > 1800)
        {
            detail = detail[^1800..];
        }

        return $"Could not convert “{fileName}”. {detail}";
    }

    private static bool IsHardwarePipelineFailure(string standardError)
    {
        if (string.IsNullOrWhiteSpace(standardError))
        {
            return false;
        }

        string[] markers =
        [
            "hardware device",
            "hwaccel initialisation returned error",
            "device creation failed",
            "no device available",
            "error initializing an internal mfx session",
            "error initializing output stream",
            "error while opening encoder",
            "failed to initialise",
            "function not implemented",
            "impossible to convert between the formats"
        ];
        return markers.Any(marker =>
            standardError.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record ProcessResult(int ExitCode, string StandardError);
    private sealed record EncoderProgress(double Percent, TimeSpan? TimeRemaining, string Speed);
}
