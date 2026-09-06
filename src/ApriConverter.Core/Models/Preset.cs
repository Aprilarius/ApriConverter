namespace ApriConverter.Core.Models;

public sealed record Preset
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required EncodingSettings Settings { get; init; }
}
