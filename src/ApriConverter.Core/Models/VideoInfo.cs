namespace ApriConverter.Core.Models;

/// <summary>Metadata fetched from a URL before actually downloading anything — lets the UI show
/// a real title/duration/thumbnail immediately after pasting a link, and lets the queue expand a
/// playlist URL into one DownloadJob per video instead of one opaque "playlist" job.</summary>
public sealed record VideoInfo(
    string Title,
    TimeSpan Duration,
    string? ThumbnailUrl,
    bool IsPlaylist,
    IReadOnlyList<PlaylistEntry> PlaylistEntries);
