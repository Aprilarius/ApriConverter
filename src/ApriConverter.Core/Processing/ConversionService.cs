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
public sealed partial class ConversionService(ProcessingContext context)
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
                    && IsVideoOutput(settings.OutputFormat)
                    && !IsAnimatedOutput(settings.OutputFormat))
                {
                    var hasResize = EncodeRules.ResolveScaleDimensions(settings.Resolution) is not null;
                    foreach (var backend in hardwareCandidates)
                    {
                        var zeroCopyOrder = settings.ToneMapHdr || (hasResize && backend is HardwareEncoderBackend.IntelQuickSync or HardwareEncoderBackend.AmdAmf)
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

                if (settings.VerifyOutput && IsVideoOutput(settings.OutputFormat) && !IsAnimatedOutput(settings.OutputFormat) && duration > 0)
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
            "gif" => "gif",
            "webp" => "webp",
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

    private static bool IsAnimatedOutput(string format) =>
        format.Equals("GIF", StringComparison.OrdinalIgnoreCase)
        || format.Equals("WEBP", StringComparison.OrdinalIgnoreCase);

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
