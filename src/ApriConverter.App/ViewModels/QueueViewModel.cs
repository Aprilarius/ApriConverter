using System.Collections.ObjectModel;
using System.IO;
using ApriConverter.App.Abstractions;
using ApriConverter.App.Utilities;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.App.ViewModels;

public partial class QueueViewModel : ObservableObject
{
    private readonly ConversionQueue _queue = new();
    private readonly IMediaProbe _mediaProbe;
    private readonly IConversionEngine _engine;
    private readonly IJobDefaultsSource _jobDefaults;
    private readonly ILogger<QueueViewModel> _logger;
    private readonly ISettingsStore? _settingsStore;
    private readonly Action<string> _notifyBatchFinished;
    private readonly IThumbnailService? _thumbnailService;
    private readonly Dictionary<Guid, CancellationTokenSource> _runningJobs = new();
    private readonly Dictionary<Guid, ConversionJob> _jobsById = new();
    private int _maxConcurrency = 1;
    private int _maxSimultaneousGpuJobs = 1;
    /// <summary>True from "Pause all" until "Resume all"/the queue naturally drains — drives
    /// which of the two buttons the Progress screen shows (previously "Pause all" was a one-way
    /// door: nothing in the UI ever bound ResumeJobCommand, so once paused, every job sat stuck
    /// forever with its progress lost and no visible way to continue).</summary>
    [ObservableProperty] private bool _isQueuePaused;

    public ObservableCollection<JobItemViewModel> Items { get; } = new();

    /// <summary>True once at least one file has been added — drives Empty vs. Queue/Progress view state.</summary>
    [ObservableProperty] private bool _hasItems;

    /// <summary>True while at least one job is actively running. Drives scheduling-adjacent
    /// concerns (nothing reads it for view state any more — see ShowProgress).</summary>
    [ObservableProperty] private bool _isConverting;

    /// <summary>True from the moment "Convert all"/"Resume all" starts a batch until the user
    /// explicitly acknowledges it via AcknowledgeBatchFinished (the "Finish & view history"
    /// button). Previously the Progress screen was shown by IsConverting alone, which goes false
    /// the instant the last running job finishes — for a single-file (or last-in-batch) job, the
    /// screen snapped back to the plain queue table in the same frame the result appeared, before
    /// the user had a chance to see whether it succeeded or failed, and with no completion
    /// indicator waiting for them in that table either.</summary>
    [ObservableProperty] private bool _showProgressScreen;

    /// <summary>Average progress (0-100) across all currently running jobs.</summary>
    [ObservableProperty] private double _overallProgressPercent;

    /// <summary>Raised whenever a job finishes (Completed or Failed), for History to record it.</summary>
    public event EventHandler<JobItemViewModel>? JobFinished;

    public bool ShowEmptyState => !HasItems;
    public bool ShowQueueTable => HasItems && !ShowProgressScreen;
    public bool ShowProgress => ShowProgressScreen;

    /// <summary>Backs "Finish & view history" — dismisses the Progress screen back to the queue
    /// table (where finished rows now show a Completed/Failed tag instead of looking untouched).</summary>
    public void AcknowledgeBatchFinished() => ShowProgressScreen = false;

    partial void OnHasItemsChanged(bool value) => RaiseViewStateChanged();
    partial void OnShowProgressScreenChanged(bool value) => RaiseViewStateChanged();

