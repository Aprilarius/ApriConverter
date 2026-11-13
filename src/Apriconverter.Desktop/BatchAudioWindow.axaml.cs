using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Apriconverter.Desktop;

public partial class BatchAudioWindow : Window
{
    private BatchAudioEditor? editor;
    private bool closeAfterOperation;
    public BatchAudioWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (editor != null) editor.PropertyChanged -= Changed; editor = DataContext as BatchAudioEditor; if (editor != null) editor.PropertyChanged += Changed; };
        Closing += (_, e) => { if (editor?.IsWorking == true) { e.Cancel = true; closeAfterOperation = true; editor.CancelCommand.Execute(null); } };
        Closed += (_, _) => { if (editor != null) editor.PropertyChanged -= Changed; };
    }
    private void Changed(object? sender, PropertyChangedEventArgs e) { if (closeAfterOperation && e.PropertyName == nameof(BatchAudioEditor.IsWorking) && editor?.IsWorking == false) Close(); }
    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();
}
