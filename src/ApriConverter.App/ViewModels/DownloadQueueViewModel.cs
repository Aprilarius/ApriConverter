using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using ApriConverter.App.Resources;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApriConverter.App.ViewModels;

/// <summary>Drives the "Скачать" (Download) screen — deliberately mirrors QueueViewModel's
/// shape (Empty/Queue/Progress states, ShowProgressScreen persisting past completion, per-job
/// Cancel, Pause/Resume all) since that's the exact set of Convert/Compress bugs already found
/// and fixed this session; a from-scratch queue here inherits none of the fixes for free.
/// A separate class rather than reusing QueueViewModel&lt;T&gt; because DownloadJob isn't a
/// ConversionJob — the two engines (yt-dlp vs ffmpeg) don't share a job shape worth forcing
/// into one generic type.</summary>
public partial class DownloadQueueViewModel : ObservableObject
{
    private readonly IYtDlpService _ytDlp;
    private readonly ILogger<DownloadQueueViewModel> _logger;
    private readonly HttpClient _httpClient = new();
    private readonly Dictionary<Guid, CancellationTokenSource> _runningJobs = new();
    private readonly Dictionary<Guid, DownloadJob> _jobsById = new();
    private int _maxConcurrency = 1;

    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _isConverting;
    [ObservableProperty] private bool _showProgressScreen;
    [ObservableProperty] private bool _isQueuePaused;
    [ObservableProperty] private double _overallProgressPercent;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private DownloadFormat _selectedFormat = DownloadFormat.Video;
    [ObservableProperty] private VideoQuality _selectedQuality = VideoQuality.Best;
    [ObservableProperty] private string _urlInput = string.Empty;
    [ObservableProperty] private bool _isFetchingInfo;
    [ObservableProperty] private string? _fetchErrorMessage;

    public ObservableCollection<DownloadJobItemViewModel> Items { get; } = new();

    /// <summary>Raised whenever a job finishes (Completed or Failed), for History to record it —
    /// mirrors QueueViewModel.JobFinished exactly. Previously absent entirely: HistoryViewModel
    /// only ever subscribed to Convert/Compress's QueueViewModel instances, so a finished download
    /// never appeared in History no matter how many videos were downloaded — the History screen's
    /// search, size column, and "open folder" action were all silently unavailable for downloads.</summary>
    public event EventHandler<DownloadJobItemViewModel>? JobFinished;

    public IReadOnlyList<VideoQuality> AvailableQualities { get; } = Enum.GetValues<VideoQuality>();

    public bool ShowEmptyState => !HasItems;
    public bool ShowQueueTable => HasItems && !ShowProgressScreen;
    public bool ShowProgress => ShowProgressScreen;

    partial void OnHasItemsChanged(bool value) => RaiseViewStateChanged();
    partial void OnShowProgressScreenChanged(bool value) => RaiseViewStateChanged();

