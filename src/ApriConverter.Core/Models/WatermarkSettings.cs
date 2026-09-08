namespace ApriConverter.Core.Models;

public enum WatermarkPosition { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public sealed record WatermarkSettings
{
    public required string ImagePath { get; init; }
    public WatermarkPosition Position { get; init; } = WatermarkPosition.BottomRight;
    public double Scale { get; init; } = 0.15;
    public double Opacity { get; init; } = 1.0;
    public int MarginPx { get; init; } = 16;
}
