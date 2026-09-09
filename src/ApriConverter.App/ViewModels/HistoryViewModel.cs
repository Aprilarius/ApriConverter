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
