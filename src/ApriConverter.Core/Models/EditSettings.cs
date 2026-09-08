namespace ApriConverter.Core.Models;

public enum RotationDegrees { None, Rotate90, Rotate180, Rotate270 }

public sealed record EditSettings
{
    public TimeSpan? TrimStart { get; init; }
    public TimeSpan? TrimEnd { get; init; }
    public CropRect? Crop { get; init; }
    public WatermarkSettings? Watermark { get; init; }
    public string? SubtitleFilePath { get; init; }
    public int? AudioTrackIndex { get; init; }
    public bool MuteAudio { get; init; }
    public string? ReplacementAudioPath { get; init; }
    public double Brightness { get; init; }
    public double Contrast { get; init; }
    public double Saturation { get; init; }
    public RotationDegrees Rotation { get; init; } = RotationDegrees.None;
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
}
