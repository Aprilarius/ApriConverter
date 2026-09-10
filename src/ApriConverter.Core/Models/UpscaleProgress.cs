namespace ApriConverter.Core.Models;

public sealed record UpscaleProgress(double PercentComplete, int CurrentFrame, int TotalFrames, double Fps, TimeSpan? Eta);
