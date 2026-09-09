namespace ApriConverter.Core.Models;

public enum PresetCategory { Quality, Device, Social }

public sealed record Preset
{
    public required string Name { get; init; }
    public required PresetCategory Category { get; init; }
    public required string Description { get; init; }
    public required EncodingSettings Settings { get; init; }
}
