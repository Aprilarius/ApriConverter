using ApriConverter.Video2x;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class Video2xProgressParserTests
{
    private readonly Video2xProgressParser _parser = new();

    [Fact]
    public void TryParse_RealCapturedLine_ParsesFrameCountsAndPercent()
    {
        // Captured from a real video2x 6.4.0 run against a synthetic 20-frame clip (see the
        // design spec for the full capture) — the line is prefixed with a literal ANSI
        // "clear line" escape sequence ("\x1b[K") immediately after a carriage return.
        var line = "\x1b[Kframe=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.CurrentFrame.Should().Be(4);
        result.TotalFrames.Should().Be(20);
        result.PercentComplete.Should().Be(20.0);
    }

    [Fact]
    public void TryParse_FpsIsInf_FallsBackToZeroInsteadOfThrowing()
    {
        // Real edge case on very short clips: video2x prints "fps=inf" (too few frames for a
        // stable rate). double.TryParse with InvariantCulture does not accept the literal
        // "inf" (only "Infinity"), so this must fail gracefully, not throw or crash the batch.
        var line = "\x1b[Kframe=4/20 (20.00%); fps=inf; elapsed=00:00:00; remaining=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Fps.Should().Be(0);
    }

    [Fact]
    public void TryParse_RemainingField_ParsesAsEta()
    {
        var line = "\x1b[Kframe=10/20 (50.00%); fps=25.5; elapsed=00:00:01; remaining=00:01:23";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Eta.Should().Be(new TimeSpan(0, 0, 1, 23));
    }

    [Fact]
    public void TryParse_ValidFps_ParsesCorrectly()
    {
        var line = "\x1b[Kframe=15/20 (75.00%); fps=29.97; elapsed=00:00:02; remaining=00:00:01";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Fps.Should().BeApproximately(29.97, 0.001);
    }

    [Fact]
    public void TryParse_LineWithoutFrameToken_ReturnsNull()
    {
        _parser.TryParse("[2026-09-10 07:58:03] [info] Video2X version 6.4.0").Should().BeNull();
    }

    [Fact]
    public void TryParse_MissingRemainingField_ReturnsNullEta()
    {
        var line = "\x1b[Kframe=4/20 (20.00%); fps=10.0; elapsed=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.Eta.Should().BeNull();
    }

    [Fact]
    public void TryParse_ZeroTotalFrames_ReturnsZeroPercentInsteadOfThrowing()
    {
        var line = "\x1b[Kframe=0/0 (0.00%); fps=0; elapsed=00:00:00; remaining=00:00:00";

        var result = _parser.TryParse(line);

        result.Should().NotBeNull();
        result!.PercentComplete.Should().Be(0);
    }
}
