using ApriConverter.App.Utilities;
using ApriConverter.Core;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

/// <summary>Guards the seam this class exists for: job.ErrorMessage previously came straight
/// from FFmpegErrorTranslator.Translate, which returned hardcoded Russian text regardless of
/// the selected UI language. Every FFmpegErrorKind must resolve through Strings, not fall
/// through to a literal.</summary>
public class FFmpegErrorMessagesTests
{
    [Theory]
    [InlineData(FFmpegErrorKind.FileNotFound)]
    [InlineData(FFmpegErrorKind.CorruptedData)]
    [InlineData(FFmpegErrorKind.MissingMoovAtom)]
    [InlineData(FFmpegErrorKind.PermissionDenied)]
    [InlineData(FFmpegErrorKind.UnrecognizedOption)]
    [InlineData(FFmpegErrorKind.Unknown)]
    public void For_EveryKind_ReturnsANonEmptyLocalizedMessage(FFmpegErrorKind kind)
    {
        FFmpegErrorMessages.For(kind).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Translate_RawOutput_ClassifiesThenLocalizes()
    {
        FFmpegErrorMessages.Translate("Permission denied").Should().Be(FFmpegErrorMessages.For(FFmpegErrorKind.PermissionDenied));
    }
}
