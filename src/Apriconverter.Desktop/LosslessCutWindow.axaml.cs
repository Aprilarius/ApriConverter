using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Apriconverter.Desktop;

public partial class LosslessCutWindow : Window
{
    private LosslessCutEditor? editor;
    private bool closeAfterOperation;
    public LosslessCutWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => {
            if (editor != null) { editor.PropertyChanged -= Changed; editor.CloseRequested -= Requested; }
            editor = DataContext as LosslessCutEditor;
            if (editor != null) { editor.PropertyChanged += Changed; editor.CloseRequested += Requested; }
        };
        Closing += (_, e) => { if (editor?.IsWorking == true) { e.Cancel = true; closeAfterOperation = true; editor.CancelCommand.Execute(null); } };
        Closed += (_, _) => { if (editor != null) { editor.PropertyChanged -= Changed; editor.CloseRequested -= Requested; } };
    }
    private void Changed(object? sender, PropertyChangedEventArgs e) { if (closeAfterOperation && e.PropertyName == nameof(LosslessCutEditor.IsWorking) && editor?.IsWorking == false) Close(); }
    private void Requested(object? sender, EventArgs e) => Close();
    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();
}
