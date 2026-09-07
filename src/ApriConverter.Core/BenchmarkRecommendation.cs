namespace ApriConverter.Core;

/// <summary>Recommends how many files to convert simultaneously, given the machine's core
/// count and whether a working hardware encoder was found. GPU encoding barely touches the
/// CPU, so the hardware-available case allows more concurrent jobs per core than pure-CPU
/// (libx264) encoding, which saturates cores quickly.</summary>
public static class BenchmarkRecommendation
{
    public static int RecommendedConcurrency(int logicalProcessorCount, bool hardwareAccelAvailable)
    {
        if (logicalProcessorCount < 1)
            throw new ArgumentOutOfRangeException(nameof(logicalProcessorCount));

        return hardwareAccelAvailable
            ? Math.Min(3, Math.Max(1, logicalProcessorCount / 2))
            : Math.Max(1, logicalProcessorCount / 4);
    }
}
