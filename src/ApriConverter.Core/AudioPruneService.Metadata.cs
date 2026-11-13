using System.Globalization;
using System.Text.Json;

namespace Apriconverter.Core;

public sealed partial class AudioPruneService
{
    internal sealed record Stream(int Index, string Type, string Codec, bool Cover, string Language, string Title, StreamProperties Properties, string Flags, bool Default, string AttachmentHash, long? Bitrate, string Filename, string Mime, int Channels);
    internal sealed record Chapter(double Start, double End, string Title);
    internal sealed record Description(Stream[] Streams, Chapter[] Chapters, double Offset, string Title);
    internal sealed record StreamProperties(string Channels, string SampleRate, string ChannelLayout, string Width, string Height, string PixelFormat, string AspectRatio, string Transfer, string Primaries, string ColorSpace, string ColorRange, string Filename, string Mime, string Rotation);
    private static string Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) ? value.ToString() : "";
    private static double? Number(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && double.IsFinite(result) ? result : null;
    private async Task<Description> Describe(string path, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        string metadata;
        try {
            metadata = await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_streams", "-show_format", "-show_chapters", "-show_data_hash", "sha256", "-of", "json", path], timeout.Token);
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            throw new InvalidOperationException("Чтение метаданных превысило 30 секунд. Проверьте доступность исходника и повторите попытку.");
        }
        using var json = JsonDocument.Parse(metadata);
        var root = json.RootElement;
        var chapters = root.GetProperty("chapters").EnumerateArray().Select(chapter => new Chapter(Number(Text(chapter, "start_time")) ?? throw new InvalidOperationException("Не прочитано начало главы."), Number(Text(chapter, "end_time")) ?? throw new InvalidOperationException("Не прочитан конец главы."), chapter.TryGetProperty("tags", out var tags) ? Text(tags, "title") : "")).ToArray();
        var streams = new List<Stream>();
        foreach (var item in root.GetProperty("streams").EnumerateArray()) {
            var type = Text(item, "codec_type"); var codec = Text(item, "codec_name");
            // QuickTime's chapter data track is regenerated from chapters, not a media stream.
            if (type == "data" && codec == "bin_data" && Text(item, "codec_tag_string") == "text" && chapters.Length > 0) continue;
            if (type is not ("video" or "audio" or "subtitle" or "attachment")) throw new InvalidOperationException("Неподдержанный поток: " + type + ". Ничего не исключено автоматически.");
            var hasTags = item.TryGetProperty("tags", out var tags); var flags = item.GetProperty("disposition");
            var cover = Text(flags, "attached_pic") == "1";
            var bitrateText = Text(item, "bit_rate");
            if (bitrateText.Length == 0 && hasTags) bitrateText = Text(tags, "BPS") is { Length: > 0 } bps ? bps : Text(tags, "BPS-eng");
            var title = StreamMetadata.Title(item);
            // Title is normalized across title/handler_name and container tag casing.
            var rotation = "";
            if (item.TryGetProperty("side_data_list", out var side)) foreach (var data in side.EnumerateArray()) {
                var kind = Text(data, "side_data_type");
                if (kind.Contains("DOVI", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Копирование Dolby Vision с выбором звука пока не проверено. Используйте существующий MKV remux со всеми дорожками.");
                if (data.TryGetProperty("rotation", out var angle)) rotation = angle.ToString();
            }
            streams.Add(new(item.GetProperty("index").GetInt32(), type, codec, cover, hasTags ? StreamMetadata.Tag(tags, "language") : "", title, new StreamProperties(Text(item, "channels"), Text(item, "sample_rate"), Text(item, "channel_layout"), Text(item, "width"), Text(item, "height"), Text(item, "pix_fmt"), Text(item, "sample_aspect_ratio"), Text(item, "color_transfer"), Text(item, "color_primaries"), Text(item, "color_space"), Text(item, "color_range"), hasTags ? Text(tags, "filename") : "", hasTags ? Text(tags, "mimetype") : "", rotation),
                string.Join('|', flags.EnumerateObject().Where(flag => flag.Name != "default" && flag.Value.ToString() != "0").OrderBy(flag => flag.Name).Select(flag => flag.Name)),
                Text(flags, "default") == "1", Text(item, "extradata_hash"), long.TryParse(bitrateText, out var bitrate) && bitrate > 0 ? bitrate : null, hasTags ? Text(tags, "filename") : "", hasTags ? Text(tags, "mimetype") : "", int.TryParse(Text(item, "channels"), out var channels) ? channels : 0));
        }
        var format = root.GetProperty("format");
        return new(streams.ToArray(), chapters, Number(Text(format, "start_time")) ?? 0, format.TryGetProperty("tags", out var formatTags) ? Text(formatTags, "title") : "");
    }
    public async Task<IReadOnlyList<PruneAudioTrack>> ReadTracksAsync(string path, CancellationToken token = default)
    {
        using var sourceLock = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var description = await Describe(path, token);
        return description.Streams.Where(stream => stream.Type == "audio").Select((stream, index) => new PruneAudioTrack(index,
            string.Join(" · ", new[] { $"№{index + 1}", stream.Language.Length == 0 ? "язык не указан" : stream.Language, stream.Title, stream.Codec.ToUpperInvariant(), stream.Channels > 0 ? $"{stream.Channels} кан." : "", stream.Default ? "основная" : "" }.Where(part => part.Length > 0)), stream.Default, stream.Bitrate, stream.Channels) { Language = stream.Language, Title = stream.Title, Codec = stream.Codec }).ToArray();
    }
}
