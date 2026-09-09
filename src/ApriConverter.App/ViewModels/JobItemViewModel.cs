using System.IO;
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
    public string SizeLabel => FormatSize(_job.Source.FileSizeBytes);

    private static string FormatSize(long bytes)
    {
        const double mb = 1024.0 * 1024.0;
        const double gb = mb * 1024.0;
        return bytes >= gb
            ? $"{bytes / gb:F1} GB"
            : $"{bytes / mb:F0} MB";
    }

    [ObservableProperty] private JobStatus _status;

    public bool CanEdit => Status == JobStatus.Queued;

    partial void OnStatusChanged(JobStatus value) => OnPropertyChanged(nameof(CanEdit));

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _hasEdit;
    [ObservableProperty] private string? _thumbnailPath;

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
