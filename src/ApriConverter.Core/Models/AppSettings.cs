namespace ApriConverter.Core.Models;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Light";
    public string Language { get; set; } = "ru";
    public string? DefaultOutputFolder { get; set; }
    public string? FFmpegPath { get; set; }
    public string? FFprobePath { get; set; }
    public string? LastPresetName { get; set; }

    // Performance/behavior preferences (Settings screen). GpuAcceleration and
    // SimultaneousConversions are fully wired into the encoding pipeline as of Phase 2
    // (see QueueViewModel.Configure, OutputSettingsViewModel.RefreshHardwareAccel).
    // DeleteOriginalsAfterConversion and NotifyWhenBatchFinishes are consumed by
    // QueueViewModel.RunJobAsync (delete-after-convert guard, batch-finished callback).
    public bool GpuAcceleration { get; set; } = true;
    public int SimultaneousConversions { get; set; } = 1;
    public bool DeleteOriginalsAfterConversion { get; set; }
    public bool NotifyWhenBatchFinishes { get; set; } = true;
    public string PreferredHardwareAccel { get; set; } = "Auto"; // "Auto" | "None" | "Nvenc" | "QuickSync" | "Amf"
    public int? MaxCpuThreads { get; set; } // null = don't limit, let ffmpeg choose
    public string ProcessPriority { get; set; } = "Normal"; // "Idle" | "BelowNormal" | "Normal" | "AboveNormal" | "High"
    public int MaxSimultaneousGpuJobs { get; set; } = 1;
}
