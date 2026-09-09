using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class FFmpegErrorTranslatorTests
{
    [Theory]
    [InlineData("in.mp4: No such file or directory", FFmpegErrorKind.FileNotFound)]
    [InlineData("Invalid data found when processing input", FFmpegErrorKind.CorruptedData)]
    [InlineData("moov atom not found", FFmpegErrorKind.MissingMoovAtom)]
    [InlineData("Permission denied", FFmpegErrorKind.PermissionDenied)]
    [InlineData("Unrecognized option 'foo'", FFmpegErrorKind.UnrecognizedOption)]
    public void Classify_KnownPattern_ReturnsMatchingKind(string rawOutput, FFmpegErrorKind expected)
    {
        FFmpegErrorTranslator.Classify(rawOutput).Should().Be(expected);
    }

    [Fact]
    public void Classify_UnknownError_ReturnsUnknown()
    {
        FFmpegErrorTranslator.Classify("some obscure internal ffmpeg error we've never seen")
            .Should().Be(FFmpegErrorKind.Unknown);
    }
}
