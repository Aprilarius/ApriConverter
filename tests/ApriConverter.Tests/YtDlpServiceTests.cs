using ApriConverter.YtDlp;
using FluentAssertions;
using Xunit;

namespace ApriConverter.Tests;

public class YtDlpServiceTests
{
    [Fact]
    public void ParseVideoInfoJson_SingleVideo_ReturnsTitleDurationAndThumbnail()
    {
        const string json = """
        {
            "title": "Big Buck Bunny",
            "duration": 596.5,
            "thumbnail": "https://example.com/thumb.jpg"
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.IsPlaylist.Should().BeFalse();
        info.Title.Should().Be("Big Buck Bunny");
        info.Duration.Should().Be(TimeSpan.FromSeconds(596.5));
        info.ThumbnailUrl.Should().Be("https://example.com/thumb.jpg");
        info.PlaylistEntries.Should().BeEmpty();
    }

    [Fact]
    public void ParseVideoInfoJson_SingleVideo_MissingDurationAndThumbnail_DefaultsGracefully()
    {
        const string json = """{ "title": "Live Stream" }""";

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.Duration.Should().Be(TimeSpan.Zero);
        info.ThumbnailUrl.Should().BeNull();
    }

    [Fact]
    public void ParseVideoInfoJson_Playlist_ExpandsEntriesById()
    {
        // Real --flat-playlist shape: entries carry "id" (preferred) — reconstructed into a full
        // watch URL, since "id" is the more reliable field across extractor versions.
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "id": "abc123", "title": "First video" },
                { "id": "def456", "title": "Second video" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.IsPlaylist.Should().BeTrue();
        info.PlaylistEntries.Should().HaveCount(2);
        info.PlaylistEntries[0].Url.Should().Be("https://www.youtube.com/watch?v=abc123");
        info.PlaylistEntries[0].Title.Should().Be("First video");
        info.PlaylistEntries[1].Url.Should().Be("https://www.youtube.com/watch?v=def456");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntryWithoutId_FallsBackToUrlField()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "url": "https://www.youtube.com/watch?v=xyz789", "title": "Only-url entry" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries.Should().ContainSingle();
        info.PlaylistEntries[0].Url.Should().Be("https://www.youtube.com/watch?v=xyz789");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntry_CarriesDurationAndThumbnailWhenPresent()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "id": "abc123", "title": "First video", "duration": 125.0, "thumbnail": "https://example.com/1.jpg" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries[0].Duration.Should().Be(TimeSpan.FromSeconds(125));
        info.PlaylistEntries[0].ThumbnailUrl.Should().Be("https://example.com/1.jpg");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntry_MissingDurationAndThumbnail_AreNull()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "id": "abc123", "title": "First video" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries[0].Duration.Should().BeNull();
        info.PlaylistEntries[0].ThumbnailUrl.Should().BeNull();
    }

    [Fact]
    public void ParseVideoInfoJson_NoSingularThumbnailField_FallsBackToLastOfThumbnailsArray()
    {
        // yt-dlp lists "thumbnails" smallest-to-largest — the last entry is the highest resolution.
        const string json = """
        {
            "title": "No Singular Thumbnail",
            "thumbnails": [
                { "url": "https://example.com/small.jpg" },
                { "url": "https://example.com/large.jpg" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.ThumbnailUrl.Should().Be("https://example.com/large.jpg");
    }

    [Fact]
    public void ParseVideoInfoJson_PlaylistEntryWithNeitherIdNorUrl_IsSkipped()
    {
        const string json = """
        {
            "_type": "playlist",
            "title": "My Playlist",
            "entries": [
                { "title": "Broken entry" },
                { "id": "good1", "title": "Good entry" }
            ]
        }
        """;

        var info = YtDlpService.ParseVideoInfoJson(json);

        info.PlaylistEntries.Should().ContainSingle();
        info.PlaylistEntries[0].Title.Should().Be("Good entry");
    }
}
