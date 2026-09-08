using ApriConverter.App.Abstractions;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;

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

    private readonly IThemeService _themeService;

    public MainViewModel(
        NavigationViewModel navigation,
        QueueViewModel queue,
        OutputSettingsViewModel outputSettings,
        HardwareInfoViewModel hardwareInfo,
        HistoryViewModel history,
        IHardwareBenchmarkService benchmarkService,
        ISettingsStore settingsStore,
        IThemeService themeService)
    {
        Navigation = navigation;
        Queue = queue;
        OutputSettings = outputSettings;
        HardwareInfo = hardwareInfo;
        History = history;
        _themeService = themeService;

        History.TrackQueue(Queue);

        var settings = settingsStore.Load();
        OutputSettings.OutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

        // SettingsViewModel needs a back-reference to call ApplyTheme on save — constructed
        // here rather than injected via DI so the dependency direction stays one-way.
        Settings = new SettingsViewModel(settingsStore, this);
        Benchmark = new BenchmarkViewModel(benchmarkService, Settings);
    }

    public void ApplyTheme(string themeName) => _themeService.ApplyTheme(themeName);
}
