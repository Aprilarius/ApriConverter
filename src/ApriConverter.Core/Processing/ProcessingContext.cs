namespace Apriconverter.Core.Processing;

/// <summary>Platform-neutral service composition adapted from NexaConvert 1.5.2.</summary>
public sealed class ProcessingContext
{
    public string ToolsDirectory { get; }
    public string DataDirectory { get; }
    public string DownloadDirectory { get; }
    public HardwareAccelerationService Hardware { get; } = new();
    public PerformanceAutopilotService Autopilot { get; }
    public PartialRecoveryService Recovery { get; }
    public MediaDownloaderService Downloader { get; }
    public ProcessingContext(string toolsDirectory, string dataDirectory, string downloadDirectory)
    {
        ToolsDirectory = Path.GetFullPath(toolsDirectory);
        DataDirectory = Path.GetFullPath(dataDirectory);
        DownloadDirectory = Path.GetFullPath(downloadDirectory);
        Autopilot = new(this); Recovery = new(this); Downloader = new(this);
    }
}

public sealed class MediaFileItem
{
    public required string SourcePath { get; init; }
    public required string Name { get; init; }
    public long FileSizeBytes { get; init; }
    public double DurationSeconds { get; init; }
    public double CompressionLevel { get; init; }
    public bool IsSelected { get; init; } = true;
    public static bool IsAudio(string path) => new[] { ".mp3", ".aac", ".m4a", ".wav", ".flac", ".ogg", ".opus", ".wma", ".aiff" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
