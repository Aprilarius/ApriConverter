namespace ApriConverter.Core.Models;

/// <summary>One queued/running/finished upscale. Mirrors DownloadJob's shape deliberately — same
/// JobStatus enum, same Id/OutputFilePath/ProgressPercent/Eta/ErrorMessage fields — so the
/// Upscale screen's queue/progress UI can reuse the same visual and interaction patterns already
/// established for Convert/Compress/Download.</summary>
public sealed class UpscaleJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public required string SourceFilePath { get; init; }
    public required UpscaleMode Mode { get; init; }
    public required UpscaleMultiplier Multiplier { get; init; }
    public required UpscaleResolution Resolution { get; init; }
    public required string OutputFilePath { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public double ProgressPercent { get; set; }
    public TimeSpan? Eta { get; set; }
    public double Fps { get; set; }
    public string? ErrorMessage { get; set; }
}
