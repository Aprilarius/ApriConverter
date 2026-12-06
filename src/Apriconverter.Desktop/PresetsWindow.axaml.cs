using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Apriconverter.Desktop;

public partial class PresetsWindow : Window
{
    public PresetsWindow() => InitializeComponent();
    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();
    private async void ExportPresets(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        try {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = UiText.T("Экспорт JSON"), SuggestedFileName = "apriconverter-presets.json", DefaultExtension = "json", FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
            if (file?.TryGetLocalPath() is { } path) vm.ExportPresetsTo(path);
        } catch (Exception error) { vm.PresetMessage = error.Message; }
    }
    private async void ImportPresets(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = UiText.T("Импорт JSON"), AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.ImportPresetsFrom(path);
        } catch (Exception error) { vm.PresetMessage = error.Message; }
    }
}
