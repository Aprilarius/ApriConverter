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
}
