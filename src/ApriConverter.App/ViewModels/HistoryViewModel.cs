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
public sealed record HistoryEntry(string FileName, string TargetLabel, long SizeBytes, bool Succeeded, DateTime FinishedAt, string OutputFilePath);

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
        Entries.Insert(0, new HistoryEntry(
            FileName: item.FileName,
            TargetLabel: item.TargetLabel,
            SizeBytes: item.SourceSizeBytes,
            Succeeded: item.Status == JobStatus.Completed,
            FinishedAt: DateTime.Now,
            OutputFilePath: item.OutputFilePath));
    }

    [RelayCommand]
    private void OpenOutputFolder(HistoryEntry entry)
    {
        if (!File.Exists(entry.OutputFilePath)) return;
        _revealInExplorer(entry.OutputFilePath);
    }
}
