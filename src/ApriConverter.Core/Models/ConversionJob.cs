namespace ApriConverter.Core.Models;

public enum JobStatus { Queued, Running, Paused, Completed, Failed, Cancelled }

public sealed class ConversionJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public required MediaFile Source { get; init; }
    public required EncodingSettings Encoding { get; set; }
    public required string OutputFilePath { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public double ProgressPercent { get; set; }
    public TimeSpan? Eta { get; set; }
    public string? ErrorMessage { get; set; }
    public EditSettings? Edit { get; set; }

    /// <summary>Live encoding stats from the most recent ConversionProgress report — ffmpeg's own
    /// output frame rate and its realtime-speed multiplier (e.g. 2.3x means encoding 2.3 seconds
    /// of output per wall-clock second). Parsed by FFmpegProgressParser since the beginning but
    /// previously discarded the moment they reached QueueViewModel's progress callback.</summary>
    public double Fps { get; set; }
    public double Speed { get; set; }

    /// <summary>True once SetJobEncoding has been called for this job (per-row format dialog,
    /// or the Edit screen's Compression bitrate override) — RunJobAsync's per-run resync from
    /// global defaults must skip a job with this set, or the override would be silently
    /// discarded the moment the job actually starts.</summary>
    public bool HasEncodingOverride { get; set; }
}
