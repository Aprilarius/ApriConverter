using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

/// <summary>Backs the Settings screen. Persists every field via ISettingsStore.
/// GpuAcceleration/SimultaneousConversions/PreferredHardwareAccel/MaxCpuThreads/ProcessPriority/
/// MaxSimultaneousGpuJobs are all fully consumed by the encoding pipeline as of Phase 2.
/// DeleteOriginalsAfterConversion/NotifyWhenBatchFinishes remain persisted-but-not-yet-consumed —
/// that wiring is a later phase (delete-after-convert, toast notifications).</summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly MainViewModel _mainViewModel;

    [ObservableProperty] private string _defaultOutputFolder = string.Empty;
    [ObservableProperty] private string _appearance = "Light";
    [ObservableProperty] private string _language = "ru";
    [ObservableProperty] private bool _gpuAcceleration;
    [ObservableProperty] private int _simultaneousConversions;
    [ObservableProperty] private bool _deleteOriginalsAfterConversion;
    [ObservableProperty] private bool _notifyWhenBatchFinishes;
    [ObservableProperty] private string _preferredHardwareAccel = "Auto";
    [ObservableProperty] private int? _maxCpuThreads;
    [ObservableProperty] private string _processPriority = "Normal";
    [ObservableProperty] private int _maxSimultaneousGpuJobs = 1;
    [ObservableProperty] private bool _justSaved;

    public SettingsViewModel(ISettingsStore settingsStore, MainViewModel mainViewModel)
    {
        _settingsStore = settingsStore;
        _mainViewModel = mainViewModel;
        LoadFromStore();
    }

    private void LoadFromStore()
    {
        var settings = _settingsStore.Load();
        DefaultOutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        Appearance = settings.Theme;
        Language = settings.Language;
        GpuAcceleration = settings.GpuAcceleration;
        SimultaneousConversions = settings.SimultaneousConversions;
        DeleteOriginalsAfterConversion = settings.DeleteOriginalsAfterConversion;
        NotifyWhenBatchFinishes = settings.NotifyWhenBatchFinishes;
        PreferredHardwareAccel = settings.PreferredHardwareAccel;
        MaxCpuThreads = settings.MaxCpuThreads;
        ProcessPriority = settings.ProcessPriority;
        MaxSimultaneousGpuJobs = settings.MaxSimultaneousGpuJobs;
    }

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog { InitialDirectory = DefaultOutputFolder };
        if (dialog.ShowDialog() == true)
            DefaultOutputFolder = dialog.FolderName;
    }

    [RelayCommand]
    private void Save()
    {
        var settings = _settingsStore.Load();
        settings.DefaultOutputFolder = DefaultOutputFolder;
        settings.Theme = Appearance;
        var languageChanged = settings.Language != Language;
        settings.Language = Language;
        settings.GpuAcceleration = GpuAcceleration;
        settings.SimultaneousConversions = SimultaneousConversions;
        settings.DeleteOriginalsAfterConversion = DeleteOriginalsAfterConversion;
        settings.NotifyWhenBatchFinishes = NotifyWhenBatchFinishes;
        settings.PreferredHardwareAccel = PreferredHardwareAccel;
        settings.MaxCpuThreads = MaxCpuThreads;
        settings.ProcessPriority = ProcessPriority;
        settings.MaxSimultaneousGpuJobs = MaxSimultaneousGpuJobs;
        _settingsStore.Save(settings);

        _mainViewModel.ApplyTheme(Appearance);
        _mainViewModel.Queue.Configure(SimultaneousConversions, MaxSimultaneousGpuJobs);
        _mainViewModel.OutputSettings.RefreshHardwareAccel();
        _mainViewModel.OutputSettings.OutputFolder = DefaultOutputFolder;
        _mainViewModel.CompressQueue.Configure(SimultaneousConversions, MaxSimultaneousGpuJobs);
        _mainViewModel.CompressionSettings.RefreshFromSettings();
        _mainViewModel.CompressionSettings.OutputFolder = DefaultOutputFolder;

        JustSaved = true;

        if (languageChanged)
        {
            System.Windows.MessageBox.Show(
                "Перезапустите приложение, чтобы изменения языка вступили в силу.",
                "ApriConverter",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }
    }
}
