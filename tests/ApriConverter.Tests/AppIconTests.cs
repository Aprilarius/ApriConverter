using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class AppIconTests
{
    private static string IconPath()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return Path.Combine(repoRoot, "src", "ApriConverter.App", "Assets", "app.ico");
    }

    [Fact]
    public void AppIcon_ExistsAndContainsSixSizes()
    {
        var path = IconPath();
        File.Exists(path).Should().BeTrue("the icon must be generated via tools/IconGenerator and committed");

        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        reader.ReadUInt16().Should().Be(0);      // reserved
        reader.ReadUInt16().Should().Be(1);      // type = icon
        var count = reader.ReadUInt16();
        count.Should().Be(6);
    }
}
