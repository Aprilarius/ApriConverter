namespace Apriconverter.Core.Processing;

public static class MediaSizeEstimator
{
    public static long EstimateOutputBytes(long sourceBytes, double compressionLevel)
    {
        if (sourceBytes <= 0)
        {
            return 0;
        }

        var savedFraction = Math.Clamp(compressionLevel, 0, 92) / 100d;
        var outputFraction = Math.Max(0.08d, 1d - savedFraction);
        return Math.Max(1, (long)Math.Round(sourceBytes * outputFraction));
    }

    public static long EstimateVideoOutputBytes(
        long sourceBytes,
        double compressionLevel,
        double durationSeconds,
        int audioKbps = 192,
        int minimumVideoKbps = 150)
    {
        var requestedBytes = EstimateOutputBytes(sourceBytes, compressionLevel);
        if (requestedBytes <= 0 || durationSeconds <= 0)
        {
            return requestedBytes;
        }

        var minimumBytes = EstimateFromBitrate(
            durationSeconds,
            minimumVideoKbps,
            audioKbps);
        return Math.Max(requestedBytes, minimumBytes);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    public static string FormatEstimate(long sourceBytes, double compressionLevel)
    {
        var estimate = EstimateOutputBytes(sourceBytes, compressionLevel);
        return estimate <= 0 ? "Awaiting file size…" : $"~ {FormatBytes(estimate)}";
    }

    public static long EstimateFromBitrate(double durationSeconds, int videoKbps, int audioKbps = 192)
    {
        if (durationSeconds <= 0 || videoKbps < 0 || videoKbps + audioKbps <= 0)
        {
            return 0;
        }

        const double containerOverhead = 1.01;
        var bytes = (videoKbps + Math.Max(0, audioKbps)) * 1000d / 8d
                    * durationSeconds * containerOverhead;
        return Math.Max(1, (long)Math.Round(bytes));
    }
}
