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
}
