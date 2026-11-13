using System.Globalization;
using System.Text.Json;

namespace Apriconverter.Core;

/// <summary>Container-independent names; user metadata is never localized.</summary>
internal static class StreamMetadata
{
    internal static string Tag(JsonElement tags, string name)
    {
        if (tags.ValueKind != JsonValueKind.Object) return "";
        foreach (var tag in tags.EnumerateObject())
            if (tag.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return tag.Value.ToString();
        return "";
    }

    internal static string Title(JsonElement stream)
    {
        if (!stream.TryGetProperty("tags", out var tags)) return "";
        var title = Tag(tags, "title");
        if (title.Length > 0) return title;
        var handler = Tag(tags, "handler_name");
        // A default handler is special only for its own stream kind. For example,
        // "VideoHandler" can be a deliberate audio-track name.
        var type = stream.GetProperty("codec_type").GetString();
        return (type, handler) switch {
            ("audio", "SoundHandler" or "Core Media Audio") => "",
            ("video", "VideoHandler") => "",
            ("subtitle", "SubtitleHandler") => "",
            _ => handler
        };
    }

    internal static void AddTitle(List<string> arguments, string stream, string title, bool mp4)
    {
        if (title.Length == 0) return;
        arguments.AddRange(["-metadata:s:" + stream, "title=" + title]);
        if (mp4) arguments.AddRange(["-metadata:s:" + stream, "handler_name=" + title]);
    }

    internal static void AddTitles(List<string> arguments, IEnumerable<JsonElement> streams, bool mp4)
    {
        foreach (var (type, selector) in new[] { ("video", "v"), ("audio", "a"), ("subtitle", "s") }) {
            var index = 0;
            foreach (var stream in streams.Where(s => s.GetProperty("codec_type").GetString() == type && !IsCover(s)))
                AddTitle(arguments, selector + ":" + (index++).ToString(CultureInfo.InvariantCulture), Title(stream), mp4);
        }
    }

    internal static bool IsCover(JsonElement stream) => stream.TryGetProperty("disposition", out var flags)
        && flags.TryGetProperty("attached_pic", out var cover) && cover.ToString() == "1";

    internal static void VerifyTitles(IEnumerable<JsonElement> source, IEnumerable<JsonElement> output)
    {
        foreach (var type in new[] { "video", "audio", "subtitle" }) {
            IEnumerable<string> Names(IEnumerable<JsonElement> streams) => streams
                .Where(s => s.GetProperty("codec_type").GetString() == type && !IsCover(s)).Select(Title);
            if (!Names(source).SequenceEqual(Names(output)))
                throw new InvalidOperationException("Результат изменил название дорожки.");
        }
    }
}
