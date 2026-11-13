using System.Globalization;

namespace Apriconverter.Core;

/// <summary>Explicit stream selection, independent from EncodeOptions/remux/lossless cut.</summary>
public sealed partial class AudioPruneService
{
    private readonly ProcessSupervisor supervisor = new();
    private readonly MediaEngine engine;
    private readonly EncodingResources? resources;
    public AudioPruneService(string tools, EncodingResources? resources = null) { this.resources = resources; engine = new(tools, supervisor, resources); }
    public void Pause() => supervisor.Pause();
    public void Resume() => supervisor.Resume();
    public async Task<AudioPrunePlan> AnalyzeAsync(string path, IReadOnlyList<int> selectedAudio, bool noAudio, int? primaryAudio, LosslessContainer container, CancellationToken token = default)
    {
        if (!Enum.IsDefined(container)) throw new ArgumentException("Выберите контейнер.");
        using var sourceLock = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var stamp = File.GetLastWriteTimeUtc(path).Ticks;
        var source = await engine.ProbeAsync(path, token); var description = await Describe(path, token);
        if (source.HasDolbyVision || source.HasDynamicHdr) throw new InvalidOperationException("Выбор звука при Dolby Vision/динамическом HDR пока не проверен. Используйте MKV remux со всеми дорожками.");
        if (Path.GetExtension(path).ToLowerInvariant() is not (".mkv" or ".mp4")) throw new ArgumentException("Первый этап поддерживает исходные MKV и MP4.");
        if (description.Streams.Count(stream => stream.Type == "video" && !stream.Cover) != 1 || source.VideoCodec is not ("h264" or "hevc" or "av1")) throw new InvalidOperationException("Нужно одно основное видео H.264, HEVC или AV1.");
        var audio = description.Streams.Where(stream => stream.Type == "audio").ToArray();
        if (audio.Length == 0) throw new InvalidOperationException("В исходнике нет аудиодорожек: удалять нечего.");
        var selected = selectedAudio.Order().ToArray();
        if (noAudio) { if (selected.Length != 0 || primaryAudio != null) throw new ArgumentException("Режим без звука не должен содержать выбранные дорожки."); }
        else if (selected.Length == 0 || selected.Distinct().Count() != selected.Length || selected.Any(index => index < 0 || index >= audio.Length) || primaryAudio == null || !selected.Contains(primaryAudio.Value)) throw new ArgumentException("Отметьте оставляемые дорожки и основную среди них. Для удаления всего звука включите «Без звука».");
        if (selected.Length == audio.Length) throw new InvalidOperationException("Все аудиодорожки сохранены: удаления нет. Отметьте только нужные.");
        if (container == LosslessContainer.Mp4 && description.Streams.Where(stream => stream.Type != "audio" || selected.Contains(Array.IndexOf(audio, stream))).Any(stream => stream.Type switch {
            "video" => stream.Cover && stream.Codec is not ("mjpeg" or "png"), "audio" => stream.Codec is not ("aac" or "mp3" or "alac" or "ac3" or "eac3"), "subtitle" => stream.Codec != "mov_text", _ => true })) throw new InvalidOperationException("Оставшиеся потоки несовместимы с MP4. Выберите MKV; субтитры/вложения не удаляются автоматически.");
        if (container == LosslessContainer.Mkv && description.Streams.Any(stream => stream.Cover && (Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) || stream.Codec is not ("mjpeg" or "png") || stream.Filename.Length == 0 || stream.Mime is not ("image/jpeg" or "image/png")))) throw new InvalidOperationException("Для MKV поддержаны встроенные JPEG/PNG-обложки MKV с именем и MIME. Перенос MP4-обложки в MKV пока не поддержан; сохраните MP4.");
        var removed = audio.Where((_, index) => !selected.Contains(index)).ToArray();
        long? estimate = removed.All(stream => stream.Bitrate != null) ? (long)Math.Clamp(source.Bytes - removed.Sum(stream => stream.Bitrate!.Value / 8d * source.Duration), 0, source.Bytes) : null;
        return new(source, stamp, description, selected, primaryAudio, container, estimate);
    }
    public async Task<AudioPruneResult> ExportAsync(AudioPrunePlan plan, string folder, IProgress<EncodeProgress>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Выберите абсолютный путь папки результата.");
        using var sourceLock = new FileStream(plan.Source.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (sourceLock.Length != plan.Source.Bytes || File.GetLastWriteTimeUtc(plan.Source.Path).Ticks != plan.Stamp) throw new InvalidOperationException("Исходник изменился. Повторите выбор дорожек.");
        Directory.CreateDirectory(folder);
        var root = Path.GetPathRoot(Path.GetFullPath(folder));
        if (root != null && !root.StartsWith("\\\\", StringComparison.Ordinal)) { var drive = new DriveInfo(root); if (drive.IsReady && drive.AvailableFreeSpace < plan.Source.Bytes + Math.Max(16 * 1024 * 1024L, plan.Source.Bytes / 100)) throw new IOException("Недостаточно места для нового файла и безопасного запаса. Исходник не перезаписывается."); }
        var stage = Path.Combine(folder, ".apri-job-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        var extension = plan.Container == LosslessContainer.Mkv ? ".mkv" : ".mp4"; var temporary = Path.Combine(stage, "streams" + extension);
        var owned = new List<string> { temporary };
        try {
            progress?.Report(new(0, "Копирование видео и выбранных дорожек без перекодирования…"));
            var audio = plan.Description.Streams.Where(stream => stream.Type == "audio").ToArray();
            var retained = plan.Description.Streams.Where(stream => stream.Type != "audio" || plan.SelectedAudio.Contains(Array.IndexOf(audio, stream))).ToArray();
            var args = new List<string> { "-v", "error", "-nostdin", "-n", "-i", plan.Source.Path };
            foreach (var stream in retained.Where(stream => plan.Container != LosslessContainer.Mkv || !stream.Cover)) args.AddRange(["-map", "0:" + stream.Index.ToString(CultureInfo.InvariantCulture)]);
            args.AddRange(["-c", "copy", "-map_metadata", "0", "-map_chapters", "0"]);
            if (plan.Container == LosslessContainer.Mkv) {
                var attachmentNumber = retained.Count(stream => stream.Type == "attachment");
                foreach (var cover in retained.Where(stream => stream.Cover)) {
                    var image = Path.Combine(stage, "cover-" + cover.Index + (cover.Codec == "png" ? ".png" : ".jpg")); owned.Add(image);
                    await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", plan.Source.Path, "-map", "0:" + cover.Index.ToString(CultureInfo.InvariantCulture), "-c", "copy", "-frames:v", "1", "-f", "image2", "-update", "1", image], token);
                    args.AddRange(["-attach", image, "-metadata:s:t:" + attachmentNumber.ToString(CultureInfo.InvariantCulture), "filename=" + cover.Filename, "-metadata:s:t:" + attachmentNumber.ToString(CultureInfo.InvariantCulture), "mimetype=" + cover.Mime]); attachmentNumber++;
                }
            }
            var mapped = retained.Where(stream => plan.Container != LosslessContainer.Mkv || !stream.Cover).ToArray();
            for (var number = 0; number < mapped.Length; number++) {
                var stream = mapped[number];
                StreamMetadata.AddTitle(args, number.ToString(CultureInfo.InvariantCulture), stream.Title, plan.Container == LosslessContainer.Mp4);
                var flags = stream.Flags.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
                if (stream.Type == "audio" ? Array.IndexOf(audio, stream) == plan.PrimaryAudio : stream.Default) flags.Add("default");
                args.AddRange(["-disposition:" + number.ToString(CultureInfo.InvariantCulture), flags.Count == 0 ? "0" : string.Join('+', flags)]);
            }
            if (plan.Container == LosslessContainer.Mp4) args.AddRange(["-movflags", "+faststart+disable_chpl"]);
            args.Add(temporary); await engine.RunToolAsync(engine.Ffmpeg, args, token);
            progress?.Report(new(55, "Проверка содержимого всех сохранённых потоков: чтение исходника и результата целиком. Можно отменить…"));
            var outputVideo = await VerifyOutputAsync(plan, retained, audio, temporary, stage, owned, token);
            progress?.Report(new(90, "Проверка индексов и перемотки…"));
            if (plan.Container == LosslessContainer.Mp4) await engine.ValidateMp4Async(temporary, outputVideo.End, token, Math.Max(0, outputVideo.First), requireH264: false);
            foreach (var fraction in new[] { 0d, .9 }) {
                var frames = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-xerror", "-nostdin", "-ss", EncodeRules.Number((outputVideo.End - outputVideo.First) * fraction), "-threads", "1", "-i", temporary, "-map", "0:V:0", "-frames:v", "1", "-an", "-sn", "-f", "framemd5", "-"], token);
                if (!frames.Split('\n').Any(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))) throw new InvalidOperationException("Перемотка результата не прошла проверку.");
            }
            token.ThrowIfCancellationRequested(); var bytes = new FileInfo(temporary).Length;
            for (var suffix = 1; ; suffix++) {
                token.ThrowIfCancellationRequested();
                var destination = OutputNames.Combine(folder, Path.GetFileNameWithoutExtension(plan.Source.Path), suffix == 1 ? "_audio" : "_audio_" + suffix, extension);
                try { File.Move(temporary, destination, false); progress?.Report(new(100, "Готово. Исходник сохранён.")); return new(destination, plan.Source.Bytes, bytes); }
                catch (IOException) when (File.Exists(destination)) { }
            }
        } finally { foreach (var file in owned) try { if (File.Exists(file)) File.Delete(file); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } try { Directory.Delete(stage, false); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } }
    }
}
