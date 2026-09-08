namespace ApriConverter.Core.Models;

public sealed record BenchmarkResult(string EncoderLabel, double RealtimeMultiplier);

public sealed record BenchmarkReport(IReadOnlyList<BenchmarkResult> Results, int RecommendedConcurrency);
