namespace ApriConverter.Core;

public static class SizeEstimator
{
    private const double ContainerOverheadFactor = 0.02;

    public static long EstimateBytes(TimeSpan duration, int videoBitrateKbps, int audioBitrateKbps)
    {
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (videoBitrateKbps < 0)
            throw new ArgumentOutOfRangeException(nameof(videoBitrateKbps));
        if (audioBitrateKbps < 0)
            throw new ArgumentOutOfRangeException(nameof(audioBitrateKbps));

        var totalKbps = videoBitrateKbps + audioBitrateKbps;
        var rawBytes = totalKbps * 1000.0 / 8.0 * duration.TotalSeconds;
        return (long)Math.Round(rawBytes * (1 + ContainerOverheadFactor));
    }

    public static int CalculateBitrateForTargetSize(TimeSpan duration, long targetSizeBytes, int audioBitrateKbps)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (targetSizeBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(targetSizeBytes));
        if (audioBitrateKbps < 0)
            throw new ArgumentOutOfRangeException(nameof(audioBitrateKbps));

        var totalKbpsBudget = targetSizeBytes * 8.0 / 1000.0 / duration.TotalSeconds / (1 + ContainerOverheadFactor);
        var videoBitrateKbps = (int)Math.Round(totalKbpsBudget - audioBitrateKbps);
        return Math.Max(100, videoBitrateKbps);
    }
}
