using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Apriconverter.Core;

public sealed partial class MediaEngine
{
    internal sealed record RemuxCover(string Name, string Hash);

    private async Task<JsonDocument> ReadRemuxStreamsAsync(string path, CancellationToken token) => JsonDocument.Parse(
        await RunToolAsync(Ffprobe, ["-v", "error", "-show_chapters", "-show_entries", "stream=index,codec_name,codec_type,codec_tag_string:stream_disposition=attached_pic:stream_tags:chapter=id", "-of", "json", path], token));

    private static void EnsureRemuxDataSupported(JsonElement root)
    {
        var hasChapters = root.TryGetProperty("chapters", out var chapters) && chapters.GetArrayLength() > 0;
        foreach (var stream in root.GetProperty("streams").EnumerateArray()) {
            if (!stream.TryGetProperty("codec_type", out var type) || type.GetString() != "data") continue;
            if (hasChapters && stream.TryGetProperty("codec_name", out var codec) && codec.GetString() == "bin_data"
                && stream.TryGetProperty("codec_tag_string", out var tag) && tag.GetString() == "text") continue;
            throw new InvalidOperationException("Remux не поддерживает этот служебный поток. Он не будет исключён автоматически; исходник сохранён.");
        }
    }

    internal async Task EnsureRemuxDataSupportedAsync(string path, CancellationToken token)
    {
        using var document = await ReadRemuxStreamsAsync(path, token);
        EnsureRemuxDataSupported(document.RootElement);
    }

    private static bool IsCover(JsonElement stream) => stream.TryGetProperty("disposition", out var flags)
        && flags.TryGetProperty("attached_pic", out var attached) && attached.GetInt32() == 1;

    private async Task<string> ExtractRemuxCoverAsync(string source, JsonElement stream, string stage, string prefix, CancellationToken token)
    {
        var index = stream.GetProperty("index").GetInt32().ToString(CultureInfo.InvariantCulture);
        var path = Path.Combine(stage, prefix + "-" + index + ".image");
        await RunToolAsync(Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", source, "-map", "0:" + index, "-c", "copy", "-frames:v", "1", "-f", "image2", "-update", "1", path], token);
        return path;
    }

    private static string ImageHash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal async Task<RemuxCover[]> AddRemuxCoversAsync(string source, string stage, List<string> args, CancellationToken token)
    {
        using var document = await ReadRemuxStreamsAsync(source, token);
        EnsureRemuxDataSupported(document.RootElement);
        var streams = document.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var attachment = streams.Count(stream => stream.GetProperty("codec_type").GetString() == "attachment");
        var covers = new List<RemuxCover>();
        foreach (var stream in streams.Where(IsCover)) {
            var codec = stream.GetProperty("codec_name").GetString();
            if (codec is not ("mjpeg" or "png")) throw new InvalidOperationException("MKV remux поддерживает JPEG/PNG-обложки. Обложка другого типа не будет исключена автоматически.");
            var file = await ExtractRemuxCoverAsync(source, stream, stage, "source-cover", token);
            var index = stream.GetProperty("index").GetInt32().ToString(CultureInfo.InvariantCulture);
            args.AddRange(["-map", "-0:" + index, "-attach", file]);
            var selector = "-metadata:s:t:" + attachment.ToString(CultureInfo.InvariantCulture);
            var name = "cover-" + index + (codec == "png" ? ".png" : ".jpg");
            if (stream.TryGetProperty("tags", out var tags)) {
                foreach (var tag in tags.EnumerateObject()) args.AddRange([selector, tag.Name + "=" + tag.Value]);
                if (tags.TryGetProperty("filename", out var original) && !string.IsNullOrWhiteSpace(original.ToString())) name = original.ToString();
            }
            args.AddRange([selector, "filename=" + name, selector, "mimetype=" + (codec == "png" ? "image/png" : "image/jpeg")]);
            covers.Add(new(name, ImageHash(file))); attachment++;
        }
        return covers.ToArray();
    }

    internal async Task VerifyRemuxCoversAsync(string result, string stage, RemuxCover[] expected, CancellationToken token)
    {
        using var document = await ReadRemuxStreamsAsync(result, token);
        var covers = document.RootElement.GetProperty("streams").EnumerateArray().Where(IsCover).ToArray();
        if (covers.Length != expected.Length) throw new InvalidOperationException("MKV не сохранил обложки. Результат не опубликован.");
        var remaining = expected.ToList();
        foreach (var cover in covers) {
            var file = await ExtractRemuxCoverAsync(result, cover, stage, "result-cover", token);
            var name = cover.TryGetProperty("tags", out var tags) && tags.TryGetProperty("filename", out var filename) ? filename.ToString() : "";
            var hash = ImageHash(file);
            var match = remaining.FirstOrDefault(item => item.Name == name && item.Hash == hash);
            if (match == null) throw new InvalidOperationException("Обложка MKV изменилась. Результат не опубликован.");
            remaining.Remove(match);
        }
    }
}
