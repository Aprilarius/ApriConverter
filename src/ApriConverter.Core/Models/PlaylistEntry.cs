namespace ApriConverter.Core.Models;

/// <summary>One video inside a playlist, as enumerated by yt-dlp's flat-playlist listing —
/// enough to queue it as its own DownloadJob without a second network round-trip per entry.</summary>
public sealed record PlaylistEntry(string Url, string Title);
