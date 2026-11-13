using Apriconverter.Core;
using Avalonia.Controls;

namespace Apriconverter.Desktop;

/// <summary>Called on the UI thread; pending imports wait for startup and active jobs.</summary>
public sealed class LaunchRequestHandler(SingleInstance instance, Window window, MainViewModel model)
{
    private long observedVersion;
    private bool importing;
    public bool Initialized { get; set; }

    public async Task ProcessPendingAsync()
    {
        var version = instance.RequestVersion;
        if (version != observedVersion) {
            observedVersion = version;
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
        if (!Initialized || importing || model.IsBusy) return;
        if (!instance.TryDequeue(out var paths) || paths.Length == 0) return;
        importing = true;
        try { await model.ImportAsync(MainWindow.ExpandMediaPaths(paths)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { model.Status = error.Message; }
        finally { importing = false; }
    }
}
