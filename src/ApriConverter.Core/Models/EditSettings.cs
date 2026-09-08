namespace ApriConverter.Core.Models;

public enum RotationDegrees { None, Rotate90, Rotate180, Rotate270 }

public sealed record EditSettings
{
    public IReadOnlyList<TrimSegment> TrimSegments { get; init; } = Array.Empty<TrimSegment>();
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

    private readonly double _speedFactor = 1.0;
    public double SpeedFactor
    {
        get => _speedFactor;
        init => _speedFactor = value is >= 0.5 and <= 2.0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "SpeedFactor must be between 0.5 and 2.0 (ffmpeg's atempo filter only supports this range in a single instance).");
    }

    public TimeSpan EffectiveOutputDuration(TimeSpan sourceDuration)
    {
        var trimmedDuration = TrimSegments.Count > 0
            ? TimeSpan.FromSeconds(TrimSegments.Sum(s => Math.Max(0, (s.End - s.Start).TotalSeconds)))
            : sourceDuration;
        var speed = SpeedFactor > 0 ? SpeedFactor : 1.0;
        return TimeSpan.FromSeconds(trimmedDuration.TotalSeconds / speed);
    }

    private const double SpeedFactorDefault = 1.0;
    private const double SpeedFactorTolerance = 0.001;

    public bool HasSpeedChange => Math.Abs(SpeedFactor - SpeedFactorDefault) > SpeedFactorTolerance;
}
