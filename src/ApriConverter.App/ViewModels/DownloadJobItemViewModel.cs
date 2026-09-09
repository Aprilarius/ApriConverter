using System.IO;
using ApriConverter.App.Resources;
using ApriConverter.App.Utilities;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

/// <summary>Mirrors JobItemViewModel's shape deliberately (same JobStatus, same
/// tag/progress/cancel computed properties) so the Download screen's queue/progress UI reuses
/// the same XAML patterns as Convert/Compress instead of a third parallel vocabulary.</summary>
public partial class DownloadJobItemViewModel : ObservableObject
{
    private readonly DownloadJob _job;

    public Guid JobId => _job.Id;
    public string Title => _job.Title;
    public string Url => _job.Url;
    public DownloadFormat Format => _job.Format;
    public VideoQuality Quality => _job.Quality;
    public string OutputFilePath => _job.OutputFilePath;
    public string FormatLabel => Format == DownloadFormat.AudioOnly ? "MP3" : "MP4";

    /// <summary>Set once by DownloadQueueViewModel after the video's duration is known (from the
    /// FetchInfoAsync/playlist-entry metadata) — not stored on DownloadJob itself, same reasoning
    /// as ThumbnailPath below: purely a display concern for this row, nothing else reads it.</summary>
    [ObservableProperty] private TimeSpan _duration;

    /// <summary>Local cache-file path for the video's downloaded thumbnail, set asynchronously by
    /// DownloadQueueViewModel once the HTTP fetch completes — same VM-only pattern as
    /// JobItemViewModel.ThumbnailPath (see MainWindow.xaml's fallback-icon binding on this).</summary>
    [ObservableProperty] private string? _thumbnailPath;

    public string DurationLabel => Duration <= TimeSpan.Zero
        ? string.Empty
        : Duration.TotalHours >= 1
            ? $"{(int)Duration.TotalHours}:{Duration.Minutes:D2}:{Duration.Seconds:D2}"
            : $"{Duration.Minutes}:{Duration.Seconds:D2}";

    partial void OnDurationChanged(TimeSpan value)
    {
        OnPropertyChanged(nameof(DurationLabel));
        OnPropertyChanged(nameof(MetaLabel));
    }

    /// <summary>The queue row's small muted meta line — duration, and (for a video download whose
    /// quality isn't "Best") the picked resolution, so a batch queued at different resolutions is
    /// still distinguishable at a glance. Resolution numbers aren't localized (e.g. "1080p" reads
    /// the same in every language this app ships), so this skips the resx round-trip entirely.</summary>
    public string MetaLabel
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(DurationLabel)) parts.Add(DurationLabel);
            if (Format == DownloadFormat.Video)
            {
                var shortQuality = ShortQualityLabel(Quality);
                if (shortQuality.Length > 0) parts.Add(shortQuality);
            }
            return string.Join(" · ", parts);
        }
    }

    private static string ShortQualityLabel(VideoQuality quality) => quality switch
    {
        VideoQuality.P2160 => "2160p",
        VideoQuality.P1440 => "1440p",
        VideoQuality.P1080 => "1080p",
        VideoQuality.P720 => "720p",
        VideoQuality.P480 => "480p",
        VideoQuality.P360 => "360p",
        _ => string.Empty
    };

    [ObservableProperty] private JobStatus _status;

    public bool IsFinishedSuccessfully => Status == JobStatus.Completed;
    public bool IsFinishedWithError => Status is JobStatus.Failed or JobStatus.Cancelled;
    public bool CanCancel => Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused;

    /// <summary>Like JobStatusLabelConverter, but Running reads "Скачивается"/"Downloading"
    /// instead of "Идёт конвертация" — that converter's Russian text is Convert/Compress-specific
    /// (its English text happens to be generic "Running", which is how this went unnoticed until
    /// a screenshot of the Russian UI showed a download row captioned "converting").</summary>
    public string StatusLabel => Status switch
    {
        JobStatus.Running => Strings.JobStatus_Downloading,
        JobStatus.Queued => Strings.JobStatus_Queued,
        JobStatus.Paused => Strings.JobStatus_Paused,
        JobStatus.Completed => Strings.JobStatus_Completed,
        JobStatus.Failed => Strings.JobStatus_Failed,
        JobStatus.Cancelled => Strings.JobStatus_Cancelled,
        _ => Status.ToString()
    };

    partial void OnStatusChanged(JobStatus value)
    {
        OnPropertyChanged(nameof(IsFinishedSuccessfully));
        OnPropertyChanged(nameof(IsFinishedWithError));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(ProgressLabel));
        OnPropertyChanged(nameof(TransferStatsLabel));
    }

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private long _downloadedBytes;
    [ObservableProperty] private long? _totalBytes;
    [ObservableProperty] private double _speedBytesPerSecond;

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnEtaChanged(TimeSpan? value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnDownloadedBytesChanged(long value) => OnPropertyChanged(nameof(TransferStatsLabel));
    partial void OnTotalBytesChanged(long? value) => OnPropertyChanged(nameof(TransferStatsLabel));
    partial void OnSpeedBytesPerSecondChanged(double value) => OnPropertyChanged(nameof(TransferStatsLabel));

    public string ProgressLabel => Status == JobStatus.Running
        ? Eta.HasValue ? $"{ProgressPercent:F0}% · {FormatEta(Eta.Value)}" : $"{ProgressPercent:F0}%"
        : string.Empty;

    /// <summary>The extra "12.3 MB / 27.1 MB · 3.2 MB/s" line shown under the progress bar while
    /// running — separate from ProgressLabel (percent + ETA, shown on the right) so neither line
    /// gets so long it has to be truncated to fit its column.</summary>
    public string TransferStatsLabel
    {
        get
        {
            if (Status != JobStatus.Running) return string.Empty;
            var parts = new List<string>();
            if (TotalBytes is long total && total > 0)
                parts.Add($"{FileSizeFormatter.Format(DownloadedBytes)} / {FileSizeFormatter.Format(total)}");
            if (SpeedBytesPerSecond > 0)
                parts.Add($"{FileSizeFormatter.Format((long)SpeedBytesPerSecond)}/s");
            return string.Join(" · ", parts);
        }
    }

    private static string FormatEta(TimeSpan eta) => eta.TotalHours >= 1
        ? $"{(int)eta.TotalHours}:{eta.Minutes:D2}:{eta.Seconds:D2}"
        : $"{eta.Minutes}:{eta.Seconds:D2}";

    public string SizeLabel => File.Exists(OutputFilePath) ? FileSizeFormatter.Format(new FileInfo(OutputFilePath).Length) : string.Empty;

    public DownloadJobItemViewModel(DownloadJob job)
    {
        _job = job;
        RefreshFromJob();
    }

    public void RefreshFromJob()
    {
        Status = _job.Status;
        ProgressPercent = _job.ProgressPercent;
        Eta = _job.Eta;
        ErrorMessage = _job.ErrorMessage;
        DownloadedBytes = _job.DownloadedBytes;
        TotalBytes = _job.TotalBytes;
        SpeedBytesPerSecond = _job.SpeedBytesPerSecond;
        if (Status is JobStatus.Running or JobStatus.Completed)
            OnPropertyChanged(nameof(SizeLabel));
    }
}
