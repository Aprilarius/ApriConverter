using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public enum AppSection
{
    Convert,
    Compress,
    Download,
    Upscale,
    History,
    Settings,
    Edit
}

/// <summary>Drives which top-level section the sidebar shows. Convert itself has its own
/// Empty/Queue/Progress sub-states, computed from QueueViewModel — see MainWindow.xaml.</summary>
public partial class NavigationViewModel : ObservableObject
{
    [ObservableProperty] private AppSection _currentSection = AppSection.Convert;

    public bool IsConvertActive => CurrentSection == AppSection.Convert;
    public bool IsCompressActive => CurrentSection == AppSection.Compress;
    public bool IsDownloadActive => CurrentSection == AppSection.Download;
    public bool IsUpscaleActive => CurrentSection == AppSection.Upscale;
    public bool IsHistoryActive => CurrentSection == AppSection.History;
    public bool IsSettingsActive => CurrentSection == AppSection.Settings;
    public bool IsEditActive => CurrentSection == AppSection.Edit;

    partial void OnCurrentSectionChanged(AppSection value)
    {
        OnPropertyChanged(nameof(IsConvertActive));
        OnPropertyChanged(nameof(IsCompressActive));
        OnPropertyChanged(nameof(IsDownloadActive));
        OnPropertyChanged(nameof(IsUpscaleActive));
        OnPropertyChanged(nameof(IsHistoryActive));
        OnPropertyChanged(nameof(IsSettingsActive));
        OnPropertyChanged(nameof(IsEditActive));
    }

    [RelayCommand]
    private void NavigateTo(string section)
    {
        CurrentSection = Enum.Parse<AppSection>(section);
    }
}
