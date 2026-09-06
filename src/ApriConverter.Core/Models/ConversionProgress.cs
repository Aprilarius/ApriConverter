namespace ApriConverter.Core.Models;

public sealed record ConversionProgress(double PercentComplete, TimeSpan CurrentTime, double Fps, double Speed, TimeSpan? Eta);
