using Apriconverter.Core.Processing;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
namespace Apriconverter.Desktop;
public partial class ToolsWindow : Window
{
    public ToolsWindow() : this(0) { }
    public ToolsWindow(int initialTab)
    {
        InitializeComponent(); var tabs = this.FindControl<TabControl>("SettingsTabs")!; tabs.SelectedIndex = initialTab;
        tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, tabs) && tabs.SelectedIndex == 3 && DataContext is MainViewModel vm) vm.RefreshHistoryCommand.Execute(null); };
        Opened += (_, _) => { if (tabs.SelectedIndex == 3 && DataContext is MainViewModel vm) vm.RefreshHistoryCommand.Execute(null); };
        Closing += (_, _) => { if (DataContext is MainViewModel vm) vm.FlushAppearance(); };
    }
    private void CloseTools(object? sender, RoutedEventArgs args) => Close();
    private void RevealHistory(object? sender, RoutedEventArgs args) { if (sender is Button { DataContext: HistoryEntry item } && DataContext is MainViewModel vm) vm.RevealHistoryCommand.Execute(item); }
    private void KeepRecoverable(object? sender, RoutedEventArgs args) { if (sender is Button { DataContext: RecoverableConversion item } && DataContext is MainViewModel vm) vm.KeepRecoverableCommand.Execute(item); }
    private void DeleteRecoverable(object? sender, RoutedEventArgs args) { if (sender is Button { DataContext: RecoverableConversion item } && DataContext is MainViewModel vm) vm.DeleteRecoverableCommand.Execute(item); }
    private async void PickWatchFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel vm || vm.IsWatchingFolder) return;
        try {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.T("Выбрать папку"), AllowMultiple = false });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.WatchFolder = path;
        } catch (Exception error) { vm.WatchStatus = error.Message; }
    }
}
