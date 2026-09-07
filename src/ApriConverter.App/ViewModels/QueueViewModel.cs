using System.Collections.ObjectModel;
using System.IO;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class QueueViewModel : ObservableObject
{
    private readonly ConversionQueue _queue = new();
    private readonly IMediaProbe _mediaProbe;
    private readonly IConversionEngine _engine;
    private readonly OutputSettingsViewModel _outputSettings;
    private CancellationTokenSource? _currentJobCts;

    public ObservableCollection<JobItemViewModel> Items { get; } = new();

    /// <summary>True once at least one file has been added — drives Empty vs. Queue/Progress view state.</summary>
    [ObservableProperty] private bool _hasItems;

    /// <summary>True while a job is actively running — drives the Queue vs. (dark) Progress view state.</summary>
    [ObservableProperty] private bool _isConverting;

    /// <summary>Progress (0-100) of the currently running job. Phase 1 converts one file at a
    /// time, so "overall" and "current job" are the same number.</summary>
    [ObservableProperty] private double _overallProgressPercent;

    /// <summary>Raised whenever a job finishes (Completed or Failed), for History to record it.</summary>
    public event EventHandler<JobItemViewModel>? JobFinished;

    // View-state flags for MainWindow.xaml's Empty/Queue/Progress switch. Computed rather than
    // stored so they can never drift from HasItems/IsConverting.
    public bool ShowEmptyState => !HasItems;
    public bool ShowQueueTable => HasItems && !IsConverting;
    public bool ShowProgress => IsConverting;

    partial void OnHasItemsChanged(bool value) => RaiseViewStateChanged();
    partial void OnIsConvertingChanged(bool value) => RaiseViewStateChanged();

    private void RaiseViewStateChanged()
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowQueueTable));
        OnPropertyChanged(nameof(ShowProgress));
    }

    public QueueViewModel(IMediaProbe mediaProbe, IConversionEngine engine, OutputSettingsViewModel outputSettings)
    {
        _mediaProbe = mediaProbe;
        _engine = engine;
        _outputSettings = outputSettings;
        Items.CollectionChanged += (_, _) => HasItems = Items.Count > 0;
    }

    [RelayCommand]
    public async Task AddFileAsync(string filePath)
    {
        var mediaFile = await _mediaProbe.ProbeAsync(filePath);
        _outputSettings.SourceDuration = mediaFile.Duration;
        var job = new ConversionJob
        {
            Source = mediaFile,
            Encoding = _outputSettings.ToEncodingSettings(),
            OutputFilePath = BuildOutputPath(mediaFile)
        };
        _queue.Add(job);
        Items.Add(new JobItemViewModel(job));
    }

    [RelayCommand]
    public async Task StartNextAsync()
    {
        var job = _queue.GetNextQueued();
        if (job is null || _queue.IsAnyRunning()) return;

        // Re-materialize from the live settings panel so a job started later reflects
        // any bitrate/preset/output-folder changes made after it was queued.
        job.Encoding = _outputSettings.ToEncodingSettings();
        job.OutputFilePath = BuildOutputPath(job.Source);

        job.Status = JobStatus.Running;
        IsConverting = true;
        OverallProgressPercent = 0;
        var itemVm = Items.First(i => i.JobId == job.Id);
        itemVm.RefreshFromJob();

        _currentJobCts = new CancellationTokenSource();
        var progress = new Progress<ConversionProgress>(p =>
        {
            job.ProgressPercent = p.PercentComplete;
            job.Eta = p.Eta;
            OverallProgressPercent = p.PercentComplete;
            itemVm.RefreshFromJob();
        });

        try
        {
            await _engine.RunAsync(job, progress, _currentJobCts.Token);
            job.Status = JobStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            // PauseJob already set Status = Paused before cancelling the token; only
            // stamp Cancelled here when the cancellation came from CancelJob instead.
            if (job.Status != JobStatus.Paused)
                job.Status = JobStatus.Cancelled;
        }
        catch (FFmpegConversionException ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorTranslator.Translate(ex.RawFFmpegOutput);
        }
        catch (Exception ex)
        {
            // Any other failure (e.g. FFmpegNotFoundException, a Win32Exception from a
            // failed process start) must still resolve the job so the queue doesn't
            // deadlock on IsAnyRunning() forever.
            job.Status = JobStatus.Failed;
            job.ErrorMessage = FFmpegErrorTranslator.Translate(ex.Message);
        }
        finally
        {
            itemVm.RefreshFromJob();
            IsConverting = false;
            if (job.Status is JobStatus.Completed or JobStatus.Failed)
                JobFinished?.Invoke(this, itemVm);
        }
    }

    [RelayCommand]
    public void CancelJob(Guid jobId)
    {
        _queue.Cancel(jobId);
        var item = Items.First(i => i.JobId == jobId);
        var job = _queue.Jobs.First(j => j.Id == jobId);
        if (job.Status == JobStatus.Cancelled)
            _currentJobCts?.Cancel();
        item.RefreshFromJob();
    }

    /// <summary>
    /// Stops the currently running job and marks it Paused. Phase 1 does not implement
    /// FFmpeg's partial-resume (-ss based) behavior described as a stretch option in the
    /// spec — that requires segment-encode-then-concat, disproportionate to MVP scope.
    /// <see cref="ResumeJob"/> restarts the job from the beginning instead.
    /// </summary>
    [RelayCommand]
    public void PauseJob(Guid jobId)
    {
        var job = _queue.Jobs.FirstOrDefault(j => j.Id == jobId);
        if (job is null || job.Status != JobStatus.Running) return;
        job.Status = JobStatus.Paused;
        _currentJobCts?.Cancel();
        Items.First(i => i.JobId == jobId).RefreshFromJob();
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

    private string BuildOutputPath(MediaFile source)
    {
        var fileName = Path.GetFileNameWithoutExtension(source.FilePath);
        var extension = _outputSettings.Container switch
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
        return Path.Combine(_outputSettings.OutputFolder, $"{fileName}_converted{extension}");
    }
}
