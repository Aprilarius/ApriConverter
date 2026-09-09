using ApriConverter.App.Resources;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

/// <summary>Backs the Settings screen. Persists every field via ISettingsStore.
/// GpuAcceleration/SimultaneousConversions/PreferredHardwareAccel/MaxCpuThreads/ProcessPriority/
/// MaxSimultaneousGpuJobs/DeleteOriginalsAfterConversion/NotifyWhenBatchFinishes are all fully
/// consumed by the encoding pipeline (see QueueViewModel.Configure, .RunJobAsync,
/// OutputSettingsViewModel.RefreshHardwareAccel).</summary>
public partial class SettingsViewModel : ObservableObject
{
    /// <summary>The only values ThemeService.ApplyTheme recognizes. Anything else read back from
    /// disk (a stale value from before a rename, hand-edited settings.json, etc.) is normalized to
    /// "Light" on load — otherwise none of the three Appearance RadioButtons show as checked, and
    /// ThemeService silently treats the unknown value as Light anyway, just without any visible
    /// indication of which option is actually in effect.</summary>
    private static readonly string[] KnownThemes = { "Light", "Dark", "System" };

    private readonly ISettingsStore _settingsStore;
    private readonly MainViewModel _mainViewModel;
    private bool _isLoading;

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

    public string SimultaneousConversionsLabel => string.Format(Strings.Settings_CurrentValueFormat, SimultaneousConversions);
    public string MaxSimultaneousGpuJobsLabel => string.Format(Strings.Settings_CurrentValueFormat, MaxSimultaneousGpuJobs);

    partial void OnSimultaneousConversionsChanged(int value) => OnPropertyChanged(nameof(SimultaneousConversionsLabel));
    partial void OnMaxSimultaneousGpuJobsChanged(int value) => OnPropertyChanged(nameof(MaxSimultaneousGpuJobsLabel));

    public SettingsViewModel(ISettingsStore settingsStore, MainViewModel mainViewModel)
    {
        _settingsStore = settingsStore;
        _mainViewModel = mainViewModel;
        LoadFromStore();
    }

    private void LoadFromStore()
    {
        _isLoading = true;
        try
        {
            var settings = _settingsStore.Load();
            DefaultOutputFolder = settings.DefaultOutputFolder
                ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            Appearance = Array.IndexOf(KnownThemes, settings.Theme) >= 0 ? settings.Theme : "Light";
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
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>Applies the selected appearance live, the moment the user picks Light/Dark/System —
    /// previously this only happened inside Save(), so choosing a theme and not also remembering to
    /// click "Save changes" looked exactly like the picker doing nothing at all. Save() still persists
    /// it to disk (and still re-applies it, harmlessly) so the choice survives a restart.</summary>
    partial void OnAppearanceChanged(string value)
    {
        if (!_isLoading) _mainViewModel.ApplyTheme(value);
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
        // Previously missing: Download.Configure was only ever called once, at app startup (see
        // App.xaml.cs) — changing "Simultaneous conversions" here updated Convert/Compress
        // immediately but left the Download queue's concurrency limit stuck at whatever it was
        // when the app launched, with no way to change it short of restarting.
        _mainViewModel.Download.Configure(SimultaneousConversions);

        JustSaved = true;

        if (languageChanged)
        {
            System.Windows.MessageBox.Show(
                Strings.Settings_LanguageRestartNotice,
                "ApriConverter",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }
    }
}
