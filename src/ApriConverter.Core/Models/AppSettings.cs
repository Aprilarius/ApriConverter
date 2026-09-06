namespace ApriConverter.Core.Models;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public string Language { get; set; } = "ru";
    public string? DefaultOutputFolder { get; set; }
    public string? FFmpegPath { get; set; }
    public string? FFprobePath { get; set; }
    public string? LastPresetName { get; set; }
}
