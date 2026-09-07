namespace ApriConverter.Core.Models;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Light";
    public string Language { get; set; } = "ru";
    public string? DefaultOutputFolder { get; set; }
    public string? FFmpegPath { get; set; }
    public string? FFprobePath { get; set; }
    public string? LastPresetName { get; set; }

    // Performance/behavior preferences (Settings screen). Persisted now; most are not yet
    // consumed by the encoding pipeline — GPU acceleration and concurrency land in Phase 2,
    // "delete originals"/"notify on finish" in later phases. Saving them now means nothing
    // is lost once that wiring exists.
    public bool GpuAcceleration { get; set; } = true;
    public int SimultaneousConversions { get; set; } = 1;
    public bool DeleteOriginalsAfterConversion { get; set; }
    public bool NotifyWhenBatchFinishes { get; set; } = true;
    public string PreferredHardwareAccel { get; set; } = "Auto"; // "Auto" | "None" | "Nvenc" | "QuickSync" | "Amf"
    public int? MaxCpuThreads { get; set; } // null = don't limit, let ffmpeg choose
    public string ProcessPriority { get; set; } = "Normal"; // "Idle" | "BelowNormal" | "Normal" | "AboveNormal" | "High"
    public int MaxSimultaneousGpuJobs { get; set; } = 1;
}
