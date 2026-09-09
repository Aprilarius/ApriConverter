using System.IO;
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
    public string OutputFilePath => _job.OutputFilePath;
    public string FormatLabel => Format == DownloadFormat.AudioOnly ? "MP3" : "MP4";

    [ObservableProperty] private JobStatus _status;

    public bool IsFinishedSuccessfully => Status == JobStatus.Completed;
    public bool IsFinishedWithError => Status is JobStatus.Failed or JobStatus.Cancelled;
    public bool CanCancel => Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused;

    partial void OnStatusChanged(JobStatus value)
    {
        OnPropertyChanged(nameof(IsFinishedSuccessfully));
        OnPropertyChanged(nameof(IsFinishedWithError));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(ProgressLabel));
    }

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnEtaChanged(TimeSpan? value) => OnPropertyChanged(nameof(ProgressLabel));

    public string ProgressLabel => Status == JobStatus.Running
        ? Eta.HasValue ? $"{ProgressPercent:F0}% · {FormatEta(Eta.Value)}" : $"{ProgressPercent:F0}%"
        : string.Empty;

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
        if (Status is JobStatus.Running or JobStatus.Completed)
            OnPropertyChanged(nameof(SizeLabel));
    }
}
