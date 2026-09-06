using System.IO;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class JobItemViewModel : ObservableObject
{
    private readonly ConversionJob _job;

    public Guid JobId => _job.Id;
    public string FileName => Path.GetFileName(_job.Source.FilePath);

    [ObservableProperty] private JobStatus _status;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private string? _errorMessage;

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
    }
}
