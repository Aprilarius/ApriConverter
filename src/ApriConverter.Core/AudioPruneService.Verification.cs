using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Apriconverter.Core;

public sealed partial class AudioPruneService
{
    private sealed record Digest(string Hash, long Count, long Bytes, double? First, double? End, string Timings);

    // Packet timelines live in the owned staging directory, not in RAM. Two complete reads
    // also verify payloads; every retained packet is checked before publishing the result.
    private async Task<Dictionary<int, Digest>> Digests(string path, string stage, string prefix, List<string> owned, CancellationToken token, Func<string, string>? allocate = null)
    {
        var start = new ProcessStartInfo(engine.Ffprobe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8, RedirectStandardError = true };
        foreach (var argument in new[] { "-protocol_whitelist", "file,pipe", "-v", "error", "-show_packets", "-show_data_hash", "sha256", "-show_entries", "packet=stream_index,pts_time,dts_time,duration_time,size,data_hash", "-of", "compact=p=0:nk=0", path }) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        supervisor.Start(process);
        (resources ?? EncodingResources.Default).Apply(process);
        using var cancel = token.Register(() => Stop(process));
        var errors = process.StandardError.ReadToEndAsync();
        var hashes = new Dictionary<int, IncrementalHash>();
        var counts = new Dictionary<int, long>();
        var sizes = new Dictionary<int, long>();
        var first = new Dictionary<int, double>();
        var end = new Dictionary<int, double>();
        var writers = new Dictionary<int, BinaryWriter>();
        var files = new Dictionary<int, string>();
        try {
            while (await process.StandardOutput.ReadLineAsync(token) is { } line) {
                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var field in line.Split('|')) {
                    var pair = field.Split('=', 2);
                    if (pair.Length == 2 && pair[0] is "stream_index" or "pts_time" or "dts_time" or "duration_time" or "size" or "data_hash") fields[pair[0]] = pair[1];
                }
                if (!fields.TryGetValue("stream_index", out var id)) continue;
                var hash = fields.GetValueOrDefault("data_hash", "");
                if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                    || !long.TryParse(fields.GetValueOrDefault("size"), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
                    || hash.Length != 71 || !hash.StartsWith("SHA256:", StringComparison.Ordinal) || hash.AsSpan(7).ContainsAnyExcept("0123456789abcdefABCDEF"))
                    throw new InvalidOperationException("Не удалось проверить содержимое пакетов.");
                if (!hashes.ContainsKey(index)) {
                    hashes[index] = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var name = prefix + "-" + index.ToString(CultureInfo.InvariantCulture) + ".timing";
                    var file = allocate?.Invoke(name) ?? Path.Combine(stage, name);
                    owned.Add(file); files[index] = file;
                    writers[index] = new BinaryWriter(new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None));
                }
                hashes[index].AppendData(Encoding.ASCII.GetBytes(hash + "\n"));
                counts[index] = checked(counts.GetValueOrDefault(index) + 1);
                sizes[index] = checked(sizes.GetValueOrDefault(index) + bytes);
                var pts = Number(fields.GetValueOrDefault("pts_time", ""));
                var duration = Number(fields.GetValueOrDefault("duration_time", ""));
                writers[index].Write(pts ?? double.NaN);
                writers[index].Write(Number(fields.GetValueOrDefault("dts_time", "")) ?? double.NaN);
                writers[index].Write(duration ?? double.NaN);
                if (pts is double time) {
                    first[index] = Math.Min(first.GetValueOrDefault(index, double.MaxValue), time);
                    end[index] = Math.Max(end.GetValueOrDefault(index, double.MinValue), time + (duration ?? 0));
                }
            }
            await process.WaitForExitAsync(token);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidOperationException(await errors);
            return hashes.ToDictionary(pair => pair.Key, pair => new Digest(Convert.ToHexString(pair.Value.GetHashAndReset()), counts[pair.Key], sizes[pair.Key], first.TryGetValue(pair.Key, out var from) ? from : null, end.TryGetValue(pair.Key, out var to) ? to : null, files[pair.Key]));
        } catch (OverflowException error) { throw new InvalidOperationException("Некорректный размер пакетов.", error); }
        finally {
            Stop(process);
            try { await process.WaitForExitAsync(CancellationToken.None); _ = await errors; }
            finally {
                IOException? flushError = null;
                foreach (var writer in writers.Values) {
                    try { writer.Dispose(); }
                    catch (IOException error) { flushError ??= error; }
                }
                foreach (var hash in hashes.Values) hash.Dispose();
                if (flushError != null && !token.IsCancellationRequested) throw new IOException("Не удалось сохранить временные метки для проверки. Результат не опубликован.", flushError);
            }
        }
    }


    // Reuse the complete packet/timeline proof for subtitle edits as well as audio pruning.
    internal async Task<(double First, double End, double Shift)> VerifyCopiedStreamsAsync(string source, string output,
        IReadOnlyList<(int Source, int Output)> pairs, OwnedJobStage stage, CancellationToken token)
    {
        if (pairs.Count == 0) throw new InvalidOperationException("Не удалось проверить длительность видеодорожки.");
        var before = await Digests(source, stage.Root, "source", [], token, stage.File);
        var after = await Digests(output, stage.Root, "output", [], token, stage.File);
        if (!before.TryGetValue(pairs[0].Source, out var video) || video.First == null || video.End == null
            || !after.TryGetValue(pairs[0].Output, out var result) || result.First == null || result.End == null)
            throw new InvalidOperationException("Не удалось проверить длительность видеодорожки.");
        var shift = result.First.Value - video.First.Value;
        foreach (var pair in pairs) {
            var hasBefore = before.TryGetValue(pair.Source, out var a);
            var hasAfter = after.TryGetValue(pair.Output, out var b);
            if (!hasBefore && !hasAfter) continue;
            if (!hasBefore || !hasAfter
                || a!.Hash != b!.Hash || a.Count != b.Count || a.Bytes != b.Bytes)
                throw new InvalidOperationException("Содержимое сохраняемого потока изменилось или потеряны пакеты. Результат не опубликован.");
            VerifyTimeline(a, b, shift, token);
        }
        return (result.First.Value, result.End.Value, shift);
    }

    private sealed record VerifiedVideo(double First, double End);

    private async Task<VerifiedVideo> VerifyOutputAsync(AudioPrunePlan plan, Stream[] retained, Stream[] audio, string temporary, string stage, List<string> owned, CancellationToken token)
    {
        var actual = await Describe(temporary, token); var output = await engine.ProbeAsync(temporary, token);
        if (actual.Streams.Length != retained.Length || actual.Title != plan.Description.Title) throw new InvalidOperationException("Контейнер не сохранил состав потоков/название.");
        var matches = MatchStreams(retained, actual.Streams);
        var before = await Digests(plan.Source.Path, stage, "source", owned, token);
        var after = await Digests(temporary, stage, "output", owned, token);
        var videoNumber = Array.FindIndex(retained, stream => stream.Type == "video" && !stream.Cover);
        if (!before.TryGetValue(retained[videoNumber].Index, out var sourceVideo) || sourceVideo.First == null || sourceVideo.End == null
            || !after.TryGetValue(matches[videoNumber].Index, out var outputVideo) || outputVideo.First == null || outputVideo.End == null)
            throw new InvalidOperationException("Не удалось проверить длительность видеодорожки.");
        var shift = outputVideo.First.Value - sourceVideo.First.Value;
        for (var number = 0; number < retained.Length; number++) {
            var expected = retained[number]; var result = matches[number];
            var isDefault = expected.Type == "audio" ? Array.IndexOf(audio, expected) == plan.PrimaryAudio : expected.Default;
            if (expected.Type != result.Type || expected.Codec != result.Codec || expected.Cover != result.Cover || expected.Language != result.Language || expected.Title != result.Title || expected.Properties != result.Properties || expected.Flags != result.Flags || isDefault != result.Default)
                throw new InvalidOperationException("Изменились свойства сохраняемого потока: " + expected.Index + ". Результат не опубликован.");
            if (expected.Type == "attachment") { if (expected.AttachmentHash.Length == 0 || expected.AttachmentHash != result.AttachmentHash) throw new InvalidOperationException("Изменилось вложение."); continue; }
            var hasOriginal = before.TryGetValue(expected.Index, out var original);
            var hasCopied = after.TryGetValue(result.Index, out var copied);
            if (expected.Type == "subtitle" && !hasOriginal && !hasCopied) continue;
            if (!hasOriginal || !hasCopied || original!.Hash != copied!.Hash || original.Count != copied.Count || original.Bytes != copied.Bytes)
                throw new InvalidOperationException("Содержимое сохраняемого потока изменилось или потеряны пакеты. Результат не опубликован.");
            if (!expected.Cover) VerifyTimeline(original, copied, shift, token);
        }
        if (actual.Chapters.Length != plan.Description.Chapters.Length || actual.Chapters.Where((chapter, index) => chapter.Title != plan.Description.Chapters[index].Title || Math.Abs(chapter.Start - plan.Description.Chapters[index].Start - shift) > .02 || Math.Abs(chapter.End - plan.Description.Chapters[index].End - shift) > .02).Any()) throw new InvalidOperationException("Главы не сохранены.");
        var expectedEnd = retained.Where(stream => !stream.Cover && stream.Type != "attachment").Select(stream => before.GetValueOrDefault(stream.Index)?.End).Where(end => end.HasValue).Max()!.Value + shift;
        // Some containers report an absolute end; others report a span from start_time.
        if (Math.Min(Math.Abs(output.Duration - expectedEnd), Math.Abs(output.Duration - (expectedEnd - actual.Offset))) > .25 || output.Hdr10 != plan.Source.Hdr10 || output.IsHdr != plan.Source.IsHdr || output.HasDolbyVision != plan.Source.HasDolbyVision || output.HasDynamicHdr != plan.Source.HasDynamicHdr) throw new InvalidOperationException("Не сохранены длительность или HDR-метаданные.");
        return new(outputVideo.First.Value, outputVideo.End.Value);
    }

    private static void VerifyTimeline(Digest before, Digest after, double shift, CancellationToken token)
    {
        using var original = new BinaryReader(File.OpenRead(before.Timings));
        using var copied = new BinaryReader(File.OpenRead(after.Timings));
        for (long packet = 0; packet < before.Count; packet++) {
            token.ThrowIfCancellationRequested();
            for (var field = 0; field < 3; field++) {
                var expected = original.ReadDouble();
                var actual = copied.ReadDouble();
                // A muxer may synthesize unavailable DTS/duration. Known timestamps must
                // retain their relative position, with tolerance for Matroska's 1 ms clock.
                if (double.IsFinite(expected) && double.IsFinite(actual) && Math.Abs(actual - expected - (field < 2 ? shift : 0)) > .003)
                    throw new InvalidOperationException("Изменилась синхронизация дорожек. Результат не опубликован.");
                if (field == 0 && double.IsFinite(expected) && !double.IsFinite(actual))
                    throw new InvalidOperationException("Потеряна синхронизация дорожек. Результат не опубликован.");
            }
        }
    }

    private static Stream[] MatchStreams(Stream[] expected, Stream[] actual)
    {
        if (expected.Length != actual.Length) throw new InvalidOperationException("Контейнер не сохранил состав потоков.");
        var remaining = actual.ToList();
        var matches = new List<Stream>();
        foreach (var stream in expected) {
            // Matroska muxers place attachments after media and may reorder cover resources.
            // Match those by identity, consuming every result exactly once.
            var match = stream.Cover || stream.Type == "attachment"
                ? remaining.FirstOrDefault(candidate => candidate.Cover == stream.Cover && candidate.Type == stream.Type && candidate.Codec == stream.Codec && candidate.Filename == stream.Filename && candidate.Mime == stream.Mime)
                : remaining.FirstOrDefault(candidate => !candidate.Cover && candidate.Type != "attachment");
            if (match == null) throw new InvalidOperationException("Контейнер не сохранил обложки/вложения.");
            matches.Add(match); remaining.Remove(match);
        }
        return matches.ToArray();
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
