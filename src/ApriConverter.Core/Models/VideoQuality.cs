namespace ApriConverter.Core.Models;

/// <summary>A target video resolution ceiling for downloads — yt-dlp picks the best available
/// stream at or below this height, or the single best stream overall for Best.</summary>
public enum VideoQuality
{
    Best,
    P2160,
    P1440,
    P1080,
    P720,
    P480,
    P360
}
