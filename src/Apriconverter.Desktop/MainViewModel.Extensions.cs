using System.Diagnostics;
using Apriconverter.Core;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    private readonly WatchFolderService watchFolderService = new();
    private readonly Queue<string> watchedQueue = new();
    private bool drainingWatched;
    private CancellationTokenSource? postActionCts;

    public string[] PostQueueActions { get; } = ["Ничего не делать", "Открыть папку результата", "Спящий режим", "Выключить ПК"];
    [ObservableProperty] private string selectedPostQueueAction = "Ничего не делать";
    partial void OnSelectedPostQueueActionChanged(string value) { if (value == "Ничего не делать") CancelPostQueueAction(); }
    [ObservableProperty] private string postActionCountdown = "";
    public bool HasPostActionCountdown => PostActionCountdown.Length > 0;
    partial void OnPostActionCountdownChanged(string value) => OnPropertyChanged(nameof(HasPostActionCountdown));

    [ObservableProperty] private string watchFolder = "";
    [ObservableProperty] private bool isWatchingFolder;
    [ObservableProperty] private string watchStatus = "Автообработка остановлена";
    public string WatchToggleLabel => IsWatchingFolder ? "Остановить автообработку" : "Включить автообработку";
    partial void OnIsWatchingFolderChanged(bool value) => OnPropertyChanged(nameof(WatchToggleLabel));

    [ObservableProperty] private string updateStatus = "";
    [ObservableProperty] private string updateReleaseUrl = "";
    [ObservableProperty] private bool isCheckingUpdate;
    public bool HasUpdateUrl => UpdateReleaseUrl.Length > 0;
    partial void OnUpdateReleaseUrlChanged(string value) => OnPropertyChanged(nameof(HasUpdateUrl));

    [ObservableProperty] private string gpuCodecSummary = "";
    public bool HasGpuCodecSummary => GpuCodecSummary.Length > 0;
    partial void OnGpuCodecSummaryChanged(string value) => OnPropertyChanged(nameof(HasGpuCodecSummary));

    [ObservableProperty] private bool downloadSubtitles;

    internal static string ResolveDefaultDataFolder()
    {
        var localData = Path.Combine(AppContext.BaseDirectory, "data");
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "apri-install.ini"))
            && !Directory.Exists(localData)
            && !File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.marker")))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ApriConverter");
        return localData;
    }

    private void InitializeExtensions()
    {
        watchFolderService.FileReady += path => Dispatcher.UIThread.Post(() => EnqueueWatchedFile(path));
    }

    private void ReleaseExtensions()
    {
        watchFolderService.Dispose();
        watchedQueue.Clear();
        CancelPostQueueAction();
    }

    [RelayCommand]
    private void ToggleWatchFolder()
    {
        if (released) return;
        if (IsWatchingFolder)
        {
            watchFolderService.Stop();
            watchedQueue.Clear();
            IsWatchingFolder = false;
            WatchStatus = "Автообработка остановлена";
            return;
        }
        try
        {
            watchFolderService.Start(WatchFolder, OutputFolder);
            IsWatchingFolder = true;
            WatchStatus = $"Автообработка активна: {WatchFolder}";
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            IsWatchingFolder = false;
            WatchStatus = error.Message;
        }
    }

    private void EnqueueWatchedFile(string path)
    {
        if (released || !IsWatchingFolder) return;
        watchedQueue.Enqueue(path);
        if (!drainingWatched) _ = DrainWatchedQueueAsync();
    }

    private async Task DrainWatchedQueueAsync()
    {
        drainingWatched = true;
        try
        {
            while (!released && IsWatchingFolder && watchedQueue.Count > 0)
            {
                while (IsBusy && !released && IsWatchingFolder) await Task.Delay(300);
                if (released || !IsWatchingFolder) break;
                var batch = new List<string>();
                while (watchedQueue.Count > 0)
                {
                    var next = watchedQueue.Dequeue();
                    if (File.Exists(next)) batch.Add(next);
                }
                if (batch.Count == 0) continue;
                try
                {
                    await ImportAsync(batch);
                    if (IsIdle && FlowCanStart) await ConvertAsync();
                }
                catch (Exception error) { Status = Friendly(error); }
            }
        }
        finally { drainingWatched = false; }
    }

    [RelayCommand]
    private void CancelPostQueueAction()
    {
        if (postActionCts != null)
        {
            try { postActionCts.Cancel(); } catch (ObjectDisposedException) { }
        }
        PostActionCountdown = "";
    }

    private async Task TriggerPostQueueActionAsync()
    {
        var action = SelectedPostQueueAction;
        if (action == "Ничего не делать" || released) return;
        if (action == "Открыть папку результата")
        {
            OpenOutput();
            return;
        }
        if (action is not ("Спящий режим" or "Выключить ПК")) return;

        CancelPostQueueAction();
        using var cts = new CancellationTokenSource();
        var token = cts.Token;
        postActionCts = cts;
        try
        {
            for (var sec = 15; sec > 0; sec--)
            {
                PostActionCountdown = $"Действие «{action}» выполнится через {sec} с";
                await Task.Delay(1000, token);
            }
            PostActionCountdown = "";
            if (released || token.IsCancellationRequested || !OperatingSystem.IsWindows()) return;
            if (action == "Спящий режим")
                Process.Start(new ProcessStartInfo("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0") { CreateNoWindow = true, UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
        }
        catch (OperationCanceledException) { PostActionCountdown = ""; }
        catch (Exception error) { PostActionCountdown = ""; Status = Friendly(error); }
        finally { if (ReferenceEquals(postActionCts, cts)) postActionCts = null; }
    }

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (released || IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        UpdateReleaseUrl = "";
        UpdateStatus = "Проверяем обновления…";
        try
        {
            var result = await UpdateCheckService.CheckAsync(AppInfo.DisplayVersion, lifetime.Token);
            if (result.IsUpdateAvailable)
            {
                UpdateStatus = $"Доступна версия {result.LatestVersion} (текущая {result.CurrentVersion}).";
                UpdateReleaseUrl = result.ReleaseUrl;
            }
            else
            {
                UpdateStatus = $"Установлена последняя версия ({result.CurrentVersion}).";
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { UpdateStatus = ""; }
        catch (Exception error) { UpdateStatus = $"Не удалось проверить обновления: {error.Message}"; }
        finally { IsCheckingUpdate = false; }
    }

    [RelayCommand]
    private void OpenUpdateRelease()
    {
        if (!UpdateCheckService.IsSafeReleaseUrl(UpdateReleaseUrl)) return;
        try { Process.Start(new ProcessStartInfo(UpdateReleaseUrl) { UseShellExecute = true }); }
        catch (Exception error) { UpdateStatus = Friendly(error); }
    }
}
