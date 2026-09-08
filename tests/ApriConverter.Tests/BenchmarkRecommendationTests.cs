using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class BenchmarkRecommendationTests
{
    [Theory]
    [InlineData(4, false, 1)]   // 4/4 = 1
    [InlineData(8, false, 2)]   // 8/4 = 2
    [InlineData(16, false, 4)]  // 16/4 = 4
    [InlineData(2, false, 1)]   // max(1, 0) = 1
    public void RecommendedConcurrency_CpuOnly_DividesByFour(int logicalProcessorCount, bool hardwareAvailable, int expected)
    {
        BenchmarkRecommendation.RecommendedConcurrency(logicalProcessorCount, hardwareAvailable).Should().Be(expected);
    }

    [Theory]
    [InlineData(4, true, 2)]    // 4/2 = 2
    [InlineData(2, true, 1)]    // max(1, 1) = 1
    [InlineData(16, true, 3)]   // min(3, 8) = 3, capped
    public void RecommendedConcurrency_HardwareAvailable_DividesByTwoUpToThree(int logicalProcessorCount, bool hardwareAvailable, int expected)
    {
        BenchmarkRecommendation.RecommendedConcurrency(logicalProcessorCount, hardwareAvailable).Should().Be(expected);
    }

    [Fact]
    public void RecommendedConcurrency_ZeroProcessors_Throws()
    {
        var act = () => BenchmarkRecommendation.RecommendedConcurrency(0, false);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
