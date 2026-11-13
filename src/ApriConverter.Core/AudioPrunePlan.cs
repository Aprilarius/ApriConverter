namespace Apriconverter.Core;

public sealed record PruneAudioTrack(int Index, string Label, bool IsDefault, long? Bitrate, int Channels)
{
    // Separate metadata lets presentation localize its labels without rewriting user titles.
    public string Language { get; init; } = "";
    public string Title { get; init; } = "";
    public string Codec { get; init; } = "";
}
public sealed record AudioPruneResult(string Path, long SourceBytes, long ResultBytes);
public sealed class AudioPrunePlan
{
    internal AudioPrunePlan(MediaInfo source, long stamp, AudioPruneService.Description description, int[] selected, int? primary, LosslessContainer container, long? estimatedBytes)
    { Source = source; Stamp = stamp; Description = description; SelectedAudio = Array.AsReadOnly(selected); PrimaryAudio = primary; Container = container; EstimatedBytes = estimatedBytes; }
    public MediaInfo Source { get; }
    public IReadOnlyList<int> SelectedAudio { get; }
    public int? PrimaryAudio { get; }
    public LosslessContainer Container { get; }
    public long? EstimatedBytes { get; }
    internal long Stamp { get; }
    internal AudioPruneService.Description Description { get; }
}

