using Avalonia.Controls;
using Avalonia.Interactivity;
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
}