    private void RaiseViewStateChanged()
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowQueueTable));
        OnPropertyChanged(nameof(ShowProgress));
    }

    public DownloadQueueViewModel(IYtDlpService ytDlp, ILogger<DownloadQueueViewModel>? logger = null)
    {
        _ytDlp = ytDlp;
        _logger = logger ?? NullLogger<DownloadQueueViewModel>.Instance;
        Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;
    }

    public void Configure(int maxConcurrency) => _maxConcurrency = Math.Max(1, maxConcurrency);

    /// <summary>Backs the "Добавить" button — fetches the URL's metadata first (title, and for a
    /// playlist, every entry) before ever touching disk, so the queue always shows a real title
    /// instead of the bare URL, and a playlist link expands into one row per video.</summary>
    [RelayCommand]
    public async Task AddUrlAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        FetchErrorMessage = null;
        IsFetchingInfo = true;
        try
        {
            var info = await _ytDlp.FetchInfoAsync(url);
            if (info.IsPlaylist)
            {
                foreach (var entry in info.PlaylistEntries)
                    AddJob(entry.Url, entry.Title, entry.Duration ?? TimeSpan.Zero, entry.ThumbnailUrl);
            }
            else
            {
                AddJob(url, info.Title, info.Duration, info.ThumbnailUrl);
            }
            UrlInput = string.Empty;
        }
        catch (YtDlpNotFoundException)
        {
            FetchErrorMessage = Strings.Download_NotFoundError;
        }
        catch (YtDlpDownloadException ex)
        {
            _logger.LogWarning("Failed to fetch info for {Url}: {Error}", url, ex.RawOutput);
            FetchErrorMessage = Strings.Download_FetchError;
        }
        finally
        {
            IsFetchingInfo = false;
        }
    }

    private void AddJob(string url, string title, TimeSpan duration, string? thumbnailUrl)
    {
        var extension = SelectedFormat == DownloadFormat.AudioOnly ? ".mp3" : ".mp4";
        var outputPath = BuildOutputPath(title, extension);
        var job = new DownloadJob
        {
            Url = url,
            Title = title,
            Format = SelectedFormat,
            Quality = SelectedQuality,
            OutputFilePath = outputPath
        };
        _jobsById[job.Id] = job;
        var itemVm = new DownloadJobItemViewModel(job) { Duration = duration };
        Items.Add(itemVm);

        if (!string.IsNullOrWhiteSpace(thumbnailUrl))
            _ = DownloadThumbnailAsync(itemVm, thumbnailUrl);
    }

    /// <summary>Best-effort — same reasoning as QueueViewModel's ffmpeg-frame thumbnails: a failed
    /// fetch just means the row falls back to the generic icon (see MainWindow.xaml's
    /// ThumbnailFallbackVisibilityConverter binding), never a hard failure for the whole job.</summary>
    private async Task DownloadThumbnailAsync(DownloadJobItemViewModel itemVm, string thumbnailUrl)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"apriconverter-dlthumb-{itemVm.JobId}.jpg");
            var bytes = await _httpClient.GetByteArrayAsync(thumbnailUrl);
            await File.WriteAllBytesAsync(path, bytes);
            itemVm.ThumbnailPath = path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or UriFormatException)
        {
            // UriFormatException: yt-dlp's own JSON is semi-trusted third-party output, not
            // guaranteed to be a well-formed absolute URL — GetByteArrayAsync(string) constructs
            // a Uri internally and throws this, uncaught, for a malformed one. This runs
            // fire-and-forget (never awaited by its caller), so an uncaught exception here would
            // become an unobserved task exception instead of a loggable, debuggable failure.
            _logger.LogWarning(ex, "Thumbnail download failed for {Url}", thumbnailUrl);
        }
    }

    private static readonly Regex InvalidFileNameChars = InvalidFileNameCharsRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"[<>:""/\\|?*\x00-\x1F]")]
    private static partial Regex InvalidFileNameCharsRegex();

    /// <summary>Sanitizes the video's title into a safe filename and guarantees uniqueness the
    /// same way QueueViewModel.BuildOutputPath does for conversions — never a path already
    /// occupied on disk or already claimed by another queued download.</summary>
    private string BuildOutputPath(string title, string extension)
    {
        var safeTitle = InvalidFileNameChars.Replace(title, "_").Trim();
        if (safeTitle.Length == 0) safeTitle = "video";
        if (safeTitle.Length > 150) safeTitle = safeTitle[..150];

        var suffix = string.Empty;
        for (var attempt = 0; ; attempt++)
        {
            var candidate = Path.Combine(OutputFolder, $"{safeTitle}{suffix}{extension}");
            if (!File.Exists(candidate) && _jobsById.Values.All(j => !string.Equals(SafeFullPath(j.OutputFilePath), SafeFullPath(candidate), StringComparison.OrdinalIgnoreCase)))
                return candidate;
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
        while (_runningJobs.Count < _maxConcurrency)
        {
            var job = _jobsById.Values.FirstOrDefault(j => j.Status == JobStatus.Queued);
            if (job is null) break;
            ShowProgressScreen = true;
            _ = RunJobAsync(job);
        }
        await Task.CompletedTask;
    }

    private async Task RunJobAsync(DownloadJob job)
    {
        job.Status = JobStatus.Running;
        var cts = new CancellationTokenSource();
        _runningJobs[job.Id] = cts;
        IsConverting = _runningJobs.Count > 0;

        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        var progress = new Progress<DownloadProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            job.DownloadedBytes = p.DownloadedBytes;
            job.TotalBytes = p.TotalBytes;
            job.SpeedBytesPerSecond = p.SpeedBytesPerSecond;
            RecalculateOverallProgress();
            itemVm.RefreshFromJob();
        });

        try
        {
            await _ytDlp.DownloadAsync(job, progress, cts.Token);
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
        catch (YtDlpDownloadException ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Download_DownloadError;
            _logger.LogWarning("Download failed for {Url}: {Error}", job.Url, ex.RawOutput);
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = Strings.Download_UnexpectedError;
            _logger.LogWarning(ex, "Unexpected error downloading {Url}", job.Url);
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
        // Guarded lookup (not a bare indexer) — RemoveJob can delete a job from _jobsById while
        // it lingers in _runningJobs a little longer (tearing down a killed process isn't
        // instantaneous); a straggling progress callback landing in that window would otherwise
        // throw KeyNotFoundException on the dispatcher thread (found in code review, alongside
        // the identical pattern in UpscaleQueueViewModel).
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
        if (item is null) return;
        // Mirrors QueueViewModel.RemoveJob's cleanup — without this, every removed queue row
        // leaked its "apriconverter-dlthumb-*.jpg" temp file forever (only an OS temp-folder
        // sweep would ever reclaim it).
        if (item.ThumbnailPath is string thumbnailPath)
        {
            try { File.Delete(thumbnailPath); }
            catch (IOException) { /* best-effort — WPF's Image binding may still hold the file open */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
        Items.Remove(item);
    }
}
