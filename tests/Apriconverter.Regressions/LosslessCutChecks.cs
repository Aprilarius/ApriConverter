using System.Security.Cryptography;
using System.Text.Json;
using Apriconverter.Core;

internal static class LosslessCutChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "lossless"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools); var service = new LosslessCutService(tools);
        var source = Path.Combine(folder, "Исходник & ;.mp4");
        engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=12", "-f", "lavfi", "-i", "sine=d=12", "-c:v", "libx264", "-threads", "2", "-g", "50", "-keyint_min", "50", "-sc_threshold", "0", "-bf", "2", "-c:a", "aac", source]).GetAwaiter().GetResult();
        var originalHash = SHA256.HashData(File.ReadAllBytes(source));
        void Check(bool value) { if (!value) throw new Exception("Lossless invariant failed"); }
        void Reject(Action action) { try { action(); } catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException) { return; } throw new Exception("Unsafe request accepted"); }
        LosslessCutPlan Plan(LosslessContainer container) => service.AnalyzeAsync(source, 3.2, 7.1, container).GetAwaiter().GetResult();
        test("lossless_plan_exposes_widened_keyframe_range", () => {
            var plan = Plan(LosslessContainer.Mp4); Check(Math.Abs(plan.Start - 2) < .001 && Math.Abs(plan.End - 8) < .001 && plan.Packets == 150);
            Check(plan.RequestedStart == 3.2 && plan.RequestedEnd == 7.1 && !Directory.EnumerateDirectories(folder, ".apri-job-*").Any());
        });
        foreach (var container in new[] { LosslessContainer.Mp4, LosslessContainer.Mkv }) test("lossless_" + container + "_copies_exact_video_packets_without_overwrite", () => {
            var plan = Plan(container); var output = Path.Combine(folder, container.ToString());
            var first = service.ExportAsync(plan, output).GetAwaiter().GetResult(); var bytes = File.ReadAllBytes(first.Path);
            var second = service.ExportAsync(plan, output).GetAwaiter().GetResult();
            Check(first.Path != second.Path && bytes.SequenceEqual(File.ReadAllBytes(first.Path)) && Math.Abs(first.MeasuredDuration - 6) < .25);
            string[] Hashes(string path) {
                using var json = JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-show_packets", "-show_data_hash", "sha256", "-show_entries", "packet=data_hash", "-of", "json", path]).GetAwaiter().GetResult());
                return json.RootElement.GetProperty("packets").EnumerateArray().Select(item => item.GetProperty("data_hash").GetString()!).ToArray();
            }
            Check(Hashes(source).Skip(50).Take(150).SequenceEqual(Hashes(first.Path)));
            Check(!Directory.EnumerateDirectories(output, ".apri-job-*").Any());
        });
        test("lossless_end_at_eof_and_already_aligned_range", () => {
            var plan = service.AnalyzeAsync(source, 10, null, LosslessContainer.Mp4).GetAwaiter().GetResult();
            Check(Math.Abs(plan.Start - 10) < .001 && Math.Abs(plan.End - 12) < .001 && plan.Packets == 50);
            var result = service.ExportAsync(plan, Path.Combine(folder, "eof")).GetAwaiter().GetResult(); Check(File.Exists(result.Path));
        });
        test("lossless_rejects_invalid_range_and_audio_only", () => {
            Reject(() => service.AnalyzeAsync(source, -1, 3, LosslessContainer.Mkv).GetAwaiter().GetResult());
            Reject(() => service.AnalyzeAsync(source, 4, 2, LosslessContainer.Mkv).GetAwaiter().GetResult());
            Reject(() => service.AnalyzeAsync(source, 0, 99, LosslessContainer.Mkv).GetAwaiter().GetResult());
            var audio = Path.Combine(folder, "audio.wav"); engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-vn", audio]).GetAwaiter().GetResult();
            Reject(() => service.AnalyzeAsync(audio, 0, 1, LosslessContainer.Mkv).GetAwaiter().GetResult());
        });
        test("lossless_changed_source_invalidates_plan", () => {
            var copy = Path.Combine(folder, "changed.mp4"); File.Copy(source, copy, false);
            var plan = service.AnalyzeAsync(copy, 2, 4, LosslessContainer.Mkv).GetAwaiter().GetResult();
            File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(copy).AddSeconds(5));
            Reject(() => service.ExportAsync(plan, Path.Combine(folder, "changed-output")).GetAwaiter().GetResult());
            Check(!Directory.Exists(Path.Combine(folder, "changed-output")));
        });
        test("lossless_cancel_before_publication_cleans_owned_stage", () => {
            var plan = Plan(LosslessContainer.Mp4); var output = Path.Combine(folder, "cancel"); using var cancel = new CancellationTokenSource();
            var progress = new InlineProgress<EncodeProgress>(value => { if (value.Percent >= 90) cancel.Cancel(); });
            try { service.ExportAsync(plan, output, progress, cancel.Token).GetAwaiter().GetResult(); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { }
            Check(!Directory.EnumerateFileSystemEntries(output).Any());
            var moved = source + ".moved"; File.Move(source, moved, false); File.Move(moved, source, false);
        });
        test("lossless_mkv_retains_subtitles_and_attachment_mp4_refuses_drop", () => {
            var subtitles = Path.Combine(folder, "sub.srt"); File.WriteAllText(subtitles, "1\n00:00:02,500 --> 00:00:05,000\nТест\n");
            var input = Path.Combine(folder, "subtitles.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-i", subtitles, "-map", "0", "-map", "1", "-c", "copy", "-attach", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"), "-metadata:s:t", "mimetype=application/x-truetype-font", input]).GetAwaiter().GetResult();
            Reject(() => service.AnalyzeAsync(input, 3, 7, LosslessContainer.Mp4).GetAwaiter().GetResult());
            var plan = service.AnalyzeAsync(input, 3, 7, LosslessContainer.Mkv).GetAwaiter().GetResult();
            var result = service.ExportAsync(plan, Path.Combine(folder, "subtitles-output")).GetAwaiter().GetResult();
            using var json = JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_entries", "stream=codec_type", "-of", "json", result.Path]).GetAwaiter().GetResult());
            var types = json.RootElement.GetProperty("streams").EnumerateArray().Select(item => item.GetProperty("codec_type").GetString()).ToArray();
            Check(types.Contains("subtitle") && types.Contains("attachment"));
        });
        test("lossless_nonzero_transport_timestamp_normalizes", () => {
            var input = Path.Combine(folder, "offset.ts");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-c", "copy", "-output_ts_offset", "90", input]).GetAwaiter().GetResult();
            var plan = service.AnalyzeAsync(input, 3.2, 7.1, LosslessContainer.Mp4).GetAwaiter().GetResult();
            var result = service.ExportAsync(plan, Path.Combine(folder, "offset-output")).GetAwaiter().GetResult(); Check(File.Exists(result.Path));
        });
        test("lossless_hdr_hevc_preserves_color_without_tonemap", () => {
            var input = Path.Combine(folder, "hdr.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=3,setparams=color_primaries=bt2020:colorspace=bt2020nc:color_trc=smpte2084:range=tv", "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-x265-params", "pools=2:frame-threads=2:keyint=25:min-keyint=25:scenecut=0:open-gop=0", "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-color_range", "tv", input]).GetAwaiter().GetResult();
            foreach (var container in new[] { LosslessContainer.Mkv, LosslessContainer.Mp4 }) {
                var plan = service.AnalyzeAsync(input, .2, 1.2, container).GetAwaiter().GetResult();
                var result = service.ExportAsync(plan, Path.Combine(folder, "hdr-" + container)).GetAwaiter().GetResult();
                var info = engine.ProbeAsync(result.Path).GetAwaiter().GetResult(); Check(info.IsHdr && info.VideoCodec == "hevc" && info.ColorTransfer == "smpte2084" && info.ColorPrimaries == "bt2020");
            }
        });
        test("lossless_open_gop_boundary_cannot_publish_wrong_video_span", () => {
            var input = Path.Combine(folder, "open-gop.mp4");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=8", "-c:v", "libx264", "-g", "50", "-keyint_min", "50", "-sc_threshold", "0", "-bf", "3", "-x264-params", "open-gop=1", input]).GetAwaiter().GetResult();
            var plan = service.AnalyzeAsync(input, .5, 3, LosslessContainer.Mp4).GetAwaiter().GetResult(); var output = Path.Combine(folder, "open-gop-output");
            Reject(() => service.ExportAsync(plan, output).GetAwaiter().GetResult()); Check(!Directory.EnumerateFileSystemEntries(output).Any());
        });
        test("lossless_sources_unchanged", () => Check(originalHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source)))));
        test("lossless_keeps_all_audio_languages_and_titles", () => {
            var input = Path.Combine(folder, "two-audio.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-f", "lavfi", "-i", "sine=frequency=880:d=12", "-map", "0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "aac", "-metadata:s:a:0", "language=rus", "-metadata:s:a:1", "language=eng", "-metadata:s:a:1", "title=English", input]).GetAwaiter().GetResult();
            foreach (var container in new[] { LosslessContainer.Mkv, LosslessContainer.Mp4 }) {
                var plan = service.AnalyzeAsync(input, 3.2, 7.1, container).GetAwaiter().GetResult();
                var result = service.ExportAsync(plan, Path.Combine(folder, "two-audio-" + container)).GetAwaiter().GetResult();
                var info = engine.ProbeAsync(result.Path).GetAwaiter().GetResult();
                Check(info.AudioTracks == 2 && info.AudioStreams[0].Language == "rus" && info.AudioStreams[1].Language == "eng");
                if (container == LosslessContainer.Mkv) Check(info.AudioStreams[1].Title == "English");
            }
        });
        test("lossless_av1_stream_copy_remains_av1", () => {
            var input = Path.Combine(folder, "av1.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x96:r=25:d=3", "-c:v", "libaom-av1", "-cpu-used", "8", "-threads", "2", "-g", "25", "-lag-in-frames", "0", input]).GetAwaiter().GetResult();
            foreach (var container in new[] { LosslessContainer.Mkv, LosslessContainer.Mp4 }) {
                var plan = service.AnalyzeAsync(input, .2, 1.2, container).GetAwaiter().GetResult();
                var result = service.ExportAsync(plan, Path.Combine(folder, "av1-" + container)).GetAwaiter().GetResult();
                Check(engine.ProbeAsync(result.Path).GetAwaiter().GetResult().VideoCodec == "av1");
            }
        });
        test("lossless_single_frame_low_fps_clip_still_seeks", () => {
            var input = Path.Combine(folder, "low-fps.mp4");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=1:d=3", "-c:v", "libx264", "-g", "1", input]).GetAwaiter().GetResult();
            var plan = service.AnalyzeAsync(input, 1.3, 1.5, LosslessContainer.Mp4).GetAwaiter().GetResult();
            var result = service.ExportAsync(plan, Path.Combine(folder, "low-fps-output")).GetAwaiter().GetResult();
            Check(plan.Packets == 1 && File.Exists(result.Path));
        });
        test("lossless_short_range_uses_bounded_packets_and_matches_full_analysis", () => {
            var input = Path.Combine(folder, "long-timeline.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=90", "-c:v", "libx264", "-preset", "ultrafast", "-threads", "2", "-g", "50", "-sc_threshold", "0", input]).GetAwaiter().GetResult();
            var bounded = service.AnalyzeAsync(input, 31.3, 35.4, LosslessContainer.Mkv).GetAwaiter().GetResult();
            Check(bounded.IsBoundedAnalysis && bounded.AnalyzedPackets < 600 && bounded.Packets == 150 && Math.Abs(bounded.Start - 30) < .001 && Math.Abs(bounded.End - 36) < .001);
            var full = service.AnalyzeAsync(input, 31.3, 35.4, LosslessContainer.Mkv, fullScan: true).GetAwaiter().GetResult();
            Check(!full.IsBoundedAnalysis && full.AnalyzedPackets == 2250 && full.Start == bounded.Start && full.End == bounded.End && full.Packets == bounded.Packets);
            var output = service.ExportAsync(bounded, Path.Combine(folder, "bounded-output")).GetAwaiter().GetResult(); Check(File.Exists(output.Path));
        });
        test("lossless_retains_attached_cover_without_treating_it_as_main_video", () => {
            var image = Path.Combine(folder, "cover.jpg");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-frames:v", "1", "-update", "1", image]).GetAwaiter().GetResult();
            var input = Path.Combine(folder, "covered.mkv");
            engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0", "-c", "copy", "-attach", image, "-metadata:s:t", "mimetype=image/jpeg", "-metadata:s:t", "filename=cover.jpg", input]).GetAwaiter().GetResult();
            foreach (var container in new[] { LosslessContainer.Mkv, LosslessContainer.Mp4 }) {
                var plan = service.AnalyzeAsync(input, 3.2, 7.1, container).GetAwaiter().GetResult();
                var result = service.ExportAsync(plan, Path.Combine(folder, "cover-" + container)).GetAwaiter().GetResult();
                using var json = JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_streams", "-of", "json", result.Path]).GetAwaiter().GetResult());
                Check(json.RootElement.GetProperty("streams").EnumerateArray().Count(item => item.TryGetProperty("disposition", out var flags) && flags.GetProperty("attached_pic").GetInt32() == 1) == 1);
            }
        });
    }
}
