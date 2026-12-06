using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Input;
using Apriconverter.Core;



namespace Apriconverter.Desktop;
public partial class MainWindow : Window
{
    private MainViewModel? observedModel;
    private bool closingPreview;
    private bool waitingForJobs;
    private bool forceClose;


    public MainWindow()
    {
        InitializeComponent();
        this.FindControl<Grid>("WorkspaceBody")!.SizeChanged += (_, _) => UpdatePreviewHeight();
        SizeChanged += (_, _) => UpdateAdaptiveLayout();
        DragDrop.SetAllowDrop(this, true);
        KeyDown += async (_, e) => {
            try {
                if (DataContext is MainViewModel { HasPendingInspectorAction: true } pending) { if (e.Key == Key.Escape) { pending.StayInInspectorCommand.Execute(null); e.Handled = true; } return; }
                if (e.Key == Key.Escape && DataContext is MainViewModel { IsPreviewOpen: true } vm) { e.Handled = true; await vm.ClosePreviewAsync(); }
                else if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; AddFiles(this, new RoutedEventArgs()); }
                else if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control) && DataContext is MainViewModel { FlowCanStart: true } vmStart) { e.Handled = true; await vmStart.ConvertCommand.ExecuteAsync(null); }
                else if (e.Key == Key.Space && DataContext is MainViewModel { IsPreviewOpen: true, Preview.CanPlay: true } vmPreview && !IsTextInput(e.Source)) { e.Handled = true; await vmPreview.Preview.PlayPauseCommand.ExecuteAsync(null); }
            } catch (Exception error) { if (DataContext is MainViewModel vmErr) vmErr.Status = error.Message; }
        };
        AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = DataContext is MainViewModel { IsBusy: false } && e.DataTransfer.TryGetFiles() != null ? DragDropEffects.Copy : DragDropEffects.None; this.FindControl<Border>("QueuePane")!.Classes.Set("dropReady", e.DragEffects == DragDropEffects.Copy); e.Handled = true; });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => this.FindControl<Border>("QueuePane")!.Classes.Set("dropReady", false));
        AddHandler(DragDrop.DropEvent, async (_, e) => {
            if (DataContext is not MainViewModel { IsBusy: false } vm) return;
            var paths = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToArray() ?? [];
            this.FindControl<Border>("QueuePane")!.Classes.Set("dropReady", false);
            e.Handled = true;
            try { await vm.ImportAsync(ExpandMediaPaths(paths)); } catch (Exception error) { vm.Status = error.Message; }
        });
        DataContextChanged += (_, _) => {
            if (observedModel != null) { observedModel.Preview.FrameUpdated -= InvalidateFrame; observedModel.PropertyChanged -= WorkspaceChanged; observedModel.InspectorCloseApproved -= ApproveInspectorClose; observedModel.LosslessCutRequested -= ShowLosslessCut; observedModel.AudioPruneRequested -= ShowAudioPrune; observedModel.SubtitleRequested -= ShowSubtitles; observedModel.SubtitleBurnRequested -= ShowSubtitleBurn; observedModel.BatchAudioRequested -= ShowBatchAudio; }
            observedModel = DataContext as MainViewModel;
            if (observedModel != null) observedModel.CompactWindow = Bounds.Height < 650;
            if (observedModel != null) { observedModel.Preview.FrameUpdated += InvalidateFrame; observedModel.PropertyChanged += WorkspaceChanged; observedModel.InspectorCloseApproved += ApproveInspectorClose; observedModel.LosslessCutRequested += ShowLosslessCut; observedModel.AudioPruneRequested += ShowAudioPrune; observedModel.SubtitleRequested += ShowSubtitles; observedModel.SubtitleBurnRequested += ShowSubtitleBurn; observedModel.BatchAudioRequested += ShowBatchAudio; observedModel.EnsureInspector(); UpdateAdaptiveLayout(); }

        };
        Closing += async (_, e) => {
            if (forceClose || DataContext is not MainViewModel vm) return;
            if (vm.IsBusy) {
                e.Cancel = true;
                if (waitingForJobs) return;
                waitingForJobs = true;
                try {
                    vm.CancelCommand.Execute(null); vm.Status = "Останавливаем обработку и закрываем приложение…";
                    var waitAttempts = 0;
                    while (vm.IsBusy && waitAttempts++ < 100) await Task.Delay(50);
                    if (vm.IsBusy) { vm.ReleaseResources(); forceClose = true; }
                } catch (Exception) { forceClose = true; }
                finally { waitingForJobs = false; }
                Close(); return;
            }
            if (!inspectorCloseApproved && vm.HasInspectorChanges) { e.Cancel = true; vm.RequestInspectorClose(); return; }
            if (closingPreview || vm.Preview.HasActiveSession) {
                e.Cancel = true;
                if (closingPreview) return;
                closingPreview = true;
                try { await vm.Preview.DisposeAsync(); }
                catch (Exception) { forceClose = true; }
                finally { closingPreview = false; }
                Close();
            }
        };
        Closed += (_, _) => {
            if (observedModel != null) { observedModel.Preview.FrameUpdated -= InvalidateFrame; observedModel.PropertyChanged -= WorkspaceChanged; observedModel.InspectorCloseApproved -= ApproveInspectorClose; observedModel.LosslessCutRequested -= ShowLosslessCut; observedModel.AudioPruneRequested -= ShowAudioPrune; observedModel.SubtitleRequested -= ShowSubtitles; observedModel.SubtitleBurnRequested -= ShowSubtitleBurn; observedModel.BatchAudioRequested -= ShowBatchAudio; }

            (DataContext as MainViewModel)?.ReleaseResources();
        };
        Opened += (_, _) => {
            if (Screens.ScreenFromWindow(this) is { } screen) {
                Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling);
                Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling);
            }
        };
    }
    private void InvalidateFrame(object? sender, EventArgs args) => this.FindControl<Image>("VideoFrameImage")?.InvalidateVisual();
    private async void AddFiles(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel vm || vm.IsBusy) return;
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = UiText.T("Добавить медиа в ApriConverter"), AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType(UiText.T("Видео и аудио")) { Patterns = ["*.mp4", "*.mkv", "*.mov", "*.avi", "*.webm", "*.m4v", "*.ts", "*.m2ts", "*.mts", "*.wmv", "*.mpg", "*.mpeg", "*.flv", "*.vob", "*.ogv", "*.3gp", "*.mxf", "*.mp3", "*.aac", "*.wav", "*.flac", "*.m4a", "*.ogg", "*.opus", "*.wma", "*.aiff"] }, new FilePickerFileType(UiText.T("Все файлы")) { Patterns = ["*"] }] });
            await vm.ImportAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>());
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void PickOutput(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel vm) return;
        try { var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.T("Папка результата"), AllowMultiple = false }); if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.OutputFolder = path; }
        catch (Exception error) { vm.Status = error.Message; }
    }
    private void ToggleTheme(object? sender, RoutedEventArgs args)
    {
        if (DataContext is MainViewModel vm && Application.Current is { } app) vm.ThemeChoice = app.ActualThemeVariant == ThemeVariant.Dark ? "Светлая" : "Тёмная";
    }
    private async void OpenHistory(object? sender, RoutedEventArgs args) { try { await new ToolsWindow(3) { DataContext = DataContext }.ShowDialog(this); } catch (Exception error) { if (DataContext is MainViewModel vm) vm.Status = error.Message; } }
    private async void OpenTools(object? sender, RoutedEventArgs args) { try { await new ToolsWindow { DataContext = DataContext }.ShowDialog(this); } catch (Exception error) { if (DataContext is MainViewModel vm) vm.Status = error.Message; } }
    private async void ShowBatchAudio()
    {
        if (DataContext is not MainViewModel { CanBatchAudio: true } vm) return;
        try {
            using var editor = vm.CreateBatchAudioEditor();
            var dialog = new BatchAudioWindow { DataContext = editor };
            dialog.Opened += (_, _) => { if (editor.Rows.All(r => r.Metadata == null) && editor.CanEdit) _ = editor.LoadCommand.ExecuteAsync(null); };
            await dialog.ShowDialog(this);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void ShowSubtitleBurn(QueueItem item)
    {
        if (DataContext is not MainViewModel vm || !vm.CanLosslessCut) return;
        try {
            using var editor = vm.CreateSubtitleBurnEditor(item);
            await new SubtitleBurnWindow { DataContext = editor }.ShowDialog(this);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void ShowSubtitles(QueueItem item)
    {
        if (DataContext is not MainViewModel vm || !vm.CanLosslessCut) return;
        try {
            using var editor = vm.CreateSubtitleEditor(item);
            var dialog = new SubtitleWindow { DataContext = editor };
            dialog.Opened += (_, _) => { if (editor.Tracks.Count == 0 && editor.CanEdit) _ = editor.LoadCommand.ExecuteAsync(null); };
            await dialog.ShowDialog(this);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void ShowAudioPrune(QueueItem item)
    {
        if (DataContext is not MainViewModel vm || !vm.CanLosslessCut) return;
        try {
            using var editor = vm.CreateAudioPruneEditor(item);
            var dialog = new AudioPruneWindow { DataContext = editor };
            dialog.Opened += (_, _) => { if (editor.Tracks.Count == 0 && editor.CanEdit) _ = editor.LoadCommand.ExecuteAsync(null); };
            await dialog.ShowDialog(this);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void ShowLosslessCut(QueueItem item)
    {
        if (DataContext is not MainViewModel vm || !vm.CanLosslessCut) return;
        try {
            using var editor = vm.CreateLosslessCutEditor(item);
            await new LosslessCutWindow { DataContext = editor }.ShowDialog(this);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void OpenPresets(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { IsBusy: false } vm) return;
        try {
            vm.IsPresetDeletePending = false;
            await new PresetsWindow { DataContext = vm }.ShowDialog(this);
        } catch (Exception error) { vm.Status = error.Message; }
    }
    private async void OpenDownloads(object? sender, RoutedEventArgs args) { try { await new ToolsWindow(2) { DataContext = DataContext }.ShowDialog(this); } catch (Exception error) { if (DataContext is MainViewModel vm) vm.Status = error.Message; } }
    private void OpenFilePreview(object? sender, RoutedEventArgs args) { if (sender is Control { DataContext: QueueItem item } && DataContext is MainViewModel vm) vm.OpenPreview(item); }
    private void OpenFileOptions(object? sender, RoutedEventArgs args) { if (sender is Button { DataContext: QueueItem item } button) ShowOptions(button, item); }
    private void OpenCommonOptions(object? sender, RoutedEventArgs args) { if (sender is Button button) ShowOptions(button, null); }
    private void EditPreviewFile(object? sender, RoutedEventArgs args) { if (sender is Button button && DataContext is MainViewModel { SelectedFile: { } item }) ShowOptions(button, item); }
    private void ShowOptions(Button anchor, QueueItem? item) { if (DataContext is MainViewModel vm) vm.ShowFileInspector(item); }
    private void ApplyToAll(object? sender, RoutedEventArgs args) { if (DataContext is MainViewModel vm) { if (vm.HasInspectorChanges) { vm.Status = vm.InspectorBlockReason; return; } vm.ApplyDefaultsToAll(); } }
    private void RemoveFile(object? sender, RoutedEventArgs args) { if (sender is Control { DataContext: QueueItem item } && DataContext is MainViewModel { IsBusy: false } vm) { if (vm.HasInspectorChanges) { vm.Status = vm.InspectorBlockReason; return; } vm.SelectedFile = item; vm.RemoveCommand.Execute(null); } }
    private async void QueueRowLoaded(object? sender, RoutedEventArgs args) { if (sender is Control { DataContext: QueueItem item } && DataContext is MainViewModel vm) { try { await vm.LoadQueueThumbnailAsync(item); } catch (Exception error) { vm.Status = error.Message; } } }
    private async void ClosePreview(object? sender, RoutedEventArgs args) { if (DataContext is MainViewModel vm) { try { await vm.ClosePreviewAsync(); } catch (Exception error) { vm.Status = error.Message; } } }
    private async void DismissPreview(object? sender, PointerPressedEventArgs args) { if (DataContext is MainViewModel vm) { try { await vm.ClosePreviewAsync(); } catch (Exception error) { vm.Status = error.Message; } } }
    private void HideToTray(object? sender, RoutedEventArgs args)
    {
        if (Application.Current is { } app && TrayIcon.GetIcons(app)?.Any(icon => icon.IsVisible) == true) Hide();
        else WindowState = WindowState.Minimized;
    }
    private async void AddFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel { IsBusy: false } vm) return;
        try {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.T("Добавить медиа из папки") });
            await vm.ImportAsync(ExpandMediaPaths(folders.Select(folder => folder.TryGetLocalPath()).OfType<string>()));
        } catch (Exception error) { vm.Status = error.Message; }
    }
    internal static IEnumerable<string> ExpandMediaPaths(IEnumerable<string> paths)
    {
        foreach (var path in paths) {
            if (!Directory.Exists(path)) { yield return path; continue; }
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
            foreach (var file in Directory.EnumerateFiles(path, "*", options).Where(MediaEngine.IsSafeMediaPath)) yield return file;
        }
    }
}



