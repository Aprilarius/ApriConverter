using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class SizeEstimatorTests
{
    [Fact]
    public void EstimateBytes_OneMinuteAt5000Kbps_ReturnsExpectedSizeWithOverhead()
    {
        // (5000 kbps video + 128 kbps audio) * 1000 / 8 * 60s = 38,460,000 bytes raw
        // + 2% container overhead = 39,229,200
        var result = SizeEstimator.EstimateBytes(TimeSpan.FromMinutes(1), 5000, 128);

        result.Should().Be(39_229_200);
    }

    [Fact]
    public void EstimateBytes_ZeroDuration_ReturnsZero()
    {
        SizeEstimator.EstimateBytes(TimeSpan.Zero, 5000, 128).Should().Be(0);
    }

    [Theory]
    [InlineData(-1)]
    public void EstimateBytes_NegativeVideoBitrate_Throws(int videoBitrateKbps)
    {
        var act = () => SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(10), videoBitrateKbps, 128);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void EstimateBytes_NegativeDuration_Throws()
    {
        var act = () => SizeEstimator.EstimateBytes(TimeSpan.FromSeconds(-1), 5000, 128);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void CalculateBitrateForTargetSize_TypicalCase_ReturnsExpectedBitrate()
    {
        // 25 MB target, 60s duration, 128 kbps audio.
        // totalKbpsBudget = 25*1024*1024*8/1000/60/1.02 = 3,425.84 kbps (approx)
        // videoBitrate = 3425.84 - 128 = 3,297.84 (rounded to 3298)
        var result = SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromSeconds(60), 25L * 1024 * 1024, 128);

        result.Should().BeCloseTo(3298, 5);
    }

    [Fact]
    public void CalculateBitrateForTargetSize_RoundTripsWithEstimateBytes_ApproximatelyMatchesTarget()
    {
        var duration = TimeSpan.FromMinutes(2);
        const long targetSizeBytes = 50L * 1024 * 1024;
        const int audioBitrateKbps = 128;

        var videoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(duration, targetSizeBytes, audioBitrateKbps);
        var estimatedBytes = SizeEstimator.EstimateBytes(duration, videoBitrateKbps, audioBitrateKbps);

        estimatedBytes.Should().BeCloseTo(targetSizeBytes, (ulong)(targetSizeBytes / 100)); // within 1%
    }

    [Fact]
    public void CalculateBitrateForTargetSize_VeryLowTargetSize_ClampsToMinimumBitrate()
    {
        var result = SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.FromMinutes(10), 1024, 128);

        result.Should().Be(100);
    }

    [Fact]
    public void CalculateBitrateForTargetSize_ZeroDuration_Throws()
    {
        var act = () => SizeEstimator.CalculateBitrateForTargetSize(TimeSpan.Zero, 25L * 1024 * 1024, 128);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
