using System.Collections.Concurrent;

namespace Apriconverter.Core;

/// <summary>Watches a local directory for newly dropped media files and emits them once their size stabilizes.</summary>
public sealed class WatchFolderService : IDisposable
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".ts", ".m2ts", ".mts",
        ".wmv", ".mpg", ".mpeg", ".flv", ".vob", ".ogv", ".3gp", ".mxf",
        ".mp3", ".aac", ".wav", ".flac", ".m4a", ".ogg", ".opus", ".wma", ".aiff"
    };

    private readonly object sync = new();
    private readonly ConcurrentDictionary<string, (long Ticks, long Length)> processed = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> pending = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? watcher;
    private CancellationTokenSource? lifetime;
    private string? outputDirectory;
    private bool disposed;

    public bool IsRunning { get { lock (sync) return watcher != null; } }
    public string? WatchedFolder { get { lock (sync) return watcher?.Path; } }
    public event Action<string>? FileReady;

    public void Start(string watchFolder, string outputFolder)
    {
        if (string.IsNullOrWhiteSpace(watchFolder) || !Path.IsPathFullyQualified(watchFolder) || !Directory.Exists(watchFolder))
            throw new ArgumentException("Укажите существующую папку для автоматического отслеживания.");
        if (string.IsNullOrWhiteSpace(outputFolder) || !Path.IsPathFullyQualified(outputFolder))
            throw new ArgumentException("Укажите корректную папку результата.");

        var normalizedWatch = Path.TrimEndingDirectorySeparator(Path.GetFullPath(watchFolder));
        var normalizedOutput = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputFolder));
        if (string.Equals(normalizedWatch, normalizedOutput, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Папка наблюдения и папка результата не должны совпадать.");

        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            StopCore();
            outputDirectory = normalizedOutput;
            lifetime = new CancellationTokenSource();
            var token = lifetime.Token;
            var fsw = new FileSystemWatcher(normalizedWatch)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };
            fsw.Created += (_, e) => ScheduleFile(e.FullPath, token);
            fsw.Renamed += (_, e) => ScheduleFile(e.FullPath, token);
            watcher = fsw;
        }
    }

    public void Stop()
    {
        lock (sync) StopCore();
    }

    private void StopCore()
    {
        if (watcher != null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
            watcher = null;
        }
        if (lifetime != null)
        {
            try { lifetime.Cancel(); } catch (ObjectDisposedException) { }
            lifetime.Dispose();
            lifetime = null;
        }
        pending.Clear();
        processed.Clear();
    }

    private void ScheduleFile(string fullPath, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return;
        var name = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal) || name.StartsWith(".apri-job-", StringComparison.OrdinalIgnoreCase))
            return;
        var ext = Path.GetExtension(fullPath);
        if (!SupportedExtensions.Contains(ext)) return;
        if (outputDirectory != null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(fullPath) ?? ""), outputDirectory, StringComparison.OrdinalIgnoreCase))
            return;
        if (!pending.TryAdd(fullPath, 0)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                long previousSize = -1;
                var stableTicks = 0;
                var idleAttempts = 0;
                var deadline = DateTime.UtcNow.AddMinutes(30);
                while (idleAttempts < 30 && DateTime.UtcNow < deadline && !token.IsCancellationRequested)
                {
                    await Task.Delay(500, token).ConfigureAwait(false);
                    if (!File.Exists(fullPath)) return;
                    long currentSize;
                    try
                    {
                        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                        currentSize = stream.Length;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        stableTicks = 0;
                        continue;
                    }

                    if (currentSize > 0 && currentSize == previousSize)
                    {
                        if (++stableTicks >= 3)
                        {
                            var stamp = (File.GetLastWriteTimeUtc(fullPath).Ticks, currentSize);
                            if (processed.TryGetValue(fullPath, out var seen) && seen == stamp) return;
                            if (processed.Count > 2000) processed.Clear();
                            processed[fullPath] = stamp;
                            FileReady?.Invoke(fullPath);
                            return;
                        }
                    }
                    else
                    {
                        if (currentSize > previousSize) idleAttempts = 0;
                        else idleAttempts++;
                        previousSize = currentSize;
                        stableTicks = 0;
                    }
                }
            }
            catch (OperationCanceledException) { }
            finally { pending.TryRemove(fullPath, out _); }
        }, token);
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            StopCore();
        }
    }
}
