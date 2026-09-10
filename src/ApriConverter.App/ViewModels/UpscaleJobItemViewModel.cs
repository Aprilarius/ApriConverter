using System.Globalization;
using System.IO;
using ApriConverter.App.Resources;
using ApriConverter.App.Utilities;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

/// <summary>Mirrors DownloadJobItemViewModel's shape deliberately (same JobStatus, same
/// tag/progress/cancel computed properties, same StatusLabel-not-JobStatusLabelConverter
/// pattern) so the Upscale screen's queue/progress UI reuses the same XAML patterns as
/// Convert/Compress/Download.</summary>
public partial class UpscaleJobItemViewModel : ObservableObject
{
    private readonly UpscaleJob _job;

    public Guid JobId => _job.Id;
    public string FileName => Path.GetFileName(_job.SourceFilePath);
    public UpscaleMode Mode => _job.Mode;
    public UpscaleMultiplier Multiplier => _job.Multiplier;
    public UpscaleResolution Resolution => _job.Resolution;
    public string OutputFilePath => _job.OutputFilePath;

    /// <summary>The queue row's small muted meta line — the picked multiplier or resolution.
    /// Numbers aren't localized (e.g. "×4"/"2160p" read the same in every language this app
    /// ships), same reasoning as DownloadJobItemViewModel.MetaLabel.</summary>
    public string MetaLabel => Mode == UpscaleMode.Multiplier
        ? Multiplier == UpscaleMultiplier.X4 ? "×4" : "×2"
        : Resolution switch
        {
            UpscaleResolution.P2160 => "2160p",
            UpscaleResolution.P1440 => "1440p",
            UpscaleResolution.P1080 => "1080p",
            UpscaleResolution.P720 => "720p",
            _ => string.Empty
        };

    [ObservableProperty] private JobStatus _status;

    public bool IsFinishedSuccessfully => Status == JobStatus.Completed;
    public bool IsFinishedWithError => Status is JobStatus.Failed or JobStatus.Cancelled;
    public bool CanCancel => Status is JobStatus.Queued or JobStatus.Running or JobStatus.Paused;

    /// <summary>Like JobStatusLabelConverter, but Running reads "Апскейлится"/"Upscaling" —
    /// that converter's Russian text is Convert/Compress-specific, the exact bug already found
    /// and fixed for Download this session; don't reuse it here either.</summary>
    public string StatusLabel => Status switch
    {
        JobStatus.Running => Strings.JobStatus_Upscaling,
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
        OnPropertyChanged(nameof(EncodingStatsLabel));
    }

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private TimeSpan? _eta;
    [ObservableProperty] private double _fps;
    [ObservableProperty] private string? _errorMessage;

    partial void OnProgressPercentChanged(double value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnEtaChanged(TimeSpan? value) => OnPropertyChanged(nameof(ProgressLabel));
    partial void OnFpsChanged(double value) => OnPropertyChanged(nameof(EncodingStatsLabel));

    public string ProgressLabel => Status == JobStatus.Running
        ? Eta.HasValue ? $"{ProgressPercent:F0}% · {FormatEta(Eta.Value)}" : $"{ProgressPercent:F0}%"
        : string.Empty;

    /// <summary>"29.97 fps" under the progress bar while running — same placement/reasoning as
    /// JobItemViewModel.EncodingStatsLabel. InvariantCulture for the same reason established
    /// there: this reads "fps" regardless of UI language, so the decimal point must stay a dot.</summary>
    public string EncodingStatsLabel => Status == JobStatus.Running && Fps > 0
        ? $"{Fps.ToString("F1", CultureInfo.InvariantCulture)} fps"
        : string.Empty;

    private static string FormatEta(TimeSpan eta) => eta.TotalHours >= 1
        ? $"{(int)eta.TotalHours}:{eta.Minutes:D2}:{eta.Seconds:D2}"
        : $"{eta.Minutes}:{eta.Seconds:D2}";

    public string SizeLabel => File.Exists(OutputFilePath) ? FileSizeFormatter.Format(new FileInfo(OutputFilePath).Length) : string.Empty;

    public UpscaleJobItemViewModel(UpscaleJob job)
    {
        _job = job;
        RefreshFromJob();
    }

    public void RefreshFromJob()
    {
        Status = _job.Status;
        ProgressPercent = _job.ProgressPercent;
        Eta = _job.Eta;
        Fps = _job.Fps;
        ErrorMessage = _job.ErrorMessage;
        if (Status is JobStatus.Running or JobStatus.Completed)
            OnPropertyChanged(nameof(SizeLabel));
    }
}
