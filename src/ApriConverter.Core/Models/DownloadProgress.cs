namespace ApriConverter.Core.Models;

public sealed record DownloadProgress(double PercentComplete, long DownloadedBytes, long? TotalBytes, double SpeedBytesPerSecond, TimeSpan? Eta);
