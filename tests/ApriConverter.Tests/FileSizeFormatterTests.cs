using ApriConverter.App.Utilities;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

/// <summary>Guards the KB tier: previously any file under 1 MB (a short clip, a small audio
/// file, most test fixtures) rounded straight to "0 MB", which read as a broken/zero-byte file
/// rather than just a small one.</summary>
public class FileSizeFormatterTests
{
    [Theory]
    [InlineData(500, "0 KB")]
    [InlineData(109_609, "107 KB")]
    [InlineData(1_048_576, "1 MB")]
    [InlineData(5 * 1024 * 1024, "5 MB")]
    [InlineData((long)(2.5 * 1024 * 1024 * 1024), "2.5 GB")]
    public void Format_VariousSizes_UsesTheRightTier(long bytes, string expected)
    {
        FileSizeFormatter.Format(bytes).Should().Be(expected);
    }
}
