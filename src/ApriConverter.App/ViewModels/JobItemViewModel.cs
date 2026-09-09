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

    partial void OnStatusChanged(JobStatus value)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(ProgressLabel));
    }

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _hasEdit;
    [ObservableProperty] private string? _thumbnailPath;

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnEtaChanged(TimeSpan? value) => OnPropertyChanged(nameof(ProgressLabel));

    /// <summary>"67% · 0:42" while running, blank otherwise. Previously the progress screens
    /// showed only a thin 4px bar and a status word — no number and no time remaining anywhere,
    /// so a long job looked indistinguishable from a stalled one. Every paid competitor
    /// (Movavi, Wondershare) shows both.</summary>
    public string ProgressLabel => Status == JobStatus.Running
        ? Eta.HasValue ? $"{ProgressPercent:F0}% · {FormatEta(Eta.Value)}" : $"{ProgressPercent:F0}%"
        : string.Empty;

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
    }
}
