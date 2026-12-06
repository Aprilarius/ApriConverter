using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Apriconverter.Core;

public sealed partial class MediaEngine(string toolsDirectory, ProcessSupervisor? supervisor = null, EncodingResources? resources = null, SubtitleRenderContext? subtitleRender = null)
{
    public string Ffmpeg => System.IO.Path.Combine(toolsDirectory, "ffmpeg.exe");
    public string Ffprobe => System.IO.Path.Combine(toolsDirectory, "ffprobe.exe");
    public bool IsAvailable => File.Exists(Ffmpeg) && File.Exists(Ffprobe);

    private static Process CreateProcess(string executable, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8, RedirectStandardError = true };
        start.ArgumentList.Add("-protocol_whitelist"); start.ArgumentList.Add("file,pipe");
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        return new Process { StartInfo = start };
    }

    public async Task<string> RunToolAsync(string executable, IEnumerable<string> arguments, CancellationToken token = default)
    {
        using var process = CreateProcess(executable, arguments);
        if (supervisor != null) supervisor.Start(process); else process.Start();
        resources?.Apply(process);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try {
            await process.WaitForExitAsync(token);
            token.ThrowIfCancellationRequested();
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0) throw new InvalidOperationException(error.Length > 2000 ? error[^2000..] : error);
            return output;
        } finally {
            Stop(process);
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdout, stderr);
        }
    }

    public static bool IsSafeMediaPath(string path) => new[] { ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".ts", ".m2ts", ".mts", ".wmv", ".mpg", ".mpeg", ".flv", ".vob", ".ogv", ".3gp", ".mxf", ".h264", ".264", ".h265", ".hevc", ".gif", ".webp" }
        .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || Processing.MediaFileItem.IsAudio(path);

    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken token = default)
    {
        if (!IsAvailable) throw new FileNotFoundException("FFmpeg и ffprobe должны находиться в папке tools рядом с приложением.");
        if (!IsSafeMediaPath(path)) throw new ArgumentException("Неподдерживаемое или небезопасное расширение медиафайла.");
        path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("Исходный файл не найден.", path);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var output = await RunToolAsync(Ffprobe, ["-v", "error", "-show_format", "-show_streams", "-of", "json", path], timeout.Token);
        using var json = JsonDocument.Parse(output);
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        static string Text(JsonElement node, string key) => node.TryGetProperty(key, out var v) ? v.ToString() : "";
        var audioStreams = streams.Where(s => Text(s, "codec_type") == "audio").Select((stream, index) => {
            var hasTags = stream.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object;
            return new AudioTrackInfo(index, Text(stream, "codec_name"), hasTags ? StreamMetadata.Tag(tags, "language") : "",
                StreamMetadata.Title(stream), int.TryParse(Text(stream, "channels"), out var channels) ? channels : 0, Text(stream, "channel_layout")) { IsDefault = stream.TryGetProperty("disposition", out var disposition) && disposition.TryGetProperty("default", out var primary) && primary.TryGetInt32(out var flag) && flag == 1 };
        }).ToArray();
        var video = streams.FirstOrDefault(s => Text(s, "codec_type") == "video" &&
            !(s.TryGetProperty("disposition", out var d) && (Text(d, "attached_pic") == "1" || Text(d, "timed_thumbnails") == "1")));
        var format = json.RootElement.GetProperty("format");
        if (!double.TryParse(Text(format, "duration"), CultureInfo.InvariantCulture, out var duration) || !double.IsFinite(duration) || duration <= 0)
            throw new InvalidOperationException("Не удалось определить длительность видео.");
        if (video.ValueKind == JsonValueKind.Undefined)
        {
            var audio = streams.FirstOrDefault(s => Text(s, "codec_type") == "audio");
            if (audio.ValueKind == JsonValueKind.Undefined) throw new InvalidOperationException("В файле нет видео или аудиодорожки.");
            return new MediaInfo(Path.GetFullPath(path), duration, new FileInfo(path).Length, 0, 0, Text(audio, "codec_name"), "—", audioStreams.Length, 0, false) { SourceStamp = File.GetLastWriteTimeUtc(path).Ticks, AudioStreams = audioStreams };
        }
        var rate = Text(video, "avg_frame_rate").Split('/');
        var fps = rate.Length == 2 && double.TryParse(rate[0], CultureInfo.InvariantCulture, out var n) &&
            double.TryParse(rate[1], CultureInfo.InvariantCulture, out var den) && den > 0 && n > 0 ? (n / den).ToString("0.##", CultureInfo.InvariantCulture) : "";
        if (string.IsNullOrEmpty(fps) || fps == "0")
        {
            var rRate = Text(video, "r_frame_rate").Split('/');
            fps = rRate.Length == 2 && double.TryParse(rRate[0], CultureInfo.InvariantCulture, out var rn) &&
                double.TryParse(rRate[1], CultureInfo.InvariantCulture, out var rden) && rden > 0 && rn > 0 ? (rn / rden).ToString("0.##", CultureInfo.InvariantCulture) : "—";
        }
        var transfer = Text(video, "color_transfer");
        var primaries = Text(video, "color_primaries");
        var colorSpace = Text(video, "color_space");
        var colorRange = Text(video, "color_range");
        var doviProfile5 = IsDolbyVisionP5(video, Text);
        Hdr10Metadata? hdrMetadata = null;
        var hasDolbyVision = video.GetRawText().Contains("DOVI", StringComparison.OrdinalIgnoreCase);
        var hasDynamicHdr = false;
        if (transfer == "smpte2084") {
            var frameJson = await RunToolAsync(Ffprobe, ["-v", "error", "-select_streams", "V:0", "-read_intervals", "%+#32", "-show_frames", "-show_entries", "frame=side_data_list", "-of", "json", path], timeout.Token);
            using var frames = JsonDocument.Parse(frameJson);
            var decodedFrames = frames.RootElement.TryGetProperty("frames", out var framesElement) && framesElement.ValueKind == JsonValueKind.Array
                ? framesElement.EnumerateArray().ToArray() : [];
            var first = decodedFrames.FirstOrDefault();
            if (first.ValueKind != JsonValueKind.Undefined) {
                hdrMetadata = Hdr10Policy.Parse(first);
                hasDynamicHdr = decodedFrames.Any(frame => frame.GetRawText().Contains("2094", StringComparison.OrdinalIgnoreCase));
                hasDolbyVision |= decodedFrames.Any(frame => frame.GetRawText().Contains("DOVI", StringComparison.OrdinalIgnoreCase));
            }
        }
        return new MediaInfo(System.IO.Path.GetFullPath(path), duration, new FileInfo(path).Length,
            video.GetProperty("width").GetInt32(), video.GetProperty("height").GetInt32(), Text(video, "codec_name"), fps,
            streams.Count(s => Text(s, "codec_type") == "audio"), streams.Count(s => Text(s, "codec_type") == "subtitle"),
            transfer is "smpte2084" or "arib-std-b67" || doviProfile5) {
                SourceStamp = File.GetLastWriteTimeUtc(path).Ticks, AudioStreams = audioStreams,
                VideoStart = double.TryParse(Text(video, "start_time"), CultureInfo.InvariantCulture, out var videoStart) &&
                    double.TryParse(Text(format, "start_time"), CultureInfo.InvariantCulture, out var formatStart)
                    ? Math.Max(0, videoStart - formatStart) : 0,
                ColorTransfer = transfer,
                ColorPrimaries = primaries,
                ColorSpace = colorSpace,
                ColorRange = colorRange,
                IsDolbyVisionProfile5 = doviProfile5, HasDolbyVision = hasDolbyVision || doviProfile5,
                HasDynamicHdr = hasDynamicHdr, PixelFormat = Text(video, "pix_fmt"), Hdr10 = hdrMetadata };
    }

    private static bool IsDolbyVisionP5(JsonElement video, Func<JsonElement, string, string> text)
    {
        if (!video.TryGetProperty("side_data_list", out var sideData) || sideData.ValueKind != JsonValueKind.Array) return false;
        foreach (var entry in sideData.EnumerateArray())
        {
            if (text(entry, "side_data_type").Contains("DOVI", StringComparison.OrdinalIgnoreCase)
                && entry.TryGetProperty("dv_profile", out var profileProp)
                && ((profileProp.ValueKind == JsonValueKind.Number && profileProp.TryGetInt32(out var prof) && prof == 5)
                    || text(entry, "dv_profile") == "5"))
                return true;
        }
        return false;
    }

    public async Task<string?> ThumbnailAsync(MediaInfo media, string folder, CancellationToken token = default)
    {
        Directory.CreateDirectory(folder);
        var output = System.IO.Path.Combine(folder, Guid.NewGuid() + ".jpg");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var seek = EncodeRules.Number(Math.Min(2, media.Duration / 3));
        var toneMap = media.IsHdr && !media.IsDolbyVisionProfile5;
        var vf = EncodeRules.BuildVideoFilterChain(media.ColorTransfer, media.ColorPrimaries, media.ColorSpace, media.ColorRange, "scale=960:-2", toneMap);
        try {
            await RunToolAsync(Ffmpeg, ["-v", "error", "-nostdin", "-ss", seek,
                "-i", media.Path, "-map", "0:V:0", "-frames:v", "1", "-vf", vf, "-update", "1", output], timeout.Token);
            return output;
        } catch (InvalidOperationException) when (toneMap) {
            TryDelete(output);
            try {
                await RunToolAsync(Ffmpeg, ["-v", "error", "-nostdin", "-ss", seek,
                    "-i", media.Path, "-map", "0:V:0", "-frames:v", "1", "-vf", "scale=960:-2", "-update", "1", output], timeout.Token);
                return output;
            } catch (InvalidOperationException) { TryDelete(output); return null; }
        } catch (InvalidOperationException) { TryDelete(output); return null; }
        finally { if (timeout.IsCancellationRequested) TryDelete(output); }
    }

    public async Task<IReadOnlyList<string>> DetectEncodersAsync(CancellationToken token = default)
    {
        var encoders = new List<string> { "libx264" };
        foreach (var encoder in new[] { "h264_amf", "h264_nvenc", "h264_qsv" })
        {
            try {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                await RunToolAsync(Ffmpeg, ["-v", "error", "-nostdin", "-f", "lavfi", "-i", "color=s=256x256:d=0.2",
                    "-an", "-c:v", encoder, "-f", "null", "-"], timeout.Token);
                encoders.Add(encoder);
            } catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { token.ThrowIfCancellationRequested(); }
        }
        return encoders;
    }

    public async Task<IReadOnlyDictionary<string, bool>> DetectCodecCapabilitiesAsync(IReadOnlyCollection<string> verifiedH264, CancellationToken token = default)
    {
        var results = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var probes = new List<string>();
        foreach (var vendor in new[] { ("amf", "h264_amf"), ("nvenc", "h264_nvenc"), ("qsv", "h264_qsv") }) {
            var hasH264 = verifiedH264.Contains(vendor.Item2, StringComparer.OrdinalIgnoreCase);
            results[vendor.Item2] = hasH264;
            if (!hasH264) { results[$"hevc_{vendor.Item1}"] = false; results[$"av1_{vendor.Item1}"] = false; continue; }
            probes.Add($"hevc_{vendor.Item1}");
            probes.Add($"av1_{vendor.Item1}");
        }
        var tasks = probes.Select(async encoder => {
            try {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await RunToolAsync(Ffmpeg, ["-v", "error", "-nostdin", "-f", "lavfi", "-i", "color=s=256x256:d=0.1",
                    "-an", "-c:v", encoder, "-f", "null", "-"], timeout.Token);
                return (encoder, ok: true);
            } catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) {
                token.ThrowIfCancellationRequested();
                return (encoder, ok: false);
            }
        }).ToArray();
        foreach (var (encoder, ok) in await Task.WhenAll(tasks)) results[encoder] = ok;
        return results;
    }

    public async Task<string> EncodeAsync(MediaInfo media, EncodeOptions options, IProgress<EncodeProgress>? progress,
        CancellationToken token = default)
    {
        if (!EncodeRules.AreValidOptions(options)) throw new ArgumentException("Некорректные настройки экспорта.", nameof(options));
        using var audioSourceLock = !options.StreamCopy && options.AudioLanguages != null ? new FileStream(media.Path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        if (!options.StreamCopy && options.AudioLanguages != null) { media = await ProbeAsync(media.Path, token); options = EncodeRules.ResolveAudioOptions(media, options); }
        EncodeRules.EnsureAudioAllowed(media, options);
        var duration = EncodeRules.Duration(media, options);
        EncodeRules.EnsureHdrAllowed(media, options);
        var toneMapHdr = EncodeRules.ShouldToneMapHdr(media, options);
        var videoFilter = EncodeRules.BuildVideoFilterChain(media.ColorTransfer, media.ColorPrimaries, media.ColorSpace, media.ColorRange, EncodeRules.BuildScaleFilter(null), toneMapHdr);
        if(subtitleRender!=null) { if(options.StreamCopy || options.PreserveHdr10)throw new ArgumentException("Наложение субтитров требует перекодирования в SDR."); videoFilter+=","+SubtitleRenderContext.Filter; }
        if (media.SubtitleTracks > 0 && !options.StreamCopy && !options.DropSubtitles)
            throw new InvalidOperationException("В файле есть субтитры. Выберите MKV без перекодирования или явно разрешите исключить субтитры.");
        if (options.StreamCopy && (options.Start > 0 || options.End != null || options.Sample))
            throw new InvalidOperationException("В этой версии точная обрезка и проба доступны при перекодировании в MP4.");
        Directory.CreateDirectory(options.OutputFolder);
        var extension = options.StreamCopy ? ".mkv" : ".mp4";
        var stem = System.IO.Path.GetFileNameWithoutExtension(media.Path);
        var label = options.Sample ? "_sample" : "_apri";
        var destination = OutputNames.Combine(options.OutputFolder, stem, label, extension);
        for (var n = 2; File.Exists(destination); n++) destination = OutputNames.Combine(options.OutputFolder, stem, $"{label}_{n}", extension);
        if (string.Equals(System.IO.Path.GetFullPath(destination), media.Path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Путь результата совпадает с исходником.");
        var stage = Path.Combine(options.OutputFolder, $".apri-job-{Guid.NewGuid():N}");
        var temporary = Path.Combine(stage, "output" + extension);
        var passlog = Path.Combine(stage, "pass");
        var fullRangeDuration = EncodeRules.Duration(media, options with { Sample = false });
        var bitrate = options.TargetMegabytes is int size && !options.StreamCopy
            ? EncodeRules.TargetVideoBitrate(size, fullRangeDuration, EncodeRules.OutputAudioTracks(media, options), EncodeRules.AudioBitrate(options)) : (int?)null;
        Directory.CreateDirectory(stage);
        try
        {
            RemuxCover[] covers = [];
            JsonElement[] copiedMetadata = [];
            List<string> Input() {
                var input = new List<string> { "-hide_banner", "-v", "error", "-nostdin", "-n" };
                var threads = (resources ?? EncodingResources.Default).Normalize().Threads.ToString(CultureInfo.InvariantCulture);
                input.AddRange(["-threads", threads, "-filter_threads", threads]);
                if (options.Start > 0) input.AddRange(["-ss", EncodeRules.Number(options.Start)]);
                input.AddRange(["-i", media.Path, "-threads", threads, "-t", EncodeRules.Number(duration), "-progress", "pipe:1", "-nostats"]);
                return input;
            }
            // GPU encoders support single-pass VBR for target-size mode (approximate, but fast).
            // CPU two-pass is only used when the encoder is libx264.
            var useGpuVbr = bitrate != null && options.Encoder != "libx264";
            if (bitrate != null && !useGpuVbr)
            {
                var first = Input();
                first.AddRange(["-map", "0:V:0", "-an", "-sn", "-c:v", "libx264", "-preset", "medium", "-b:v", $"{bitrate}k",
                    "-pix_fmt", "yuv420p", "-vf", videoFilter, "-force_key_frames", "expr:gte(t,n_forced*2)", "-pass", "1", "-passlogfile", passlog,
                    "-f", "null", "NUL"]);
                // NUL is a device sink; -n would reject it on some FFmpeg builds.
                first.Remove("-n");
                await RunEncodingAsync(first, duration, 0, 50, progress, token);
            }
            var args = Input();
            args.AddRange(["-map", options.StreamCopy ? "0:v?" : "0:V:0"]);
            EncodeRules.AddAudioMappingArguments(args, true, options.StreamCopy ? null : options.AudioTrack, !options.StreamCopy && options.MuteAudio, options.StreamCopy ? null : options.AudioSelection);
            if (options.StreamCopy) {
                args.AddRange(["-map_metadata", "0", "-map_chapters", "0", "-map", "0:s?", "-map", "0:t?", "-c", "copy"]);
                covers = await AddRemuxCoversAsync(media.Path, stage, args, token);
                using var metadata = JsonDocument.Parse(await RunToolAsync(Ffprobe, ["-v", "error", "-show_streams", "-of", "json", media.Path], token));
                copiedMetadata = metadata.RootElement.GetProperty("streams").EnumerateArray().Select(stream => stream.Clone()).ToArray();
                StreamMetadata.AddTitles(args, copiedMetadata, false);
            }
            else
            {
                args.AddRange(["-map_metadata:g", bitrate != null && !useGpuVbr ? "-1:g" : "0:g", "-map_metadata:s", "-1:s", "-map_chapters", "0"]);
                args.AddRange(["-c:v", bitrate != null && !useGpuVbr ? "libx264" : options.Encoder, "-pix_fmt", "yuv420p", "-vf", videoFilter,
                    "-force_key_frames", "expr:gte(t,n_forced*2)"]);
                if (toneMapHdr) EncodeRules.AddSdrColorMetadataArguments(args);
                if (useGpuVbr && options.Encoder == "h264_amf") args.AddRange(["-quality", "balanced", "-rc", "vbr_peak", "-maxrate", $"{bitrate * 2}k", "-b:v", $"{bitrate}k", "-forced_idr", "1"]);
                else if (useGpuVbr && options.Encoder == "h264_nvenc") args.AddRange(["-preset", "p4", "-rc", "vbr", "-b:v", $"{bitrate}k", "-maxrate", $"{bitrate * 2}k", "-bufsize", $"{bitrate * 4}k", "-forced-idr", "1"]);
                else if (useGpuVbr) args.AddRange(["-b:v", $"{bitrate}k", "-maxrate", $"{bitrate * 2}k", "-forced_idr", "1"]);
                else if (bitrate != null) args.AddRange(["-preset", "medium", "-b:v", $"{bitrate}k", "-pass", "2", "-passlogfile", passlog]);
                else if (options.Encoder == "libx264") args.AddRange(["-preset", "medium", "-crf", options.Quality.ToString(CultureInfo.InvariantCulture)]);
                else if (options.Encoder == "h264_amf") args.AddRange(["-quality", "balanced", "-rc", "cqp", "-qp_i", options.Quality.ToString(), "-qp_p", options.Quality.ToString(), "-forced_idr", "1"]);
                else if (options.Encoder == "h264_nvenc") args.AddRange(["-preset", "p4", "-cq", options.Quality.ToString(), "-b:v", "0", "-forced-idr", "1"]);
                else args.AddRange(["-global_quality", Math.Clamp(options.Quality, 1, 51).ToString(CultureInfo.InvariantCulture), "-forced_idr", "1"]);
                args.AddRange(["-c:a", "aac", "-b:a", EncodeRules.AudioBitrate(options).ToString(CultureInfo.InvariantCulture) + "k", "-sn", "-movflags", "+faststart+disable_chpl"]);
                if (options.AudioChannels is int channels) args.AddRange(["-ac", channels.ToString(CultureInfo.InvariantCulture)]);
                EncodeRules.AddAudioMetadataArguments(args, media, options);
            }
            args.Add(temporary);
            await RunEncodingAsync(args, duration, useGpuVbr ? 0 : (bitrate != null ? 50 : 0), useGpuVbr ? 99 : (bitrate != null ? 49 : 99), progress, token);
            token.ThrowIfCancellationRequested();
            var verified = await ProbeAsync(temporary, token);
            if (options.StreamCopy) {
                await VerifyRemuxCoversAsync(temporary, stage, covers, token);
                using var metadata = JsonDocument.Parse(await RunToolAsync(Ffprobe, ["-v", "error", "-show_streams", "-of", "json", temporary], token));
                StreamMetadata.VerifyTitles(copiedMetadata, metadata.RootElement.GetProperty("streams").EnumerateArray());
            }
            EncodeRules.EnsureOutputAudioAllowed(media, options, verified);
            if (verified.Bytes == 0 || Math.Abs(verified.Duration - duration) > Math.Max(1, duration * .02))
                throw new InvalidOperationException("Результат не прошёл проверку длительности.");
            if (!options.StreamCopy)
            {
                progress?.Report(new EncodeProgress(99, "Проверка видеодорожки и перемотки…"));
                await ValidateMp4Async(temporary, duration, token, Math.Max(0, media.VideoStart - options.Start));
            }
            // CPU two-pass enforces ≤5% overshoot. GPU VBR is approximate by nature — allow 20% headroom.
            if (bitrate != null && !options.Sample && !useGpuVbr && verified.Bytes > options.TargetMegabytes!.Value * 1_000_000L * 1.05)
                throw new InvalidOperationException("Результат превышает целевой размер более чем на 5%. Увеличьте цель или сократите диапазон.");
            for (var suffix = 2; ; suffix++) {
                token.ThrowIfCancellationRequested();
                try { File.Move(temporary, destination, false); break; }
                catch (IOException) when (File.Exists(destination)) { destination = OutputNames.Combine(options.OutputFolder, stem, $"{label}_{suffix}", extension); }
            }
            progress?.Report(new EncodeProgress(100, "Готово · " + verified.Size));
            return destination;
        }
        finally
        {
            TryDelete(temporary);
            try { foreach (var file in Directory.EnumerateFiles(stage)) TryDelete(file); Directory.Delete(stage, false); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task ValidateMp4Async(string path, double expectedDuration, CancellationToken token = default, double expectedVideoStart = 0, bool requireH264 = true)
    {
        Mp4Inspector.Validate(path);
        var output = await RunToolAsync(Ffprobe, ["-v", "error", "-select_streams", "V:0", "-show_entries",
            "stream=duration,start_time,codec_name,codec_tag_string,pix_fmt", "-of", "json", path], token);
        using var document = JsonDocument.Parse(output);
        var streams = document.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() != 1) throw new InvalidOperationException("Проверка видеодорожки: основной видеопоток не найден.");
        var video = streams[0];
        static string Value(JsonElement element, string key) => element.TryGetProperty(key, out var value) ? value.ToString() : "";
        if (!double.TryParse(Value(video, "start_time"), CultureInfo.InvariantCulture, out var start) || !double.IsFinite(start) || start < -.25 || start > expectedVideoStart + .25)
            throw new InvalidOperationException("Проверка видеодорожки: неверное начало временной шкалы MP4.");
        if (!double.TryParse(Value(video, "duration"), CultureInfo.InvariantCulture, out var duration) || !double.IsFinite(duration) || duration <= 0 ||
            Math.Abs(duration + start - expectedDuration) > Math.Max(.25, expectedDuration * .01))
            throw new InvalidOperationException("Длительность видеодорожки не совпадает с заданием. Файл не сохранён: возможны повреждённые временные метки или слишком короткое видео при длинной аудиодорожке.");
        if (requireH264 && (Value(video, "codec_name") != "h264" || Value(video, "codec_tag_string") != "avc1" || Value(video, "pix_fmt") != "yuv420p"))
            throw new InvalidOperationException("Проверка видеодорожки: неподходящий профиль совместимости MP4/H.264.");
        if (duration < 1) return; // A legitimate sub-second clip may contain only one frame and display as 0:00.
        foreach (var fraction in new[] { .5, .9 })
        {
            var frame = await RunToolAsync(Ffmpeg, ["-v", "error", "-xerror", "-nostdin", "-noaccurate_seek", "-seek_timestamp", "1", "-ss", EncodeRules.Number(start + duration * fraction),
                "-threads", "1", "-i", path, "-map", "0:V:0", "-frames:v", "1", "-an", "-sn", "-f", "framemd5", "-"], token);
            if (!frame.Split('\n').Any(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#')))
                throw new InvalidOperationException("Проверка видеодорожки: не удалось декодировать кадр после перемотки. Файл не сохранён.");
        }
    }

    private async Task RunEncodingAsync(IEnumerable<string> arguments, double duration, double start, double span,
        IProgress<EncodeProgress>? progress, CancellationToken token)
    {
        using var process = CreateProcess(Path.GetFullPath(Ffmpeg), arguments);
        if(subtitleRender!=null)process.StartInfo.WorkingDirectory=subtitleRender.WorkingDirectory;
        if (supervisor != null) supervisor.Start(process); else process.Start();
        if (!(resources ?? EncodingResources.Default).Apply(process)) progress?.Report(new EncodeProgress(start, "Не удалось изменить приоритет процесса; используется приоритет Windows"));
        using var registration = token.Register(() => Stop(process));
        var errors = new Queue<string>();
        var drainErrors = Task.Run(async () => { while (await process.StandardError.ReadLineAsync() is { } line) { errors.Enqueue(line); if (errors.Count > 30) errors.Dequeue(); } });
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var time))
                {
                    var fraction = Math.Clamp(time / 1_000_000d / duration, 0, 1);
                    progress?.Report(new EncodeProgress(start + span * fraction, $"{start + span * fraction:0}% · {(start == 0 && span == 50 ? "анализ, проход 1/2" : start == 50 ? "кодирование, проход 2/2" : "кодирование")}"));
                }
            }
            await process.WaitForExitAsync(CancellationToken.None);
            await drainErrors;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
        finally
        {
            Stop(process);
            await process.WaitForExitAsync(CancellationToken.None);
            await drainErrors;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }
}


