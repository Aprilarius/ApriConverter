using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using ApriConverter.App.Resources;
using ApriConverter.App.ViewModels;
using ApriConverter.Core.Exceptions;
using ApriConverter.Core.Models;
using Microsoft.Win32;

namespace ApriConverter.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += MainWindow_OnSourceInitialized;
    }

    /// <summary>Windows 11's DWM rounds the corners of every top-level window, including
    /// borderless WindowChrome ones — square corners are a core Modernist rule ("--radius-md
    /// is 0 on purpose"), so explicitly opt this window out via DWMWA_WINDOW_CORNER_PREFERENCE.
    /// A no-op (and harmless if it fails) on Windows 10, which doesn't round corners anyway.</summary>
    private void MainWindow_OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var preference = DwmWindowCornerPreference.DoNotRound;
            DwmSetWindowAttribute(hwnd, DwmWindowAttribute.WindowCornerPreference, ref preference, sizeof(uint));
        }
        catch (DllNotFoundException)
        {
            // dwmapi.dll missing/unavailable — not fatal, just keep whatever corners the OS gives us.
        }
    }

    private enum DwmWindowAttribute
    {
        WindowCornerPreference = 33
    }

    private enum DwmWindowCornerPreference
    {
        Default = 0,
        DoNotRound = 1,
        Round = 2,
        RoundSmall = 3
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, DwmWindowAttribute attribute, ref DwmWindowCornerPreference value, int size);

    private async void AddFilesButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = $"{Strings.VideoFilesFilter}|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|{Strings.AllFilesFilter}|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var viewModel = (MainViewModel)DataContext;
        await AddFilesAsync(viewModel.Queue, dialog.FileNames);
    }

    private async void AddCompressFilesButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = $"{Strings.VideoFilesFilter}|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|{Strings.AllFilesFilter}|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var viewModel = (MainViewModel)DataContext;
        await AddFilesAsync(viewModel.CompressQueue, dialog.FileNames);
    }

    private async void AddUpscaleFileButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = $"{Strings.VideoFilesFilter}|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.flv;*.wmv|{Strings.AllFilesFilter}|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;

        var viewModel = (MainViewModel)DataContext;
        foreach (var path in dialog.FileNames)
            await viewModel.Upscale.AddFileCommand.ExecuteAsync(path);
    }

    private async void MainWindow_OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        var viewModel = (MainViewModel)DataContext;
        var targetQueue = viewModel.Navigation.CurrentSection == AppSection.Compress
            ? viewModel.CompressQueue
            : viewModel.Queue;
        await AddFilesAsync(targetQueue, paths);
    }

    /// <summary>Adds each path one at a time (not Task.WhenAll — QueueViewModel's own dictionaries
    /// aren't safe for concurrent AddFileAsync calls) and stops at the first FFmpeg-missing error
    /// instead of letting it propagate out of this async void handler. Previously, an exception
    /// probing ANY file in a multi-file batch (a real possibility if the bundled ffmpeg.exe was
    /// quarantined by antivirus, for example) silently aborted the whole loop: remaining files in
    /// the same drop/selection were never added and never explained, and the user saw only the
    /// generic global "Unexpected error" popup instead of anything naming the actual cause.</summary>
    private static async Task AddFilesAsync(QueueViewModel queue, IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                await queue.AddFileCommand.ExecuteAsync(path);
            }
            catch (FFmpegNotFoundException)
            {
                MessageBox.Show(Strings.Error_FFmpegNotFoundOnAddFile, "ApriConverter", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }
    }

    private void PresetCard_OnClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Preset preset })
        {
            var viewModel = (MainViewModel)DataContext;
            viewModel.OutputSettings.SelectedPreset = preset;
        }
    }

    private void Minimize_OnClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_OnClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();
}
