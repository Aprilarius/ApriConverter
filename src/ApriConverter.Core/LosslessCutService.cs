using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Apriconverter.Core;

public enum LosslessContainer { Mkv, Mp4 }
public sealed record LosslessCutResult(string Path, double RequestedStart, double RequestedEnd, double Start, double End, double MeasuredDuration);

public sealed class LosslessCutPlan
{
    internal LosslessCutPlan(MediaInfo source, double requestedStart, double requestedEnd, double start, double end,
        long packets, LosslessContainer container, long stamp, LosslessCutService.Description description, double? seek, long analyzedPackets, bool bounded)
    { Source = source; RequestedStart = requestedStart; RequestedEnd = requestedEnd; Start = start; End = end; Packets = packets; Container = container; Stamp = stamp; Metadata = description; Seek = seek; AnalyzedPackets = analyzedPackets; IsBoundedAnalysis = bounded; }
    public MediaInfo Source { get; }
    public double RequestedStart { get; }
    public double RequestedEnd { get; }
    public double Start { get; }
    public double End { get; }
    public long Packets { get; }
    public LosslessContainer Container { get; }
    public long AnalyzedPackets { get; }
    public bool IsBoundedAnalysis { get; }
    internal long Stamp { get; }
    internal double? Seek { get; }
    internal LosslessCutService.Description Metadata { get; }
}

