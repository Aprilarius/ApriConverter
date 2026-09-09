using System.Globalization;
using System.IO;
using ApriConverter.App.Utilities;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class JobItemViewModel : ObservableObject
{
    private readonly ConversionJob _job;

    public Guid JobId => _job.Id;
    public string FileName => Path.GetFileName(_job.Source.FilePath);
    public string SourceExtension => Path.GetExtension(_job.Source.FilePath).TrimStart('.').ToUpperInvariant();
    public string TargetLabel => _job.Encoding.Container.ToString().ToUpperInvariant();
    public string OutputFilePath => _job.OutputFilePath;
    public long SourceSizeBytes => _job.Source.FileSizeBytes;
    public string SizeLabel => FileSizeFormatter.Format(_job.Source.FileSizeBytes);

    [ObservableProperty] private JobStatus _status;

    public bool CanEdit => Status == JobStatus.Queued;

    /// <summary>Drives a completed/failed tag in the pre-conversion queue table. Without this, a
    /// job that already ran — the Progress screen no longer auto-hides it (see
    /// QueueViewModel.ShowProgressScreen), and returning to Convert later shows this same table —
    /// looked completely indistinguishable from a freshly queued, never-touched file.</summary>
    public bool IsFinishedSuccessfully => Status == JobStatus.Completed;
    public bool IsFinishedWithError => Status is JobStatus.Failed or JobStatus.Cancelled;

    /// <summary>Drives a per-row cancel button on the Progress screen. Previously
    /// CancelJobCommand existed and was fully tested but wired to no button anywhere — with
    /// several jobs running at once, "Pause all" was the only way to touch anything, with no
    /// way to stop just the one that's stuck or no longer needed.</summary>
    public bool CanCancel => Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused;

    partial void OnStatusChanged(JobStatus value)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(ProgressLabel));
        OnPropertyChanged(nameof(EncodingStatsLabel));
        OnPropertyChanged(nameof(IsFinishedSuccessfully));
        OnPropertyChanged(nameof(IsFinishedWithError));
        OnPropertyChanged(nameof(CanCancel));
    }

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _hasEdit;
    [ObservableProperty] private string? _thumbnailPath;
    [ObservableProperty] private double _fps;
    [ObservableProperty] private double _speed;

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnEtaChanged(TimeSpan? value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnFpsChanged(double value) => OnPropertyChanged(nameof(EncodingStatsLabel));
    partial void OnSpeedChanged(double value) => OnPropertyChanged(nameof(EncodingStatsLabel));

    /// <summary>"67% · 0:42" while running, blank otherwise. Previously the progress screens
    /// showed only a thin 4px bar and a status word — no number and no time remaining anywhere,
    /// so a long job looked indistinguishable from a stalled one. Every paid competitor
    /// (Movavi, Wondershare) shows both.</summary>
    public string ProgressLabel => Status == JobStatus.Running
        ? Eta.HasValue ? $"{ProgressPercent:F0}% · {FormatEta(Eta.Value)}" : $"{ProgressPercent:F0}%"
        : string.Empty;

    /// <summary>The extra "29.97 fps · 2.3x" line shown under the progress bar while running —
    /// ffmpeg's own encoding rate and realtime-speed multiplier, parsed since the beginning by
    /// FFmpegProgressParser but never surfaced anywhere until now. Same placement/reasoning as
    /// DownloadJobItemViewModel.TransferStatsLabel (a second line rather than crowding ProgressLabel,
    /// which stays on the right for percent/ETA).</summary>
    public string EncodingStatsLabel
    {
        get
        {
            if (Status != JobStatus.Running) return string.Empty;
            var parts = new List<string>();
            // InvariantCulture: this reads "fps"/"x" regardless of UI language, so the decimal
            // point must stay a dot too — CurrentCulture would format e.g. "30,0 fps" under a
            // ru-RU thread culture (the app sets one at startup), a comma clashing with the
            // literal English unit text right next to it.
            if (Fps > 0) parts.Add($"{Fps.ToString("F1", CultureInfo.InvariantCulture)} fps");
            if (Speed > 0) parts.Add($"{Speed.ToString("F1", CultureInfo.InvariantCulture)}x");
            return string.Join(" · ", parts);
        }
    }

    private static string FormatEta(TimeSpan eta) => eta.TotalHours >= 1
        ? $"{(int)eta.TotalHours}:{eta.Minutes:D2}:{eta.Seconds:D2}"
        : $"{eta.Minutes}:{eta.Seconds:D2}";

    public JobItemViewModel(ConversionJob job)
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
        HasEdit = _job.Edit is not null;
        Fps = _job.Fps;
        Speed = _job.Speed;
    }
}
