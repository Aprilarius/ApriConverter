using System.Text.Json;
using Apriconverter.Core;

internal static class AudioPruneAuditChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "prune-audit"); Directory.CreateDirectory(folder);
        var probe = new MediaEngine(tools); var service = new AudioPruneService(tools, new(2, System.Diagnostics.ProcessPriorityClass.BelowNormal));
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        string Make(string name, int lastDuration) {
            var path = Path.Combine(folder, name + ".mkv");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=3", "-f", "lavfi", "-i", "sine=d=3", "-f", "lavfi", "-i", "sine=frequency=880:d=" + lastDuration, "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-threads", "2", "-c:a", "pcm_s16le", path]).GetAwaiter().GetResult();
            return path;
        }
        var source = Make("long-audio", 6); var shortSource = Make("equal", 3);
        AudioPruneResult Export(string input) {
            var plan = service.AnalyzeAsync(input, [0], false, 0, LosslessContainer.Mkv).GetAwaiter().GetResult();
            return service.ExportAsync(plan, Path.Combine(folder, "exports")).GetAwaiter().GetResult();
        }
        test("prune_audit_removing_long_audio_preserves_shorter_video", () => {
            var result = Export(source); var media = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(media.AudioTracks == 1 && Math.Abs(media.Duration - 3) < .1, "Duration still follows removed six-second audio");
        });
        test("prune_audit_nonzero_source_origin_is_not_extra_duration", () => {
            var offset = Path.Combine(folder, "offset.mkv");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", shortSource, "-map", "0", "-c", "copy", "-output_ts_offset", "5", offset]).GetAwaiter().GetResult();
            var result = Export(offset); var actual = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(actual.AudioTracks == 1 && actual.Duration < 3.2, "Time origin treated as five seconds of content");
        });
        test("prune_audit_mp4_validation_follows_retained_video_not_removed_audio", () => {
            var mp4 = Path.Combine(folder, "long-audio.mp4");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0", "-c:v", "copy", "-c:a", "aac", mp4]).GetAwaiter().GetResult();
            var plan = service.AnalyzeAsync(mp4, [0], false, 0, LosslessContainer.Mp4).GetAwaiter().GetResult();
            var result = service.ExportAsync(plan, Path.Combine(folder, "mp4-export")).GetAwaiter().GetResult();
            var actual = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(actual.AudioTracks == 1 && Math.Abs(actual.Duration - 3) < .1, "MP4 validator still follows removed long audio");
            probe.ValidateMp4Async(result.Path, 3, requireH264: false).GetAwaiter().GetResult();
        });
        var caption = Path.Combine(folder, "caption.srt"); File.WriteAllText(caption, "1\n00:00:00,200 --> 00:00:02,500\nПример\n");
        test("prune_audit_keeps_explicit_zero_subtitle_dispositions", () => {
            var subtitles = Path.Combine(folder, "two-subtitles.mkv");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", shortSource, "-i", caption, "-i", caption, "-map", "0", "-map", "1:s", "-map", "2:s", "-c", "copy", "-disposition:s:0", "0", "-disposition:s:1", "0", subtitles]).GetAwaiter().GetResult();
            var result = Export(subtitles);
            using var json = JsonDocument.Parse(probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-select_streams", "s", "-show_entries", "stream_disposition=default", "-of", "json", result.Path]).GetAwaiter().GetResult());
            Require(json.RootElement.GetProperty("streams").GetArrayLength() == 2 && json.RootElement.GetProperty("streams").EnumerateArray().All(stream => stream.GetProperty("disposition").GetProperty("default").GetInt32() == 0), "FFmpeg silently chose default subtitles");
        });
        test("prune_audit_cover_before_attachment_keeps_both_resources", () => {
            var image = Path.Combine(folder, "cover.png"); var note = Path.Combine(folder, "note.txt"); var covered = Path.Combine(folder, "cover-first.mkv"); File.WriteAllText(note, "Preserve resource order independently from media");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "color=red:s=32x32", "-frames:v", "1", image]).GetAwaiter().GetResult();
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", shortSource, "-map", "0", "-c", "copy", "-attach", image, "-metadata:s:t:0", "filename=cover.png", "-metadata:s:t:0", "mimetype=image/png", "-attach", note, "-metadata:s:t:1", "mimetype=text/plain", covered]).GetAwaiter().GetResult();
            var result = Export(covered); Require(probe.ProbeAsync(result.Path).GetAwaiter().GetResult().AudioTracks == 1, "Cover/resource interleaving blocks pruning");
        });
        test("prune_audit_rejects_internal_packet_timing_drift", () => {
            var target = Path.Combine(folder, "timing"); var plan = service.AnalyzeAsync(shortSource, [0], false, 0, LosslessContainer.Mkv).GetAwaiter().GetResult(); var tampered = false;
            try {
                service.ExportAsync(plan, target, new InlineProgress<EncodeProgress>(progress => {
                    if (progress.Percent != 55) return;
                    var input = Directory.EnumerateFiles(target, "streams.mkv", SearchOption.AllDirectories).Single(); var changed = Path.Combine(folder, "timing-copy.mkv");
                    var before = Packets(input);
                    probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", input, "-map", "0", "-c", "copy", "-bsf:a:0", "setts=pts='PTS+if(between(N,20,40),0.01/TB,0)':dts='DTS+if(between(N,20,40),0.01/TB,0)'", changed]).GetAwaiter().GetResult();
                    var after = Packets(changed);
                    Require(before.Length == after.Length && before.Select(packet => packet.Hash).SequenceEqual(after.Select(packet => packet.Hash)) && before[0].Pts == after[0].Pts && before[^1].Pts == after[^1].Pts && before.Zip(after).Any(pair => Math.Abs(pair.First.Pts - pair.Second.Pts) > .005), "Timing corruption fixture did not preserve payload/endpoints");
                    tampered = true; File.Move(changed, input, true); // Only this test's exclusively owned staging file.
                })).GetAwaiter().GetResult();
                throw new Exception("Internally shifted packets were published despite unchanged endpoints");
            } catch (InvalidOperationException error) { Require(tampered && error.Message.Contains("синхронизац", StringComparison.OrdinalIgnoreCase), "Rejected for an unrelated reason: " + error.Message); }
            Require(!Directory.EnumerateFileSystemEntries(target).Any(), "Rejected timing result left staging");
        });
        (double Pts, string Hash)[] Packets(string path) {
            using var json = JsonDocument.Parse(probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-select_streams", "a:0", "-show_packets", "-show_data_hash", "sha256", "-show_entries", "packet=pts_time,data_hash", "-of", "json", path]).GetAwaiter().GetResult());
            return json.RootElement.GetProperty("packets").EnumerateArray().Select(packet => (double.Parse(packet.GetProperty("pts_time").GetString()!, System.Globalization.CultureInfo.InvariantCulture), packet.GetProperty("data_hash").GetString()!)).ToArray();
        }
    }
}