/// <summary>Independent, explicitly confirmed stream copy. Does not change EncodeOptions or queue/result state.</summary>
public sealed class LosslessCutService(string tools, EncodingResources? resources = null)
{
    private readonly MediaEngine engine = new(tools, resources: resources);
    private LosslessCutPlan? cachedPlan;
    internal sealed record CoverInfo(int Index, string Codec, string Name);
    internal sealed record Description(string[] Streams, JsonElement[] MediaStreams, string VideoCodec, double Offset, int Rotation, string Sar, CoverInfo[] Covers, int Attachments, int[] ChapterStreams);
    private sealed record Key(double Time, long Packet, double Dts);
    private sealed record Index(List<Key> Keys, long Packets, double First, double End);
    private static double Number(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
        ? number : throw new InvalidOperationException("Невозможно надёжно прочитать временные метки. Используйте точную обрезку.");
    private static InvalidOperationException Unsupported(string detail) => new(detail + " Используйте точную обрезку с перекодированием или другой контейнер.");
    private async Task<Description> Describe(string path, LosslessContainer container, CancellationToken token)
    {
        using var json = JsonDocument.Parse(await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_streams", "-show_format", "-show_chapters", "-of", "json", path], token));
        var allStreams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        static string Text(JsonElement item, string key) => item.TryGetProperty(key, out var value) ? value.ToString() : "";
        // QuickTime's chapter data track is regenerated from chapter metadata.
        // Other data streams remain unsupported; they must not disappear silently.
        var chapterStreams = json.RootElement.GetProperty("chapters").GetArrayLength() > 0
            ? allStreams.Where(item => Text(item, "codec_type") == "data" && Text(item, "codec_name") == "bin_data" && Text(item, "codec_tag_string") == "text").Select(item => item.GetProperty("index").GetInt32()).ToArray() : [];
        var streams = allStreams.Where(item => !chapterStreams.Contains(item.GetProperty("index").GetInt32())).ToArray();
        static bool Cover(JsonElement item) => item.TryGetProperty("disposition", out var flags) && Text(flags, "attached_pic") == "1";
        var videos = streams.Where(item => Text(item, "codec_type") == "video" && !Cover(item)).ToArray();
        if (videos.Length != 1) throw Unsupported("Быстрая обрезка поддерживает один основной видеопоток.");
        var video = videos[0];
        var covers = streams.Where(Cover).Select(item => new CoverInfo(item.GetProperty("index").GetInt32(), Text(item, "codec_name"),
            item.TryGetProperty("tags", out var tags) ? Text(tags, "filename") : "")).ToArray();
        if (covers.Any(cover => cover.Codec is not ("mjpeg" or "png"))) throw Unsupported("Для сохранения обложки нужен JPEG или PNG.");
        var codec = Text(video, "codec_name");
        if (codec is not ("h264" or "hevc" or "av1")) throw Unsupported("Для быстрой обрезки нужны H.264, HEVC или AV1.");
        if (container == LosslessContainer.Mp4 && streams.Any(item => Text(item, "codec_type") switch {
            "video" => false, "audio" => Text(item, "codec_name") is not ("aac" or "mp3" or "alac" or "ac3" or "eac3"),
            "subtitle" => Text(item, "codec_name") != "mov_text", _ => true }))
            throw Unsupported("Часть дорожек или вложений несовместима с MP4. Выберите MKV: дорожки не будут исключены молча.");
        var rotation = 0;
        if (video.TryGetProperty("side_data_list", out var side)) foreach (var item in side.EnumerateArray())
            if (item.TryGetProperty("rotation", out var angle) && angle.TryGetInt32(out var value)) rotation = (value % 360 + 360) % 360;
        var format = json.RootElement.GetProperty("format"); var offsetText = Text(format, "start_time");
        var offset = offsetText is "" or "N/A" ? 0 : Number(offsetText);
        return new(streams.Where(item => !Cover(item)).Select(item => Text(item, "codec_type") + ":" + Text(item, "codec_name")).ToArray(), streams.Where(item => !Cover(item) && Text(item,"codec_type") is "video" or "audio" or "subtitle").Select(item => item.Clone()).ToArray(), codec, offset, rotation, Text(video, "sample_aspect_ratio"),
            covers, streams.Count(item => Text(item, "codec_type") == "attachment"), chapterStreams);
    }
    private async Task<Index> Scan(string path, double offset, CancellationToken token, double? begin = null, double? finish = null)
    {
        var start = new ProcessStartInfo(engine.Ffprobe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8, RedirectStandardError = true };
        foreach (var argument in new[] { "-protocol_whitelist", "file,pipe", "-v", "error", "-select_streams", "V:0", "-show_packets", "-show_entries", "packet=pts_time,dts_time,duration_time,flags", "-of", "compact=p=0:nk=0" }) start.ArgumentList.Add(argument);
        if (begin != null || finish != null) { start.ArgumentList.Add("-read_intervals"); start.ArgumentList.Add((begin is double from ? (from + offset).ToString("0.#########", CultureInfo.InvariantCulture) : "") + "%" + (finish is double to ? (to + offset).ToString("0.#########", CultureInfo.InvariantCulture) : "")); }
        start.ArgumentList.Add(path);
        using var process = new Process { StartInfo = start }; process.Start(); (resources ?? EncodingResources.Default).Apply(process);
        using var registration = token.Register(() => Stop(process));
        var errors = process.StandardError.ReadToEndAsync();
        try {
            var keys = new List<Key>(); long packets = 0; double first = double.MaxValue, end = double.MinValue, previousDts = double.NegativeInfinity;
            while (await process.StandardOutput.ReadLineAsync(token) is { } line) {
                if (!line.Contains("pts_time=", StringComparison.Ordinal)) continue;
                var fields = line.Split('|').Select(value => value.Split('=', 2)).Where(value => value.Length == 2).ToDictionary(value => value[0], value => value[1]);
                var pts = Number(fields["pts_time"]) - offset; var duration = Number(fields.GetValueOrDefault("duration_time", "N/A"));
                if (duration <= 0) throw Unsupported("У видеопакета нет корректной длительности.");
                var dts = double.TryParse(fields.GetValueOrDefault("dts_time", "N/A"), NumberStyles.Float, CultureInfo.InvariantCulture, out var timestamp) && double.IsFinite(timestamp) ? timestamp - offset : double.NaN;
                if (double.IsFinite(dts)) { if (dts < previousDts - .000001) throw Unsupported("В исходнике есть разрыв DTS."); previousDts = dts; }
                if (fields.GetValueOrDefault("flags", "").Contains('K')) {
                    if (keys.Count >= 250_000) throw Unsupported("Слишком большой индекс ключевых кадров.");
                    if (keys.Count > 0 && pts <= keys[^1].Time) throw Unsupported("Неоднозначный порядок ключевых кадров.");
                    keys.Add(new(pts, packets, dts));
                }
                packets++; first = Math.Min(first, pts); end = Math.Max(end, pts + duration);
            }
            await process.WaitForExitAsync(token); token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidOperationException(await errors);
            if (packets == 0 || keys.Count == 0 || keys.Any(item => item.Time < first - .001)) throw Unsupported("Не найден пригодный индекс ключевых кадров.");
            return new(keys, packets, first, end);
        }
        finally { Stop(process); await process.WaitForExitAsync(CancellationToken.None); _ = await errors; }
    }
    private static void Stop(Process process) { try { if (!process.HasExited) process.Kill(true); } catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
    public async Task<LosslessCutPlan> AnalyzeAsync(string path, double requestedStart, double? requestedEnd, LosslessContainer container, CancellationToken token = default, bool fullScan = false)
    {
        token.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(container) || !double.IsFinite(requestedStart) || requestedStart < 0 || requestedEnd is double end && (!double.IsFinite(end) || end <= requestedStart)) throw new ArgumentException("Укажите корректное начало и конец в секундах.");
        using var sourceLock = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var stamp = File.GetLastWriteTimeUtc(path).Ticks;
        var cached = cachedPlan;
        if (cached != null && (!fullScan || !cached.IsBoundedAnalysis) && string.Equals(Path.GetFullPath(path), cached.Source.Path, StringComparison.OrdinalIgnoreCase)
            && cached.Source.Bytes == sourceLock.Length && cached.Stamp == stamp && cached.RequestedStart == requestedStart && (requestedEnd == null ? cached.RequestedEnd == cached.End : cached.RequestedEnd == requestedEnd) && cached.Container == container) return cached;
        cachedPlan = null;
        var source = await engine.ProbeAsync(path, token);
        if (source.IsAudioOnly) throw Unsupported("В исходнике нет видео.");
        if (container == LosslessContainer.Mp4 && source.IsDolbyVisionProfile5) throw Unsupported("Для Dolby Vision Profile 5 используйте MKV.");
        var description = await Describe(path, container, token);
        if (requestedStart >= source.Duration || requestedEnd > source.Duration + .05) throw new ArgumentException("Диапазон выходит за конец видеодорожки.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(fullScan ? 10 : 2));
        long analyzed = 0;
        foreach (var margin in fullScan ? new[] { double.PositiveInfinity } : new[] { 4d, 16d, 64d, 256d }) {
            double? begin = requestedStart > margin ? requestedStart - margin : null;
            double? stop = requestedEnd is double endTime && endTime + margin < source.Duration ? endTime + margin : null;
            var index = await Scan(path, description.Offset, timeout.Token, begin, stop); analyzed += index.Packets;
            var finish = requestedEnd ?? index.End;
            if (stop == null && (requestedStart >= index.End || finish > index.End + .001)) throw new ArgumentException("Диапазон выходит за конец видеодорожки.");
            var from = index.Keys.LastOrDefault(item => item.Time <= requestedStart + .000001);
            if (from == null && begin == null) from = index.Keys[0];
            var to = index.Keys.FirstOrDefault(item => item.Time >= finish - .000001);
            if (to == null && stop == null) to = new Key(index.End, index.Packets, double.NaN);
            if (from == null || to == null) continue;
            if (to.Time <= from.Time || to.Packet <= from.Packet || from.Time < -.001) throw Unsupported("Неподходящие временные метки или порядок GOP.");
            var atSourceBeginning = begin == null && from.Packet == 0;
            if (!atSourceBeginning && (!double.IsFinite(from.Dts) || from.Dts <= 0)) throw Unsupported("У ключевого кадра нет пригодного DTS.");
            var plan = new LosslessCutPlan(source, requestedStart, finish, Math.Max(0, from.Time), to.Time, to.Packet - from.Packet, container, stamp, description,
                atSourceBeginning ? null : Math.Max(0, from.Dts - .00001), analyzed, begin != null || stop != null);
            cachedPlan = plan; return plan;
        }
        throw new InvalidOperationException("В быстром поиске не удалось подтвердить границы. Запустите полный анализ или используйте точную обрезку.");
    }
    public async Task<LosslessCutResult> ExportAsync(LosslessCutPlan plan, string folder, IProgress<EncodeProgress>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Выберите абсолютный путь папки результата.");
        using var sourceLock = new FileStream(plan.Source.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (sourceLock.Length != plan.Source.Bytes || File.GetLastWriteTimeUtc(plan.Source.Path).Ticks != plan.Stamp) throw new InvalidOperationException("Исходник изменился. Повторите поиск ключевых кадров.");
        Directory.CreateDirectory(folder);
        var root = Path.GetPathRoot(Path.GetFullPath(folder));
        if (root != null && !root.StartsWith("\\\\", StringComparison.Ordinal)) { var drive = new DriveInfo(root); if (drive.IsReady && drive.AvailableFreeSpace < plan.Source.Bytes + Math.Max(16 * 1024 * 1024L, plan.Source.Bytes / 100)) throw new IOException("Недостаточно места для нового файла и безопасного запаса. Исходник не перезаписывается."); }
        var stage = Path.Combine(folder, ".apri-job-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        var extension = plan.Container == LosslessContainer.Mp4 ? ".mp4" : ".mkv"; var temporary = Path.Combine(stage, "cut" + extension);
        var ownedFiles = new List<string> { temporary };
        async Task<string> ExtractCover(string input, CoverInfo cover, string name) {
            var file = Path.Combine(stage, name + (cover.Codec == "png" ? ".png" : ".jpg")); ownedFiles.Add(file);
            await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", input, "-map", "0:" + cover.Index.ToString(CultureInfo.InvariantCulture), "-c", "copy", "-frames:v", "1", "-f", "image2", "-update", "1", file], token);
            return file;
        }
        try {
            var duration = plan.End - plan.Start;
            progress?.Report(new(0, "Копирование дорожек без перекодирования…")); token.ThrowIfCancellationRequested();
            // Output-side seek by DTS avoids demuxer preroll being counted as part of the clip.
            var arguments = new List<string> { "-v", "error", "-nostdin", "-n", "-i", plan.Source.Path };
            if (plan.Seek is double seekStart) arguments.AddRange(["-ss", seekStart.ToString("0.#########", CultureInfo.InvariantCulture)]);
            arguments.AddRange(["-t", duration.ToString("0.#########", CultureInfo.InvariantCulture), "-frames:v:0", plan.Packets.ToString(CultureInfo.InvariantCulture), "-map", "0", "-c", "copy", "-map_metadata", "0", "-map_chapters", "0", "-avoid_negative_ts", plan.Container == LosslessContainer.Mp4 ? "disabled" : "make_zero"]);
            foreach (var chapterStream in plan.Metadata.ChapterStreams) arguments.AddRange(["-map", "-0:" + chapterStream.ToString(CultureInfo.InvariantCulture)]);
            var coverFiles = new List<string>();
            for (var number = 0; number < plan.Metadata.Covers.Length; number++) {
                var cover = plan.Metadata.Covers[number]; var file = await ExtractCover(plan.Source.Path, cover, "source-cover-" + number); coverFiles.Add(file);
                arguments.AddRange(["-map", "-0:" + cover.Index.ToString(CultureInfo.InvariantCulture)]);
                if (plan.Container == LosslessContainer.Mkv) {
                    arguments.AddRange(["-attach", file,
                        "-metadata:s:t:" + (plan.Metadata.Attachments + number).ToString(CultureInfo.InvariantCulture), "mimetype=" + (cover.Codec == "png" ? "image/png" : "image/jpeg"),
                        "-metadata:s:t:" + (plan.Metadata.Attachments + number).ToString(CultureInfo.InvariantCulture), "filename=" + (string.IsNullOrWhiteSpace(cover.Name) ? "cover-" + number + Path.GetExtension(file) : cover.Name)]);
                }
            }
            StreamMetadata.AddTitles(arguments, plan.Metadata.MediaStreams, plan.Container == LosslessContainer.Mp4);
            if (plan.Container == LosslessContainer.Mp4) arguments.AddRange(["-movflags", "+faststart+disable_chpl"]);
            var copied = coverFiles.Count > 0 && plan.Container == LosslessContainer.Mp4 ? Path.Combine(stage, "without-covers.mp4") : temporary;
            if (copied != temporary) ownedFiles.Add(copied);
            arguments.Add(copied); await engine.RunToolAsync(engine.Ffmpeg, arguments, token);
            if (copied != temporary) {
                // Attach pictures after temporal trimming so output-side -ss cannot discard them.
                var attach = new List<string> { "-v", "error", "-nostdin", "-n", "-i", copied };
                foreach (var file in coverFiles) attach.AddRange(["-i", file]);
                attach.AddRange(["-map", "0", "-c", "copy", "-map_metadata", "0", "-map_chapters", "0"]);
                for (var number = 0; number < coverFiles.Count; number++) attach.AddRange(["-map", (number + 1).ToString(CultureInfo.InvariantCulture) + ":v:0", "-disposition:v:" + (number + 1).ToString(CultureInfo.InvariantCulture), "attached_pic"]);
                attach.AddRange(["-movflags", "+faststart+disable_chpl", temporary]); await engine.RunToolAsync(engine.Ffmpeg, attach, token);
            }
            progress?.Report(new(90, "Проверка дорожек, длительности и перемотки…")); token.ThrowIfCancellationRequested();
            var output = await engine.ProbeAsync(temporary, token); var description = await Describe(temporary, plan.Container, token);
            if (!plan.Metadata.Streams.SequenceEqual(description.Streams) || plan.Metadata.Rotation != description.Rotation || plan.Metadata.Sar != description.Sar)
                throw Unsupported("Результат не сохранил дорожки или геометрию исходника.");
            if (!plan.Metadata.MediaStreams.Select(StreamMetadata.Title).SequenceEqual(description.MediaStreams.Select(StreamMetadata.Title)))
                throw Unsupported("Результат изменил названия дорожек.");
            if (!plan.Metadata.Covers.Select(cover => cover.Codec).SequenceEqual(description.Covers.Select(cover => cover.Codec))) throw Unsupported("Контейнер не сохранил обложки.");
            for (var number = 0; number < description.Covers.Length; number++) {
                var actual = await ExtractCover(temporary, description.Covers[number], "result-cover-" + number);
                using var originalImage = File.OpenRead(coverFiles[number]); using var actualImage = File.OpenRead(actual);
                if (!SHA256.HashData(originalImage).SequenceEqual(SHA256.HashData(actualImage))) throw Unsupported("Изображение обложки изменилось.");
            }
            if (plan.Source.IsHdr && (output.ColorTransfer != plan.Source.ColorTransfer || output.ColorPrimaries != plan.Source.ColorPrimaries || output.ColorSpace != plan.Source.ColorSpace || output.ColorRange != plan.Source.ColorRange || output.IsDolbyVisionProfile5 != plan.Source.IsDolbyVisionProfile5 || output.Hdr10 != plan.Source.Hdr10))
                throw Unsupported("Контейнер не сохранил HDR-метаданные.");
            var index = await Scan(temporary, description.Offset, token);
            if (index.Packets != plan.Packets || index.Keys[0].Packet != 0 || index.First < -.001 || index.First > .25 || Math.Abs(index.End - index.First - duration) > .01)
                throw Unsupported("Видеопакеты результата не совпадают с согласованным диапазоном.");
            if (Math.Abs(output.Duration - duration) > Math.Max(.25, duration * .01)) throw Unsupported("Длительность контейнера не прошла проверку.");
            if (plan.Container == LosslessContainer.Mp4) await engine.ValidateMp4Async(temporary, duration, token, requireH264: false);
            var sourceFrame = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-xerror", "-nostdin", "-ss", Math.Max(0, plan.Start - .000001).ToString("0.#########", CultureInfo.InvariantCulture), "-threads", "1", "-i", plan.Source.Path, "-map", "0:V:0", "-frames:v", "1", "-an", "-sn", "-f", "framemd5", "-"], token);
            static string FrameHash(string text) => text.Split('\n').FirstOrDefault(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))?.Split(',')[^1].Trim() ?? "";
            foreach (var seek in new[] { 0d, Math.Max(0, duration * .9) }) {
                var decoded = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-xerror", "-err_detect", "explode", "-nostdin", "-noaccurate_seek", "-seek_timestamp", "1", "-ss", (description.Offset + index.First + seek).ToString("0.#########", CultureInfo.InvariantCulture), "-threads", "1", "-i", temporary, "-map", "0:V:0", "-frames:v", "1", "-an", "-sn", "-f", "framemd5", "-"], token);
                if (!decoded.Split('\n').Any(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))) throw Unsupported("Не удалось декодировать кадр результата.");
                if (seek == 0 && (FrameHash(sourceFrame).Length == 0 || FrameHash(sourceFrame) != FrameHash(decoded))) throw Unsupported("Начальный кадр не совпадает с согласованным диапазоном.");
            }
            token.ThrowIfCancellationRequested();
            for (var suffix = 1; ; suffix++) {
                var destination = OutputNames.Combine(folder, Path.GetFileNameWithoutExtension(plan.Source.Path), suffix == 1 ? "_cut" : $"_cut_{suffix}", extension);
                try { File.Move(temporary, destination, false); progress?.Report(new(100, "Обрезка сохранена")); return new(destination, plan.RequestedStart, plan.RequestedEnd, plan.Start, plan.End, output.Duration); }
                catch (IOException) when (File.Exists(destination)) { token.ThrowIfCancellationRequested(); }
            }
        }
        finally {
            foreach (var file in ownedFiles) try { File.Delete(file); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            try { Directory.Delete(stage, false); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
