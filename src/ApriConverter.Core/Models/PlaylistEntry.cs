namespace ApriConverter.Core.Models;

/// <summary>One video inside a playlist, as enumerated by yt-dlp's flat-playlist listing —
/// enough to queue it as its own DownloadJob without a second network round-trip per entry.
/// Duration/ThumbnailUrl are best-effort: flat-playlist listings don't always carry them (unlike
/// a single-video --dump-single-json, which reliably does), so both are nullable and a missing
/// value just means that queue row falls back to the generic icon with no duration label.</summary>
public sealed record PlaylistEntry(string Url, string Title, TimeSpan? Duration = null, string? ThumbnailUrl = null);
