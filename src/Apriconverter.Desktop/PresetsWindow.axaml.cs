using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Apriconverter.Desktop;

public partial class PresetsWindow : Window
{
    public PresetsWindow() => InitializeComponent();
    private void CloseWindow(object? sender, RoutedEventArgs e) => Close();
}
