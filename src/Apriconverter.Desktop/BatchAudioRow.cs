using System.Collections.ObjectModel;
using System.ComponentModel;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apriconverter.Desktop;

public sealed record BatchTrackPreview(PruneTrackItem Track, bool Keep, bool Primary)
{
    public string DisplayLabel => UiText.T(Keep ? "Оставить" : "Удалить") + " · " + Track.DisplayLabel + (Primary ? " · " + UiText.T("основная") : "");
}

public partial class BatchAudioRow : ObservableObject
{
    public QueueItem Item { get; }
    public string Name => Item.Name;
    public ObservableCollection<PruneTrackItem> Tracks { get; } = [];
    public IEnumerable<PruneTrackItem> PrimaryChoices => Tracks.Where(x => x.IsSelected);
    internal IReadOnlyList<PruneAudioTrack>? Metadata { get; private set; }
    internal (long Bytes, long Stamp)? Fingerprint { get; private set; }
    internal AudioPrunePlan? Plan { get; set; }
    private ResolvedAudioRule? selection;
    internal ResolvedAudioRule? Selection { get => selection; set { selection = value; OnPropertyChanged(nameof(TrackPreview)); } }
    public IReadOnlyList<BatchTrackPreview> TrackPreview => selection is { IsValid: true } selected ? Tracks.Select(track => new BatchTrackPreview(track, selected.Selected.Contains(track.Index), selected.Primary == track.Index)).ToArray() : [];
    public event Action? Edited;
    private bool loadingTracks;
    private void NotifyEdited() { if (!loadingTracks) Edited?.Invoke(); }
    [ObservableProperty] private bool excluded;
    [ObservableProperty] private bool useManual;
    [ObservableProperty] private bool keepAll;
    [ObservableProperty] private bool manualSilent;
    [ObservableProperty] private PruneTrackItem? manualPrimary;
    [ObservableProperty] private string summary = "Загрузите дорожки.";
    [ObservableProperty] private string state = "";
    [ObservableProperty] private string estimate = "";
    [ObservableProperty] private string resultPath = "";
    public bool Completed => ResultPath.Length > 0;
    public BatchAudioRow(QueueItem item) => Item = item;
    internal void ClearLoaded() { Metadata = null; Fingerprint = null; }
    internal void SetTracks(IReadOnlyList<PruneAudioTrack> tracks, (long Bytes, long Stamp) fingerprint)
    {
        loadingTracks = true;
        try {
            foreach (var row in Tracks) row.PropertyChanged -= TrackChanged;
            Tracks.Clear(); Metadata = tracks; Fingerprint = fingerprint;
            foreach (var track in tracks) { var row = new PruneTrackItem(track); Tracks.Add(row); row.PropertyChanged += TrackChanged; }
            ManualPrimary = tracks.Count(x => x.IsDefault) == 1 ? Tracks.Single(x => tracks.Single(t => t.Index == x.Index).IsDefault) : Tracks.Count == 1 ? Tracks[0] : null;
            Refresh();
        } finally { loadingTracks = false; }
    }
    private void TrackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PruneTrackItem.IsSelected)) return;
        if (ManualPrimary?.IsSelected == false) ManualPrimary = null;
        Refresh(); NotifyEdited();
    }
    private void Refresh() => OnPropertyChanged(nameof(PrimaryChoices));
    partial void OnExcludedChanged(bool value) => NotifyEdited();
    partial void OnUseManualChanged(bool value) {
        var prior = Selection;
        if (value) { KeepAll = false; if (prior is { IsValid: true }) {
            foreach (var track in Tracks) track.IsSelected = prior.Selected.Contains(track.Index);
            ManualPrimary = Tracks.FirstOrDefault(x => x.Index == prior.Primary);
            ManualSilent = prior.Selected.Count == 0;
        } }
        NotifyEdited();
    }
    partial void OnKeepAllChanged(bool value) { if (value) UseManual = false; NotifyEdited(); }
    partial void OnManualSilentChanged(bool value) => NotifyEdited();
    partial void OnManualPrimaryChanged(PruneTrackItem? value) => NotifyEdited();
    partial void OnResultPathChanged(string value) => OnPropertyChanged(nameof(Completed));
    internal AudioLanguageRule ManualRule() => ManualSilent ? new(AudioRuleMode.Silent) : new(AudioRuleMode.Explicit,
        Indices: Tracks.Where(x => x.IsSelected).Select(x => x.Index).ToArray(), PrimaryIndex: ManualPrimary?.Index);
    internal void Detach() { foreach (var row in Tracks) row.PropertyChanged -= TrackChanged; Edited = null; }
}
