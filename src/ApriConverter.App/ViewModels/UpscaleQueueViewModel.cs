using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using ApriConverter.App.Resources;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.App.ViewModels;

/// <summary>Drives the "Апскейл" (Upscale) screen — mirrors DownloadQueueViewModel's shape
/// (Empty/Queue/Progress states, ShowProgressScreen persisting until acknowledged, per-job
/// Cancel, Pause/Resume all, JobFinished -> History) with one addition: an extra "no GPU" state
/// gating everything else, since RealESRGAN has no CPU fallback. Concurrency is hardcoded to 1
/// (RealESRGAN is too GPU-memory-heavy for parallel jobs) and is never configurable from
/// Settings, unlike Convert/Compress/Download.</summary>
public partial class UpscaleQueueViewModel : ObservableObject
{
    private readonly IVideo2xService _video2x;
    private readonly ILogger<UpscaleQueueViewModel> _logger;
    private readonly Dictionary<Guid, CancellationTokenSource> _runningJobs = new();
    private readonly Dictionary<Guid, UpscaleJob> _jobsById = new();
    private const int MaxConcurrency = 1;

    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _isConverting;
    [ObservableProperty] private bool _showProgressScreen;
    [ObservableProperty] private bool _isQueuePaused;
    [ObservableProperty] private double _overallProgressPercent;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private UpscaleMode _selectedMode = UpscaleMode.Multiplier;
    [ObservableProperty] private UpscaleMultiplier _selectedMultiplier = UpscaleMultiplier.X2;
    [ObservableProperty] private UpscaleResolution _selectedResolution = UpscaleResolution.P1080;
    [ObservableProperty] private bool _isGpuAvailable;
    [ObservableProperty] private bool _isBinaryMissing;
    [ObservableProperty] private bool _hasDetectedGpu;

    public ObservableCollection<UpscaleJobItemViewModel> Items { get; } = new();

    public IReadOnlyList<UpscaleResolution> AvailableResolutions { get; } = Enum.GetValues<UpscaleResolution>();

    /// <summary>Raised whenever a job finishes (Completed or Failed), for History to record it —
    /// wired to HistoryViewModel.TrackUpscaleQueue from the same commit this type is introduced
    /// in (Task 6), not retrofitted later the way Download's equivalent event had to be.</summary>
    public event EventHandler<UpscaleJobItemViewModel>? JobFinished;

    /// <summary>Still probing — video2x's own detection (spawning "--list-devices", loading
    /// ~166MB of DLLs and enumerating Vulkan) can take a few seconds on a cold cache. Gates every
    /// other state below so none of them show prematurely off the default-false IsGpuAvailable.</summary>
    public bool ShowCheckingGpu => !HasDetectedGpu;
    public bool ShowNoGpuState => HasDetectedGpu && !IsGpuAvailable;
    public bool ShowEmptyState => HasDetectedGpu && IsGpuAvailable && !HasItems;
    public bool ShowQueueTable => HasDetectedGpu && IsGpuAvailable && HasItems && !ShowProgressScreen;
    public bool ShowProgress => HasDetectedGpu && IsGpuAvailable && ShowProgressScreen;

    /// <summary>The No-GPU screen's message — swapped to the "video2x was not found" text when
    /// the real cause is a missing/quarantined binary rather than an actual lack of a
    /// Vulkan-capable GPU, so the user isn't told to buy a GPU they already have.</summary>
    public string NoGpuMessage => IsBinaryMissing ? Strings.Upscale_NotFoundError : Strings.Upscale_NoGpuMessage;

    partial void OnHasItemsChanged(bool value) => RaiseViewStateChanged();
    partial void OnShowProgressScreenChanged(bool value) => RaiseViewStateChanged();
    partial void OnIsGpuAvailableChanged(bool value) => RaiseViewStateChanged();
    partial void OnHasDetectedGpuChanged(bool value) => RaiseViewStateChanged();
    partial void OnIsBinaryMissingChanged(bool value) => OnPropertyChanged(nameof(NoGpuMessage));

