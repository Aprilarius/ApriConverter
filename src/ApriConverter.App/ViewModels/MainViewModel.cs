using ApriConverter.App.Abstractions;
using ApriConverter.Core.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public QueueViewModel Queue { get; }
    public OutputSettingsViewModel OutputSettings { get; }
    public HardwareInfoViewModel HardwareInfo { get; }

    [ObservableProperty] private string _currentTheme;

    private readonly ISettingsStore _settingsStore;
    private readonly IThemeService _themeService;

    public MainViewModel(
        QueueViewModel queue,
        OutputSettingsViewModel outputSettings,
        HardwareInfoViewModel hardwareInfo,
        ISettingsStore settingsStore,
        IThemeService themeService)
    {
        Queue = queue;
        OutputSettings = outputSettings;
        HardwareInfo = hardwareInfo;
        _settingsStore = settingsStore;
        _themeService = themeService;

        var settings = _settingsStore.Load();
        _currentTheme = settings.Theme;
        OutputSettings.OutputFolder = settings.DefaultOutputFolder
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    }

    [RelayCommand]
    private void SetTheme(string themeName)
    {
        CurrentTheme = themeName;
        _themeService.ApplyTheme(themeName);
        var settings = _settingsStore.Load();
        settings.Theme = themeName;
        _settingsStore.Save(settings);
    }

    [RelayCommand]
    private void SetLanguage(string language)
    {
        var settings = _settingsStore.Load();
        settings.Language = language;
        _settingsStore.Save(settings);
        System.Windows.MessageBox.Show(
            "Перезапустите приложение, чтобы изменения языка вступили в силу.",
            "ApriConverter",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information);
    }
}