    private void RaiseViewStateChanged()
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowQueueTable));
        OnPropertyChanged(nameof(ShowProgress));
    }

    /// <summary>settingsStore/notifyBatchFinished back two Settings-screen toggles that were
    /// previously persisted-but-never-consumed: DeleteOriginalsAfterConversion and
    /// NotifyWhenBatchFinishes. Both are optional/trailing so every pre-existing call site
    /// keeps compiling unchanged; a caller that omits settingsStore gets neither behavior
    /// (treated as both toggles off), and an omitted notifyBatchFinished is a no-op — this
    /// matters for tests, which must never trigger a real MessageBox popup.</summary>
    public QueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, IJobDefaultsSource jobDefaults, ILogger<QueueViewModel>? logger = null,
        ISettingsStore? settingsStore = null, Action<string>? notifyBatchFinished = null, IThumbnailService? thumbnailService = null)
    {
        _mediaProbe = mediaProbe;
        _engine = engine;
        _jobDefaults = jobDefaults;
        _logger = logger ?? NullLogger<QueueViewModel>.Instance;
        _settingsStore = settingsStore;
        _notifyBatchFinished = notifyBatchFinished ?? (_ => { });
        _thumbnailService = thumbnailService;
        Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;
    }

    /// <summary>Sets the concurrency limits from AppSettings — called once at startup and again
    /// whenever Settings are saved. Values below 1 are clamped up to 1 (never zero concurrency).</summary>
    public void Configure(int maxConcurrency, int maxSimultaneousGpuJobs)
    {
        _maxConcurrency = Math.Max(1, maxConcurrency);
        _maxSimultaneousGpuJobs = Math.Max(1, maxSimultaneousGpuJobs);
    }

    public ConversionJob? GetJob(Guid jobId) => _jobsById.TryGetValue(jobId, out var job) ? job : null;

    public void SetJobEdit(Guid jobId, EditSettings? edit)
    {
        if (!_jobsById.TryGetValue(jobId, out var job)) return;
        job.Edit = edit;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    /// <summary>Applies a per-job encoding override — currently used by the Edit screen's
    /// Compression section, which lets the user adjust one queued file's VideoBitrateKbps
    /// without affecting the global Output settings default used for files added afterward.</summary>
    public void SetJobEncoding(Guid jobId, EncodingSettings encoding)
    {
        if (!_jobsById.TryGetValue(jobId, out var job)) return;
        job.Encoding = encoding;
        job.HasEncodingOverride = true;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    [RelayCommand]
    public async Task AddFileAsync(string filePath)
    {
        var mediaFile = await _mediaProbe.ProbeAsync(filePath);
        _jobDefaults.OnFileProbed(mediaFile);
        var encoding = _jobDefaults.BuildEncodingSettings(mediaFile);
        var job = new ConversionJob
        {
            Source = mediaFile,
            Encoding = encoding,
            OutputFilePath = BuildOutputPath(mediaFile, encoding)
        };
        _queue.Add(job);
        _jobsById[job.Id] = job;
        var itemVm = new JobItemViewModel(job);
        Items.Add(itemVm);
        if (_thumbnailService is not null)
            _ = GenerateThumbnailAsync(itemVm, mediaFile);
    }

    /// <summary>Fills every free concurrency slot with the next runnable queued job, respecting
    /// the GPU-job limit. Called explicitly by the "Convert all" button, and automatically by
    /// each job's completion so the queue keeps itself moving without further clicks.</summary>
    /// <remarks>Declared as async Task (not a plain void method) specifically so this remains
    /// an IAsyncRelayCommand — StartQueueCommand.ExecuteAsync(...) is called throughout the
    /// test suite and by MainWindow.xaml's bindings. The body itself is synchronous (job starts
    /// are fire-and-forget via `_ = RunJobAsync(job)`); this is a deliberate, reviewed trade-off,
    /// not an oversight.</remarks>
    [RelayCommand]
    public async Task StartQueueAsync()
    {
        IsQueuePaused = false;
        while (_runningJobs.Count < _maxConcurrency)
        {
            var job = SelectNextRunnableJob();
            if (job is null) break;
            ShowProgressScreen = true;
            _ = RunJobAsync(job);
        }
        await Task.CompletedTask;
    }

    private ConversionJob? SelectNextRunnableJob()
    {
        var runningGpuCount = _runningJobs.Keys.Count(id => _jobsById[id].Encoding.HardwareAccel is not null);
        foreach (var job in _queue.Jobs.Where(j => j.Status == JobStatus.Queued))
        {
            var isGpuJob = job.Encoding.HardwareAccel is not null;
            if (isGpuJob && runningGpuCount >= _maxSimultaneousGpuJobs)
                continue; // GPU slots full — this job waits, keep looking for a CPU job instead
            return job;
        }
        return null;
    }

    private async Task RunJobAsync(ConversionJob job)
    {
        // Re-materialize most fields from the live settings panel so a job started later
        // reflects bitrate/preset/output-folder changes made after it was queued (the Phase 1
        // fix for "queued jobs ignore later settings changes"). Deliberately EXCLUDE
        // HardwareAccel/MaxThreads/ProcessPriority from this refresh: those are resource-
        // scheduling decisions already made correctly at add-time (see AddFileAsync, which
        // captures whatever HardwareAccelSelector decided then) — re-pulling them from the
        // live panel here could silently turn a job SelectNextRunnableJob scheduled as "CPU"
        // into a real GPU job the moment it starts, exceeding MaxSimultaneousGpuJobs in
        // practice even though the scheduler correctly enforced the limit at selection time.
        if (!job.HasEncodingOverride)
        {
            var liveSettings = _jobDefaults.BuildEncodingSettings(job.Source);
            job.Encoding = job.Encoding with
            {
                Container = liveSettings.Container,
                VideoCodec = liveSettings.VideoCodec,
                AudioCodec = liveSettings.AudioCodec,
                Width = liveSettings.Width,
                Height = liveSettings.Height,
                VideoBitrateKbps = liveSettings.VideoBitrateKbps,
                AudioBitrateKbps = liveSettings.AudioBitrateKbps,
                Fps = liveSettings.Fps
            };
        }
        job.OutputFilePath = BuildOutputPath(job.Source, job.Encoding, job.Id);

        job.Status = JobStatus.Running;
        var cts = new CancellationTokenSource();
        _runningJobs[job.Id] = cts;
        IsConverting = _runningJobs.Count > 0;

        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        var progress = new Progress<ConversionProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            job.Fps = p.Fps;
            job.Speed = p.Speed;
            RecalculateOverallProgress();
            itemVm.RefreshFromJob();
        });

        var handedOffToFallback = false;
        try
        {
            await _engine.RunAsync(job, progress, cts.Token);
            job.Status = JobStatus.Completed;
            // Defense in depth: BuildOutputPath already guarantees the output path never equals
            // the source path, but never delete the "original" if the two paths somehow do match
            // (e.g. a future bug in that guarantee) — that would delete the just-written result.
            var deleteOriginalsRequested = _settingsStore?.Load().DeleteOriginalsAfterConversion == true;
            var outputIsSource = string.Equals(SafeFullPath(job.Source.FilePath), SafeFullPath(job.OutputFilePath), StringComparison.OrdinalIgnoreCase);
            if (deleteOriginalsRequested && !outputIsSource)
            {
                try { File.Delete(job.Source.FilePath); }
                catch (IOException) { /* best-effort — not fatal if the source is still locked */ }
                catch (UnauthorizedAccessException) { /* best-effort — not fatal, e.g. read-only file */ }
            }
        }
        catch (OperationCanceledException)
        {
            if (job.Status != JobStatus.Paused)
                job.Status = JobStatus.Cancelled;
            // The ffmpeg process was killed mid-write (both Cancel and Pause route here — Pause
            // always restarts a job from scratch, there is no partial-resume) — whatever it wrote
            // is truncated and unplayable. Leaving it in place under the exact name a later
            // successful run might otherwise reuse is worse than deleting it now.
            try { if (File.Exists(job.OutputFilePath)) File.Delete(job.OutputFilePath); }
            catch (IOException) { /* best-effort — not fatal if still locked */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
        catch (FFmpegConversionException ex)
        {
            if (job.Encoding.HardwareAccel is not null)
            {
                // Fall back to software encoding once — see spec §3.3. VideoCodec is left
                // unchanged (H264/H265); FFmpegArgumentBuilder maps it to libx264/libx265
                // automatically once HardwareAccel is null.
                _logger.LogWarning(ex, "Hardware encode failed for {File}; retrying with software encoding", job.Source.FilePath);
                job.Encoding = job.Encoding with { HardwareAccel = null };
                job.Status = JobStatus.Queued;
                _runningJobs.Remove(job.Id);
                handedOffToFallback = true;
                await RunJobAsync(job);
                return;
            }
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorMessages.Translate(ex.RawFFmpegOutput);
        }
        catch (InvalidOperationException ex)
        {
            // Thrown by FFmpegArgumentBuilder's Copy-codec guards before any ffmpeg process
            // starts — the message is already authored, final, user-facing Russian text;
            // running it through FFmpegErrorTranslator (which only recognizes raw ffmpeg
            // stderr substrings) would discard it and substitute a generic fallback instead.
            job.Status = JobStatus.Failed;
            job.ErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorMessages.Translate(ex.Message);
        }
        finally
        {
            if (!handedOffToFallback)
            {
                itemVm.RefreshFromJob();
                _runningJobs.Remove(job.Id);
                IsConverting = _runningJobs.Count > 0;
                RecalculateOverallProgress();
                if (job.Status is JobStatus.Completed or JobStatus.Failed)
                    JobFinished?.Invoke(this, itemVm);
                if (!IsQueuePaused) await StartQueueAsync();
                if (_runningJobs.Count == 0 && _settingsStore?.Load().NotifyWhenBatchFinishes == true)
                    _notifyBatchFinished(Resources.Strings.BatchConversionFinished);
            }
        }
    }

    private void RecalculateOverallProgress()
    {
        // Guarded lookup (not a bare indexer) — defense-in-depth against the same race Upscale's/
        // Download's own queues have a live remove-button path for: RemoveJob can delete a job
        // from _jobsById while it lingers in _runningJobs a little longer (found in code review).
        var running = _runningJobs.Keys.Where(_jobsById.ContainsKey).Select(id => _jobsById[id]).ToList();
        OverallProgressPercent = running.Count == 0 ? 0 : running.Average(j => j.ProgressPercent);
    }

    /// <summary>Removes a job entirely — backs the pre-conversion Queue table's "×" row-remove
    /// button (design handoff: "deletes a row from the queue"). Previously that button was
    /// wired to CancelJobCommand, which only flips Status to Cancelled and leaves the row
    /// sitting in the table forever with no way to actually get rid of it — a real "does
    /// nothing visible" bug. Refuses to remove a Running job (mirrors ConversionQueue.Remove's
    /// own guard); cancel or pause it first instead.</summary>
    [RelayCommand]
    public void RemoveJob(Guid jobId)
    {
        if (!_queue.Remove(jobId)) return;
        _jobsById.Remove(jobId);
        var item = Items.FirstOrDefault(i => i.JobId == jobId);
        if (item is null) return;
        if (item.ThumbnailPath is string thumbnailPath)
        {
            // Rows that are never explicitly removed (app closed with them still listed) still
            // leak their thumbnail — an app-exit-wide sweep of apriconverter-queuethumb-*.jpg is
            // a reasonable follow-up, out of scope for this fix.
            try { File.Delete(thumbnailPath); }
            catch (IOException) { /* best-effort — WPF's Image binding may still hold the file open */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
        Items.Remove(item);
    }

    [RelayCommand]
    public void CancelJob(Guid jobId)
    {
        // Guarded lookups (not .First()/.First()) — a stale CommandParameter from a UI element
        // whose row was already removed (e.g. RemoveJob raced ahead of this click) must no-op
        // instead of throwing InvalidOperationException out of a fire-and-forget command
        // execution, which would otherwise surface as a generic "Unexpected error" popup for
        // what should just be silently ignored.
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        var item = Items.FirstOrDefault(i => i.JobId == jobId);
        if (job is null || item is null) return;

        _queue.Cancel(jobId);
        if (job.Status == JobStatus.Cancelled && _runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        item.RefreshFromJob();
    }

    /// <summary>
    /// Stops one running job and marks it Paused. Phase 1 does not implement FFmpeg's
    /// partial-resume (-ss based) behavior — <see cref="ResumeJob"/> restarts from the
    /// beginning instead. Unchanged from Phase 1 except it now looks up the job's own
    /// CancellationTokenSource in the running-jobs dictionary instead of a single shared field.
    /// </summary>
    [RelayCommand]
    public void PauseJob(Guid jobId)
    {
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.Running) return;
        job.Status = JobStatus.Paused;
        if (_runningJobs.TryGetValue(jobId, out var cts))
            cts.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    /// <summary>Pauses every currently running job — backs the "Pause all" button, which now
    /// means something real since multiple jobs can run at once.</summary>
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
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.Paused) return;
        job.Status = JobStatus.Queued;
        job.ProgressPercent = 0;
        Items.First(i => i.JobId == jobId).RefreshFromJob();
    }

    /// <summary>Requeues every Paused job (from scratch — there is no partial-resume, see
    /// ResumeJob's own remarks) and restarts the queue. Pairs with PauseAll to make "Pause all"
    /// a real, recoverable action instead of a dead end.</summary>
    [RelayCommand]
    public async Task ResumeAllAsync()
    {
        foreach (var job in _queue.Jobs.Where(j => j.Status == JobStatus.Paused).ToList())
            ResumeJob(job.Id);
        IsQueuePaused = false;
        await StartQueueAsync();
    }

    /// <summary>Builds a unique output path for this job — never the source file's own path,
    /// never a path already occupied by a file on disk, and never a path already claimed by
    /// another job in this queue (which may not have written its file yet). Without this,
    /// "&lt;name&gt;_converted&lt;ext&gt;" collisions were silently possible: re-adding a file
    /// the app itself already produced (output folder == input folder is the common default),
    /// or two same-named sources from different folders, would make ffmpeg's unconditional -y
    /// overwrite one job's output with another's — or, with "Delete originals" on, delete the
    /// very file that was just written. jobId excludes the CALLING job's own previous path from
    /// the collision check (RunJobAsync recomputes this on every run, so a job must not be
    /// treated as colliding with itself).</summary>
    private string BuildOutputPath(MediaFile source, EncodingSettings encoding, Guid? jobId = null)
    {
        var fileName = Path.GetFileNameWithoutExtension(source.FilePath);
        var extension = encoding.Container switch
        {
            ContainerFormat.Mp4 => ".mp4",
            ContainerFormat.Mkv => ".mkv",
            ContainerFormat.Avi => ".avi",
            ContainerFormat.Mov => ".mov",
            ContainerFormat.WebM => ".webm",
            ContainerFormat.Flv => ".flv",
            ContainerFormat.Wmv => ".wmv",
            _ => ".mp4"
        };

        var sourceFullPath = SafeFullPath(source.FilePath);
        var suffix = string.Empty;
        for (var attempt = 0; ; attempt++)
        {
            var candidate = Path.Combine(_jobDefaults.OutputFolder, $"{fileName}_converted{suffix}{extension}");
            if (!IsOutputPathTaken(candidate, sourceFullPath, jobId))
                return candidate;
            suffix = $" ({attempt + 1})";
        }
    }

    private bool IsOutputPathTaken(string candidate, string sourceFullPath, Guid? jobId)
    {
        var candidateFullPath = SafeFullPath(candidate);
        if (string.Equals(candidateFullPath, sourceFullPath, StringComparison.OrdinalIgnoreCase))
            return true;
        if (File.Exists(candidate))
            return true;
        foreach (var job in _jobsById.Values)
        {
            if (jobId is Guid id && job.Id == id) continue;
            if (string.Equals(SafeFullPath(job.OutputFilePath), candidateFullPath, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private async Task GenerateThumbnailAsync(JobItemViewModel itemVm, MediaFile mediaFile)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"apriconverter-queuethumb-{itemVm.JobId}.jpg");
            var atTime = mediaFile.Duration > TimeSpan.Zero ? TimeSpan.FromSeconds(mediaFile.Duration.TotalSeconds * 0.1) : TimeSpan.Zero;
            await _thumbnailService!.GenerateThumbnailAsync(mediaFile.FilePath, atTime, path);
            itemVm.ThumbnailPath = path;
        }
        catch (Exception ex)
        {
            // Best-effort — a missing thumbnail just means the queue row falls back to the generic
            // file icon (see MainWindow.xaml's Visibility="{Binding ThumbnailPath, ...}" fallback).
            // Still logged: a silent catch with no trace at all made this genuinely undiagnosable
            // the one time it actually failed (a probe-corrupted test fixture, not a real bug —
            // but there was no way to tell that from the UI alone).
            _logger.LogWarning(ex, "Thumbnail generation failed for {File}", mediaFile.FilePath);
        }
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException) { return path; }
    }
}
