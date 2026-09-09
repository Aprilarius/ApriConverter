namespace ApriConverter.Core.Models;

/// <summary>One queued/running/finished download. Mirrors ConversionJob's shape deliberately —
/// same JobStatus enum, same Id/OutputFilePath/ProgressPercent/Eta/ErrorMessage fields — so the
/// Download screen's queue/progress UI can reuse the exact same visual and interaction patterns
/// as Convert/Compress instead of inventing a parallel vocabulary for the same concepts.</summary>
public sealed class DownloadJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public required string Url { get; init; }
    public required string Title { get; set; }
    public required DownloadFormat Format { get; init; }
    public required VideoQuality Quality { get; init; }
    public required string OutputFilePath { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public double ProgressPercent { get; set; }
    public TimeSpan? Eta { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>Transfer stats from the most recent DownloadProgress report — bytes downloaded so
    /// far in the current stream, the current stream's total size (yt-dlp reports these per
    /// video/audio stream separately for a bestvideo+bestaudio download, so both can visibly
    /// reset partway through a two-stream job), and the current instantaneous speed.</summary>
    public long DownloadedBytes { get; set; }
    public long? TotalBytes { get; set; }
    public double SpeedBytesPerSecond { get; set; }
}
