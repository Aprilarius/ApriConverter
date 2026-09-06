using System.Windows;
using ApriConverter.App.Resources;
using ApriConverter.App.ViewModels;
using Microsoft.Win32;

namespace ApriConverter.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private async void AddFilesButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = $"{Strings.VideoFilesFilter}|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|{Strings.AllFilesFilter}|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var viewModel = (MainViewModel)DataContext;
        foreach (var path in dialog.FileNames)
            await viewModel.Queue.AddFileCommand.ExecuteAsync(path);
    }

    private async void MainWindow_OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        var viewModel = (MainViewModel)DataContext;
        foreach (var path in paths)
            await viewModel.Queue.AddFileCommand.ExecuteAsync(path);
    }
}
