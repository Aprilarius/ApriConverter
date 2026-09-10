using System.IO;
using ApriConverter.App.Abstractions;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public NavigationViewModel Navigation { get; }
    public QueueViewModel Queue { get; }
    public OutputSettingsViewModel OutputSettings { get; }
    public HardwareInfoViewModel HardwareInfo { get; }
    public HistoryViewModel History { get; }
    public SettingsViewModel Settings { get; }
    public BenchmarkViewModel Benchmark { get; }
    public CompressionSettingsViewModel CompressionSettings { get; }
    public QueueViewModel CompressQueue { get; }
    public DownloadQueueViewModel Download { get; }
    public UpscaleQueueViewModel Upscale { get; }

    private readonly IThemeService _themeService;
    private readonly IThumbnailService _thumbnailService;

    [ObservableProperty] private EditViewModel? _editor;

    public MainViewModel(
        NavigationViewModel navigation,
        QueueViewModel queue,
        OutputSettingsViewModel outputSettings,
        HardwareInfoViewModel hardwareInfo,
        HistoryViewModel history,
        IHardwareBenchmarkService benchmarkService,
        IThumbnailService thumbnailService,
        ISettingsStore settingsStore,
        IThemeService themeService,
        CompressionSettingsViewModel compressionSettings,
        CompressQueueViewModel compressQueue,
        DownloadQueueViewModel download,
        UpscaleQueueViewModel upscale)
    {
        Navigation = navigation;
        Queue = queue;
        OutputSettings = outputSettings;
        HardwareInfo = hardwareInfo;
        History = history;
        _themeService = themeService;
        _thumbnailService = thumbnailService;
        CompressionSettings = compressionSettings;
        CompressQueue = compressQueue;
        Download = download;
        Upscale = upscale;

        History.TrackQueue(Queue);
        History.TrackQueue(CompressQueue);
        History.TrackDownloadQueue(Download);
        History.TrackUpscaleQueue(Upscale);

        var settings = settingsStore.Load();
        OutputSettings.OutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        CompressionSettings.OutputFolder = OutputSettings.OutputFolder;
        // Download and Upscale share the same default output folder per the user's explicit
        // choice for Download — no separate setting for either.
        Download.OutputFolder = OutputSettings.OutputFolder;
        Upscale.OutputFolder = OutputSettings.OutputFolder;
        OutputSettings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OutputSettingsViewModel.OutputFolder))
            {
                Download.OutputFolder = OutputSettings.OutputFolder;
                Upscale.OutputFolder = OutputSettings.OutputFolder;
            }
        };
        OutputSettings.JobEncodingRequested += (_, e) => Queue.SetJobEncoding(e.JobId, e.Encoding);

        // SettingsViewModel needs a back-reference to call ApplyTheme on save — constructed
        // here rather than injected via DI so the dependency direction stays one-way.
        Settings = new SettingsViewModel(settingsStore, this);
        Benchmark = new BenchmarkViewModel(benchmarkService, Settings);
    }

    public void ApplyTheme(string themeName) => _themeService.ApplyTheme(themeName);

    [RelayCommand]
    private void OpenEditor(Guid jobId)
    {
        var job = Queue.GetJob(jobId);
        if (job is null) return;

        Editor = new EditViewModel(jobId, job.Source, job.Edit, _thumbnailService,
            edit => Queue.SetJobEdit(jobId, edit),
            () =>
            {
                Navigation.CurrentSection = AppSection.Convert;
                if (Editor?.PreviewImagePath is string previewPath && File.Exists(previewPath))
                {
                    try { File.Delete(previewPath); }
                    catch (IOException) { /* best-effort cleanup — not fatal if the file is still locked */ }
                }
                Editor = null;
            },
            encoding: job.Encoding,
            onEncodingChange: encoding => Queue.SetJobEncoding(jobId, encoding));
        Navigation.CurrentSection = AppSection.Edit;
        _ = Editor.LoadPreviewCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void OpenJobFormatDialog(Guid jobId)
    {
        var job = Queue.GetJob(jobId);
        if (job is null) return;
        OutputSettings.OpenDialogForJob(jobId, job.Encoding);
    }

    /// <summary>Backs the Convert progress screen's "Finish & view history" button: dismisses
    /// the progress screen (so returning to Convert shows the queue table, with completed/failed
    /// rows now tagged instead of looking untouched) and navigates to History.</summary>
    [RelayCommand]
    private void FinishConvertBatch()
    {
        Queue.AcknowledgeBatchFinished();
        Navigation.CurrentSection = AppSection.History;
    }

    /// <summary>Same as FinishConvertBatch, for the Compress progress screen.</summary>
    [RelayCommand]
    private void FinishCompressBatch()
    {
        CompressQueue.AcknowledgeBatchFinished();
        Navigation.CurrentSection = AppSection.History;
    }

    /// <summary>Same as FinishConvertBatch, for the Download progress screen.</summary>
    [RelayCommand]
    private void FinishDownloadBatch()
    {
        Download.AcknowledgeBatchFinished();
        Navigation.CurrentSection = AppSection.History;
    }

    /// <summary>Same as FinishConvertBatch, for the Upscale progress screen.</summary>
    [RelayCommand]
    private void FinishUpscaleBatch()
    {
        Upscale.AcknowledgeBatchFinished();
        Navigation.CurrentSection = AppSection.History;
    }
}
