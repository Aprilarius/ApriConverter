using Avalonia.Platform.Storage;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Apriconverter.Desktop;

public partial class SubtitleBurnWindow : Window
{
    private SubtitleBurnEditor? editor;
    private bool closeAfterOperation;
    public SubtitleBurnWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (editor != null) { editor.PropertyChanged -= Changed; editor.CloseRequested -= Requested; } editor = DataContext as SubtitleBurnEditor; if (editor != null) { editor.PropertyChanged += Changed; editor.CloseRequested += Requested; } };
        Closing += (_, e) => { if (editor?.IsWorking == true) { e.Cancel = true; closeAfterOperation = true; editor.CancelCommand.Execute(null); } };
        Closed += (_, _) => { if (editor != null) { editor.PropertyChanged -= Changed; editor.CloseRequested -= Requested; } };
    }
    private void Changed(object? sender, PropertyChangedEventArgs e) { if (closeAfterOperation && e.PropertyName == nameof(SubtitleBurnEditor.IsWorking) && editor?.IsWorking == false) Close(); }
    private async void BrowseSrt(object? sender, RoutedEventArgs e)
    {
        if (editor?.CanEdit != true) return;
        try {
            var files=await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions {
                Title=UiText.T("Выбрать SRT…"),AllowMultiple=false,
                FileTypeFilter=[new Avalonia.Platform.Storage.FilePickerFileType("SRT"){Patterns=["*.srt"]}]
            });
            if(files.FirstOrDefault()?.TryGetLocalPath() is {} path && editor?.CanEdit==true)editor.ExternalSrt=path;
        } catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException) { if(editor!=null)editor.Message=error.Message; }
    }
    private void Requested(object? sender,EventArgs e)=>Close();
    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();
}
