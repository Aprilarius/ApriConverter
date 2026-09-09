using ApriConverter.FFmpeg;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegProgressParserTests
{
    private readonly FFmpegProgressParser _parser = new();

    [Fact]
    public void TryParse_TypicalProgressLine_ReturnsParsedProgress()
    {
        const string line = "frame=  120 fps= 30 q=28.0 size=    2048kB time=00:00:04.00 bitrate=4194.3kbits/s speed=1.02x";
        var totalDuration = TimeSpan.FromSeconds(8);

        var progress = _parser.TryParse(line, totalDuration);

        progress.Should().NotBeNull();
        progress!.CurrentTime.Should().Be(TimeSpan.FromSeconds(4));
        progress.Fps.Should().Be(30);
        progress.Speed.Should().Be(1.02);
        progress.PercentComplete.Should().Be(50);
        progress.Eta.Should().NotBeNull();
        progress.Eta!.Value.TotalSeconds.Should().BeApproximately(3.92, 0.01);
    }

    [Fact]
    public void TryParse_FinalLsizeLine_StillParses()
    {
        const string line = "frame=  200 fps= 30 q=-1.0 Lsize=    4096kB time=00:00:08.00 bitrate=4096.0kbits/s speed=1.1x";

        var progress = _parser.TryParse(line, TimeSpan.FromSeconds(8));

        progress.Should().NotBeNull();
        progress!.PercentComplete.Should().Be(100);
    }

    [Fact]
    public void TryParse_NonProgressLine_ReturnsNull()
    {
        const string line = "Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'in.mp4':";

        _parser.TryParse(line, TimeSpan.FromSeconds(8)).Should().BeNull();
    }

    [Fact]
    public void TryParse_ZeroTotalDuration_ReturnsZeroPercentAndNoEta()
    {
        const string line = "frame=  10 fps= 25 q=28.0 size=     100kB time=00:00:00.40 bitrate=100.0kbits/s speed=1.0x";

        var progress = _parser.TryParse(line, TimeSpan.Zero);

        progress.Should().NotBeNull();
        progress!.PercentComplete.Should().Be(0);
        progress.Eta.Should().BeNull();
    }

    // The lines below are copied verbatim from a real ffmpeg run (N-125875-g5d4d3bdc61, a July
    // 2026 nightly) captured with its stderr redirected exactly the way FFmpegProcessRunner
    // redirects it (empirically confirmed the old single-sequence regex still matched all of
    // these — that was not the bug). Pinned down as fixture data anyway: the token-scan rewrite
    // below is deliberately NOT tied to one exact field order/set the way the old regex was,
    // since ffmpeg's stats-line format (this build added "elapsed=", which the old regex simply
    // happened to tolerate as trailing text) is not a stable contract — a future build adding,
    // removing, or reordering fields should not be able to silently stop progress from updating
    // the way a rigid whole-sequence regex could.
    [Fact]
    public void TryParse_RealFFmpegLineWithTrailingElapsedField_StillParses()
    {
        const string line = "frame=  104 fps=101 q=18.0 size=       0KiB time=00:00:03.40 bitrate=   0.1kbits/s speed=3.29x elapsed=0:00:01.03    ";

        var progress = _parser.TryParse(line, TimeSpan.FromSeconds(20));

        progress.Should().NotBeNull();
        progress!.CurrentTime.Should().Be(new TimeSpan(0, 0, 0, 3, 400));
        progress.Fps.Should().Be(101);
        progress.Speed.Should().Be(3.29);
        progress.PercentComplete.Should().BeApproximately(17.0, 0.1);
    }

    [Fact]
    public void TryParse_RealFinalLineWithSpaceBeforeSpeedValue_StillParses()
    {
        // "speed= 5.4x" — ffmpeg right-pads short values with a leading space here.
        const string line = "frame=  420 fps=163 q=11.0 size=     768KiB time=00:00:13.93 bitrate= 451.6kbits/s speed= 5.4x elapsed=0:00:02.57    ";

        var progress = _parser.TryParse(line, TimeSpan.FromSeconds(20));

        progress.Should().NotBeNull();
        progress!.Speed.Should().Be(5.4);
    }

    [Fact]
    public void TryParse_FieldsInADifferentOrder_StillParses()
    {
        // Field order is not part of ffmpeg's stable contract — a token scan must not care.
        const string line = "speed=2.0x time=00:00:05.00 frame=100 fps=30";

        var progress = _parser.TryParse(line, TimeSpan.FromSeconds(10));

        progress.Should().NotBeNull();
        progress!.CurrentTime.Should().Be(TimeSpan.FromSeconds(5));
        progress.Speed.Should().Be(2.0);
        progress.Fps.Should().Be(30);
    }

    [Fact]
    public void TryParse_TimeIsNotAvailableYet_ReturnsNullInsteadOfThrowing()
    {
        // Some encoders emit "time=N/A" on the very first update or two before real timing
        // stabilizes.
        const string line = "frame=1 fps=0.0 q=0.0 size=0kB time=N/A bitrate=N/A speed=N/A";

        var act = () => _parser.TryParse(line, TimeSpan.FromSeconds(10));

        act.Should().NotThrow();
        act().Should().BeNull();
    }

    [Fact]
    public void TryParse_MissingSpeedField_StillParsesWithZeroSpeedAndNoEta()
    {
        const string line = "frame=50 fps=25 time=00:00:02.00";

        var progress = _parser.TryParse(line, TimeSpan.FromSeconds(10));

        progress.Should().NotBeNull();
        progress!.Speed.Should().Be(0);
        progress.Eta.Should().BeNull();
        progress.PercentComplete.Should().Be(20);
    }
}
