using System.Collections.ObjectModel;
using System.IO;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

/// <summary>One finished conversion, shown in the History table.
/// Session-only for Phase 1 (not persisted to disk across app restarts) — a JSON-backed
/// history log is a reasonable Phase 2+ addition once the format is worth committing to.</summary>
public sealed record HistoryEntry(string FileName, string TargetLabel, long SizeBytes, bool Succeeded, DateTime FinishedAt);

public partial class HistoryViewModel : ObservableObject
{
    public ObservableCollection<HistoryEntry> Entries { get; } = new();

    [ObservableProperty] private string _searchText = string.Empty;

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
            FinishedAt: DateTime.Now));
    }
}
