using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

public enum AppSection
{
    Convert,
    History,
    Settings
}

/// <summary>Drives which top-level section the sidebar shows. Convert itself has its own
/// Empty/Queue/Progress sub-states, computed from QueueViewModel — see MainWindow.xaml.</summary>
public partial class NavigationViewModel : ObservableObject
{
    [ObservableProperty] private AppSection _currentSection = AppSection.Convert;

    public bool IsConvertActive => CurrentSection == AppSection.Convert;
    public bool IsHistoryActive => CurrentSection == AppSection.History;
    public bool IsSettingsActive => CurrentSection == AppSection.Settings;

    partial void OnCurrentSectionChanged(AppSection value)
    {
        OnPropertyChanged(nameof(IsConvertActive));
        OnPropertyChanged(nameof(IsHistoryActive));
        OnPropertyChanged(nameof(IsSettingsActive));
    }

    [RelayCommand]
    private void NavigateTo(string section)
    {
        CurrentSection = Enum.Parse<AppSection>(section);
    }
}
