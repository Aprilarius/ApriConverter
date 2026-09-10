using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApriConverter.App.ViewModels;

/// <summary>One finished conversion, shown in the History table.
/// Session-only for Phase 1 (not persisted to disk across app restarts) — a JSON-backed
/// history log is a reasonable Phase 2+ addition once the format is worth committing to.</summary>
public sealed record HistoryEntry(string FileName, string TargetLabel, long SizeBytes, bool Succeeded, DateTime FinishedAt, string OutputFilePath, string? ErrorMessage = null);

public partial class HistoryViewModel : ObservableObject
{
    /// <summary>action is the process launcher — defaults to a real "explorer.exe /select,"
    /// call, overridable in tests so they never actually spawn Explorer.</summary>
    private readonly Action<string> _revealInExplorer;

    public ObservableCollection<HistoryEntry> Entries { get; } = new();

    [ObservableProperty] private string _searchText = string.Empty;

    public HistoryViewModel(Action<string>? revealInExplorer = null)
    {
        _revealInExplorer = revealInExplorer ?? (path => Process.Start("explorer.exe", $"/select,\"{path}\""));
        Entries.CollectionChanged += (_, _) => OnPropertyChanged(nameof(FilteredEntries));
    }

    /// <summary>What the History table actually binds to — Entries filtered by SearchText
    /// (case-insensitive substring match on the file name). Previously SearchText was bound to
    /// a TextBox but never consumed anywhere, so typing into the search box did nothing.</summary>
    public IEnumerable<HistoryEntry> FilteredEntries => string.IsNullOrWhiteSpace(SearchText)
        ? Entries
        : Entries.Where(e => e.FileName.Contains(SearchText, StringComparison.OrdinalIgnoreCase));

    partial void OnSearchTextChanged(string value) => OnPropertyChanged(nameof(FilteredEntries));

    /// <summary>Wires up so every job the queue finishes is recorded here automatically.</summary>
    public void TrackQueue(QueueViewModel queue)
    {
        queue.JobFinished += (_, item) => Add(item);
    }

    /// <summary>Same as TrackQueue, for the Download screen — a separate overload because
    /// DownloadJobItemViewModel isn't a JobItemViewModel (different underlying job shape; see
    /// DownloadQueueViewModel's own class comment for why they aren't unified). Previously
    /// missing entirely: nothing ever called this, so a finished download never appeared in
    /// History at all, with no search/size/"open folder" for it anywhere in the app.</summary>
    public void TrackDownloadQueue(DownloadQueueViewModel queue)
    {
        queue.JobFinished += (_, item) => Add(item);
    }

    /// <summary>Same as TrackQueue/TrackDownloadQueue, for the Upscale screen — wired in from
    /// the very first commit this type exists (MainViewModel), unlike Download's equivalent
    /// event, which shipped without this and needed a retrofit later in the same session.</summary>
    public void TrackUpscaleQueue(UpscaleQueueViewModel queue)
    {
        queue.JobFinished += (_, item) => Add(item);
    }

    private void Add(JobItemViewModel item)
    {
        var succeeded = item.Status == JobStatus.Completed;
        Entries.Insert(0, new HistoryEntry(
            FileName: item.FileName,
            TargetLabel: item.TargetLabel,
            // The RESULT's size, not the source's — previously this was item.SourceSizeBytes,
            // which for Compress (the entire point of which is a smaller file) meant every
            // History row showed the size the file was BEFORE compressing, making it impossible
            // to tell whether compression did anything at all. Falls back to the source size
            // only when there's no real output to measure (a failed job).
            SizeBytes: succeeded ? SafeFileLength(item.OutputFilePath, item.SourceSizeBytes) : item.SourceSizeBytes,
            Succeeded: succeeded,
            FinishedAt: DateTime.Now,
            OutputFilePath: item.OutputFilePath,
            ErrorMessage: item.ErrorMessage));
    }

    private void Add(DownloadJobItemViewModel item)
    {
        var succeeded = item.Status == JobStatus.Completed;
        Entries.Insert(0, new HistoryEntry(
            FileName: item.Title,
            TargetLabel: item.FormatLabel,
            // A download has no separate "source" size to fall back to — a failed/cancelled
            // download's partial output is always deleted by DownloadQueueViewModel.RunJobAsync,
            // so there is nothing left on disk to measure for a failed entry either way.
            SizeBytes: succeeded ? SafeFileLength(item.OutputFilePath, 0) : 0,
            Succeeded: succeeded,
            FinishedAt: DateTime.Now,
            OutputFilePath: item.OutputFilePath,
            ErrorMessage: item.ErrorMessage));
    }

    private void Add(UpscaleJobItemViewModel item)
    {
        var succeeded = item.Status == JobStatus.Completed;
        Entries.Insert(0, new HistoryEntry(
            FileName: item.FileName,
            TargetLabel: item.MetaLabel,
            // An upscale has no separate "source" size to fall back to for a failed entry — a
            // failed/cancelled job's partial output is always deleted by
            // UpscaleQueueViewModel.RunJobAsync, same reasoning as the Download equivalent.
            SizeBytes: succeeded ? SafeFileLength(item.OutputFilePath, 0) : 0,
            Succeeded: succeeded,
            FinishedAt: DateTime.Now,
            OutputFilePath: item.OutputFilePath,
            ErrorMessage: item.ErrorMessage));
    }

    private static long SafeFileLength(string path, long fallback)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : fallback; }
        catch (IOException) { return fallback; }
        catch (UnauthorizedAccessException) { return fallback; }
    }

    [RelayCommand]
    private void OpenOutputFolder(HistoryEntry entry)
    {
        if (!File.Exists(entry.OutputFilePath)) return;
        _revealInExplorer(entry.OutputFilePath);
    }
}