    private void RaiseViewStateChanged()
    {
        OnPropertyChanged(nameof(ShowCheckingGpu));
        OnPropertyChanged(nameof(ShowNoGpuState));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowQueueTable));
        OnPropertyChanged(nameof(ShowProgress));
    }

    public UpscaleQueueViewModel(IVideo2xService video2x, Video2xCapabilities capabilities, ILogger<UpscaleQueueViewModel>? logger = null)
    {
        _video2x = video2x;
        _logger = logger ?? NullLogger<UpscaleQueueViewModel>.Instance;
        Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;

        IsGpuAvailable = capabilities.IsAvailable;
        IsBinaryMissing = capabilities.IsBinaryMissing;
        HasDetectedGpu = capabilities.HasDetected;
        capabilities.Detected += (_, _) =>
        {
            IsGpuAvailable = capabilities.IsAvailable;
            IsBinaryMissing = capabilities.IsBinaryMissing;
            HasDetectedGpu = capabilities.HasDetected;
        };
    }

    [RelayCommand]
    public async Task AddFileAsync(string filePath)
    {
        // Guard against queueing a job that is guaranteed to fail: the file picker verifies
        // existence at selection time, but the file can vanish (deleted/ejected/unmounted)
        // between the dialog closing and this call, and any future non-dialog caller (e.g. a
        // drag-and-drop route added later) can't be assumed to have checked at all. Without
        // this, the job would sit in the queue until StartQueueAsync spawns video2x, which
        // would fail immediately with a raw video2x error instead of never having been queued.
        if (!File.Exists(filePath))
        {
            _logger.LogWarning("Upscale.AddFileAsync: source file does not exist, skipping: {File}", filePath);
            return;
        }

        var extension = ".mp4"; // always .mp4 — see the Global Constraints note on why the
                                 // source's own container can't just be reused (libx264 isn't
                                 // valid in every container this app's file picker accepts).
        var outputPath = BuildOutputPath(filePath, extension);
        var job = new UpscaleJob
        {
            SourceFilePath = filePath,
            Mode = SelectedMode,
            Multiplier = SelectedMultiplier,
            Resolution = SelectedResolution,
            OutputFilePath = outputPath
        };
        _jobsById[job.Id] = job;
        Items.Add(new UpscaleJobItemViewModel(job));
        await Task.CompletedTask;
    }

    private static readonly Regex InvalidFileNameChars = InvalidFileNameCharsRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"[<>:""/\\|?*\x00-\x1F]")]
    private static partial Regex InvalidFileNameCharsRegex();

    /// <summary>Same collision-avoidance discipline as QueueViewModel.BuildOutputPath and
    /// DownloadQueueViewModel.BuildOutputPath — never a path already occupied on disk or already
    /// claimed by another queued job, and (matching QueueViewModel.IsOutputPathTaken) never the
    /// source path itself. The "_upscaled" suffix already makes that collision impossible today
    /// by construction, but the explicit check is belt-and-suspenders against a future change to
    /// the naming scheme, and keeps this method consistent with the same guarantee Convert's
    /// RunJobAsync relies on before its own delete-original / cancellation cleanup.</summary>
    private string BuildOutputPath(string sourceFilePath, string extension)
    {
        var fileName = Path.GetFileNameWithoutExtension(sourceFilePath);
        var safeName = InvalidFileNameChars.Replace(fileName, "_").Trim();
        if (safeName.Length == 0) safeName = "video";

        var sourceFullPath = SafeFullPath(sourceFilePath);
        var suffix = string.Empty;
        for (var attempt = 0; ; attempt++)
        {
            var candidate = Path.Combine(OutputFolder, $"{safeName}_upscaled{suffix}{extension}");
            var candidateFullPath = SafeFullPath(candidate);
            var isTaken = string.Equals(candidateFullPath, sourceFullPath, StringComparison.OrdinalIgnoreCase)
                || File.Exists(candidate)
                || _jobsById.Values.Any(j => string.Equals(SafeFullPath(j.OutputFilePath), candidateFullPath, StringComparison.OrdinalIgnoreCase));
            if (!isTaken) return candidate;
            suffix = $" ({attempt + 1})";
        }
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException) { return path; }
    }

    [RelayCommand]
    public async Task StartQueueAsync()
    {
        IsQueuePaused = false;
        while (_runningJobs.Count < MaxConcurrency)
        {
            var job = _jobsById.Values.FirstOrDefault(j => j.Status == JobStatus.Queued);
            if (job is null) break;
            ShowProgressScreen = true;
            _ = RunJobAsync(job);
        }
        await Task.CompletedTask;
    }

    private async Task RunJobAsync(UpscaleJob job)
    {
        job.Status = JobStatus.Running;
        var cts = new CancellationTokenSource();
        _runningJobs[job.Id] = cts;
        IsConverting = _runningJobs.Count > 0;

        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        var progress = new Progress<UpscaleProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            job.Fps = p.Fps;
            RecalculateOverallProgress();
            itemVm.RefreshFromJob();
        });

        try
        {
            await _video2x.UpscaleAsync(job, progress, cts.Token);
            job.Status = JobStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            if (job.Status != JobStatus.Paused)
                job.Status = JobStatus.Cancelled;
            try { if (File.Exists(job.OutputFilePath)) File.Delete(job.OutputFilePath); }
            catch (IOException) { /* best-effort */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
        catch (Video2xUpscaleException ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Upscale_UpscaleError;
            _logger.LogWarning("Upscale failed for {File}: {Error}", job.SourceFilePath, ex.RawOutput);
        }
        catch (Video2xNotFoundException ex)
        {
            // The startup probe (Video2xCapabilities.DetectAsync) found the binary present, but
            // it can be quarantined by antivirus or the folder deleted mid-session — falling
            // through to the generic Exception handler below would show "Unexpected error"
            // instead of the dedicated, already-existing "video2x not found" message (found in
            // code review — this exact treatment already exists for FFmpegNotFoundException/
            // YtDlpNotFoundException elsewhere in the app).
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Upscale_NotFoundError;
            _logger.LogWarning(ex, "video2x binary not found upscaling {File}", job.SourceFilePath);
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Upscale_UnexpectedError;
            _logger.LogWarning(ex, "Unexpected error upscaling {File}", job.SourceFilePath);
        }
        finally
        {
            itemVm.RefreshFromJob();
            _runningJobs.Remove(job.Id);
            IsConverting = _runningJobs.Count > 0;
            RecalculateOverallProgress();
            if (job.Status is JobStatus.Completed or JobStatus.Failed)
                JobFinished?.Invoke(this, itemVm);
            if (!IsQueuePaused) await StartQueueAsync();
        }
    }

    private void RecalculateOverallProgress()
    {
        // Guarded lookup (not a bare indexer): RemoveJob deletes from _jobsById the moment a
        // job's Status leaves Running (e.g. right after Cancel), but the entry can linger in
        // _runningJobs a little longer — killing a video2x process holding a Vulkan context isn't
        // instantaneous. If the user hits the Progress screen's "×" Remove button in that window
        // and a straggling buffered progress callback fires before the process actually exits,
        // an unguarded _jobsById[id] here throws KeyNotFoundException on the dispatcher thread —
        // an unhandled exception, i.e. an app crash (found in code review).
        var running = _runningJobs.Keys.Where(_jobsById.ContainsKey).Select(id => _jobsById[id]).ToList();
        OverallProgressPercent = running.Count == 0 ? 0 : running.Average(j => j.ProgressPercent);
    }

    public void AcknowledgeBatchFinished() => ShowProgressScreen = false;

    [RelayCommand]
    public void PauseJob(Guid jobId)
    {
        if (!_jobsById.TryGetValue(jobId, out var job) || job.Status != JobStatus.Running) return;
        job.Status = JobStatus.Paused;
        if (_runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public void PauseAll()
    {
        IsQueuePaused = true;
        foreach (var jobId in _runningJobs.Keys.ToList())
            PauseJob(jobId);
    }

    [RelayCommand]
    public void ResumeJob(Guid jobId)
    {
        if (!_jobsById.TryGetValue(jobId, out var job) || job.Status != JobStatus.Paused) return;
        job.Status = JobStatus.Queued;
        job.ProgressPercent = 0;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public async Task ResumeAllAsync()
    {
        foreach (var job in _jobsById.Values.Where(j => j.Status == JobStatus.Paused).ToList())
            ResumeJob(job.Id);
        IsQueuePaused = false;
        await StartQueueAsync();
    }

    [RelayCommand]
    public void CancelJob(Guid jobId)
    {
        // Guarded lookup, matching QueueViewModel.CancelJob's fix earlier this session — a stale
        // jobId must no-op, never throw.
        if (!_jobsById.TryGetValue(jobId, out var job)) return;
        if (job.Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused)
            job.Status = JobStatus.Cancelled;
        if (_runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public void RemoveJob(Guid jobId)
    {
        if (_jobsById.TryGetValue(jobId, out var job) && job.Status == JobStatus.Running) return;
        _jobsById.Remove(jobId);
        var item = Items.FirstOrDefault(i => i.JobId == jobId);
        if (item is not null) Items.Remove(item);
    }
}
