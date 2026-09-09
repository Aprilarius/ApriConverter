using ApriConverter.YtDlp;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class YtDlpProgressParserTests
{
    private readonly YtDlpProgressParser _parser = new();

    [Fact]
    public void TryParse_RealIntermediateLine_ParsesPercentSpeedAndEta()
    {
        // Captured from a real yt-dlp run (see session notes) — not hand-guessed.
        var result = _parser.TryParse("[download]   0.5% of  218.53KiB at  918.59KiB/s ETA 00:00");

        result.Should().NotBeNull();
        result!.PercentComplete.Should().Be(0.5);
        result.TotalBytes.Should().Be((long)(218.53 * 1024));
        result.SpeedBytesPerSecond.Should().BeApproximately(918.59 * 1024, 1);
        result.Eta.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void TryParse_RealFinalLine_UsesInsteadOfAt_StillParsesPercentAndSpeed()
    {
        // Final line format differs: "in <time> at <speed>" instead of "at <speed> ETA <time>".
        var result = _parser.TryParse("[download] 100% of  218.53KiB in 00:00:00 at 4.79MiB/s");

        result.Should().NotBeNull();
        result!.PercentComplete.Should().Be(100);
        result.SpeedBytesPerSecond.Should().BeApproximately(4.79 * 1024 * 1024, 1);
        // No "ETA" token on the final line, so no ETA should be reported.
        result.Eta.Should().BeNull();
    }

    [Fact]
    public void TryParse_UnknownSpeedAndEta_ReturnsZeroSpeedAndNullEta()
    {
        // An early progress update can report "Unknown" for speed/ETA before yt-dlp has enough
        // samples to estimate them.
        var result = _parser.TryParse("[download]   0.0% of  218.53KiB at  Unknown B/s ETA Unknown");

        result.Should().NotBeNull();
        result!.SpeedBytesPerSecond.Should().Be(0);
        result.Eta.Should().BeNull();
    }

    [Fact]
    public void TryParse_LineWithoutDownloadProgress_ReturnsNull()
    {
        _parser.TryParse("[youtube] Extracting URL: https://www.youtube.com/watch?v=abc123").Should().BeNull();
    }

    [Theory]
    [InlineData("[download]   1.0% of ~218.53KiB at  918.59KiB/s ETA 00:10")] // approximate-size "~" prefix
    public void TryParse_ApproximateSizePrefix_StillParses(string line)
    {
        _parser.TryParse(line).Should().NotBeNull();
    }

    [Fact]
    public void TryParse_DecimalUnits_NotBinary_ComputesBytesWithBase1000()
    {
        var result = _parser.TryParse("[download]  50.0% of  1.00MB at  100.00KB/s ETA 00:05");

        result.Should().NotBeNull();
        result!.TotalBytes.Should().Be(1_000_000);
        result.SpeedBytesPerSecond.Should().BeApproximately(100_000, 1);
    }
}
