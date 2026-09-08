namespace ApriConverter.Core.Models;

public sealed record MediaFile
{
    public required string FilePath { get; init; }
    public required TimeSpan Duration { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required string VideoCodecName { get; init; }
    public string? AudioCodecName { get; init; }
    public int AudioTrackCount { get; init; }
    public required long BitrateBps { get; init; }
    public required long FileSizeBytes { get; init; }
    public bool IsCorrupted { get; init; }
}
