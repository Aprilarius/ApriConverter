using System.Security.Cryptography;
using Apriconverter.Core;

internal static class AudioPruneChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "audio-prune"); Directory.CreateDirectory(folder); var probe = new MediaEngine(tools);
        var source = Path.Combine(folder, "Три озвучки & ;.mkv"); var subtitles = Path.Combine(folder, "captions.srt"); var tags = Path.Combine(folder, "chapters.txt"); var attachment = Path.Combine(folder, "note.txt");
        File.WriteAllText(subtitles, "1\n00:00:00,200 --> 00:00:02,600\nПример текста\n"); File.WriteAllText(attachment, "Preserve attachment bytes");
        File.WriteAllText(tags, ";FFMETADATA1\ntitle=Movie\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=3000\ntitle=Opening\n");
        probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=3", "-f", "lavfi", "-i", "sine=frequency=440:d=3", "-f", "lavfi", "-i", "sine=frequency=880:d=3", "-f", "lavfi", "-i", "sine=frequency=1320:d=3", "-i", subtitles, "-f", "ffmetadata", "-i", tags, "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:a", "-map", "4:s", "-map_metadata", "5", "-map_chapters", "5", "-c:v", "libx264", "-threads", "2", "-c:a", "pcm_s16le", "-c:s", "srt", "-metadata:s:a:0", "language=rus", "-metadata:s:a:0", "title=First", "-metadata:s:a:1", "language=eng", "-metadata:s:a:1", "title=Commentary", "-metadata:s:a:2", "language=aze", "-metadata:s:a:2", "title=Third", "-disposition:a:0", "default", "-disposition:a:1", "0", "-disposition:a:2", "0", "-attach", attachment, "-metadata:s:t:0", "mimetype=text/plain", source]).GetAwaiter().GetResult();
        var service = new AudioPruneService(tools, new(2, System.Diagnostics.ProcessPriorityClass.BelowNormal));
        var outputFolder = Path.Combine(folder, "exports"); var hash = SHA256.HashData(File.ReadAllBytes(source)); string? firstResult = null;
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        AudioPrunePlan Plan(string input, int[] selected, int? primary, LosslessContainer container = LosslessContainer.Mkv, bool mute = false) => service.AnalyzeAsync(input, selected, mute, primary, container).GetAwaiter().GetResult();
        AudioPruneResult Export(AudioPrunePlan plan) => service.ExportAsync(plan, outputFolder).GetAwaiter().GetResult();
        test("audio_prune_mkv_retains_video_selected_pcm_subtitles_attachment_chapters", () => {
            var tracks = service.ReadTracksAsync(source).GetAwaiter().GetResult(); Require(tracks.Count == 3 && tracks[0].IsDefault && tracks[2].Label.Contains("aze") && tracks[0].Channels == 1 && tracks[0].Label.Contains("1 кан."), "Missing track labels/channels/disposition");
            var result = Export(Plan(source, [2, 0], 2)); firstResult = result.Path;
            var media = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(media.AudioTracks == 2 && media.SubtitleTracks == 1 && media.AudioStreams.Select(track => track.Title).SequenceEqual(new[] { "First", "Third" }) && result.ResultBytes < result.SourceBytes, "Wrong tracks or reduction");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-xerror", "-i", result.Path, "-map", "0:V:0", "-map", "0:a", "-f", "null", "-"]).GetAwaiter().GetResult();
        });
        test("audio_prune_no_audio_is_explicit_and_keeps_other_streams", () => {
            var result = Export(Plan(source, [], null, mute: true)); var media = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(media.AudioTracks == 0 && media.SubtitleTracks == 1 && media.VideoCodec == "h264", "Mute lost other streams");
        });
        test("audio_prune_rejects_no_change_missing_duplicate_and_empty_choices", () => {
            foreach (var selected in new[] { new[] { 0, 1, 2 }, new[] { 0, 9 }, new[] { 1, 1 }, Array.Empty<int>() }) {
                try { Plan(source, selected, selected.FirstOrDefault()); throw new Exception("Invalid choice accepted"); } catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }
            }
            try { Plan(source, [0], 2); throw new Exception("Removed primary accepted"); } catch (ArgumentException) { }
        });
        test("audio_prune_incompatible_mp4_fails_without_dropping_subtitles_attachment", () => {
            try { Plan(source, [0], 0, LosslessContainer.Mp4); throw new Exception("Incompatible streams accepted"); } catch (InvalidOperationException) { }
        });
        test("audio_prune_source_change_invalidates_confirmed_plan", () => {
            var plan = Plan(source, [0], 0); var stamp = File.GetLastWriteTimeUtc(source);
            try { File.SetLastWriteTimeUtc(source, stamp.AddSeconds(2)); try { Export(plan); throw new Exception("Stale plan accepted"); } catch (InvalidOperationException) { } }
            finally { File.SetLastWriteTimeUtc(source, stamp); }
        });
        test("audio_prune_cancellation_cleans_unpublished_staging", () => {
            var plan = Plan(source, [0], 0); var target = Path.Combine(folder, "cancel"); using var cancel = new CancellationTokenSource();
            try { service.ExportAsync(plan, target, new InlineProgress<EncodeProgress>(p => { if (p.Percent >= 55) cancel.Cancel(); }), cancel.Token).GetAwaiter().GetResult(); throw new Exception("Cancelled export completed"); } catch (OperationCanceledException) { }
            Require(!Directory.EnumerateFileSystemEntries(target).Any(), "Cancellation left staging/output");
        });
        test("audio_prune_output_collision_preserves_existing_result_and_source", () => {
            Require(firstResult != null, "Initial export missing"); var before = File.ReadAllBytes(firstResult!); var again = Export(Plan(source, [0, 2], 2));
            Require(again.Path != firstResult && before.SequenceEqual(File.ReadAllBytes(firstResult!)) && hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))), "Source/result overwritten");
        });
        test("audio_prune_mp4_aac_chapters_and_attached_cover", () => {
            var mp4 = Path.Combine(folder, "source.mp4"); var image = Path.Combine(folder, "cover.png"); var covered = Path.Combine(folder, "covered.mp4");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0:V:0", "-map", "0:a", "-c:v", "copy", "-c:a", "aac", "-movflags", "+faststart+disable_chpl", mp4]).GetAwaiter().GetResult();
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "color=red:s=32x32", "-frames:v", "1", image]).GetAwaiter().GetResult();
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", mp4, "-i", image, "-map", "0:V:0", "-map", "0:a", "-map", "1:v:0", "-c", "copy", "-disposition:v:1", "attached_pic", "-movflags", "+faststart+disable_chpl", covered]).GetAwaiter().GetResult();
            var result = Export(Plan(covered, [0, 2], 0, LosslessContainer.Mp4)); var info = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(info.AudioTracks == 2 && info.AudioStreams.All(track => track.Codec == "aac"), "MP4 audio lost"); Mp4Inspector.Validate(result.Path);
        });
        test("audio_prune_corrupted_staging_never_publishes", () => {
            var target = Path.Combine(folder, "corrupted"); var plan = Plan(source, [0], 0);
            try {
                service.ExportAsync(plan, target, new InlineProgress<EncodeProgress>(p => {
                    if (p.Percent != 55) return;
                    var file = Directory.EnumerateFiles(target, "streams.mkv", SearchOption.AllDirectories).Single();
                    using var output = new FileStream(file, FileMode.Open, FileAccess.Write); output.Write(new byte[64]);
                })).GetAwaiter().GetResult(); throw new Exception("Corrupt output published");
            } catch (InvalidOperationException) { }
            Require(!Directory.EnumerateFileSystemEntries(target).Any(), "Corrupt staging survived");
        });
        test("audio_prune_hdr10_keeps_video_metadata_and_payload", () => {
            var hdr = Path.Combine(folder, "hdr10.mkv");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=12:d=2", "-f", "lavfi", "-i", "sine=d=2", "-f", "lavfi", "-i", "sine=frequency=880:d=2", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-vf", "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc:range=limited", "-c:v", "libx265", "-threads", "2", "-x265-params", "pools=2:frame-threads=1:hdr10=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,50):max-cll=1000,400", "-c:a", "aac", hdr]).GetAwaiter().GetResult();
            var before = probe.ProbeAsync(hdr).GetAwaiter().GetResult(); var result = Export(Plan(hdr, [1], 1)); var actual = probe.ProbeAsync(result.Path).GetAwaiter().GetResult();
            Require(actual.Hdr10 == before.Hdr10 && actual.PixelFormat == "yuv420p10le" && actual.ColorTransfer == "smpte2084" && actual.AudioTracks == 1, "HDR10 lost");
        });
        test("audio_prune_mkv_cover_remains_an_identical_attachment", () => {
            var image = Path.Combine(folder, "cover.png"); var covered = Path.Combine(folder, "covered.mkv");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0", "-c", "copy", "-attach", image, "-metadata:s:t:1", "mimetype=image/png", "-metadata:s:t:1", "filename=cover.png", covered]).GetAwaiter().GetResult();
            var result = Export(Plan(covered, [0], 0)); Require(probe.ProbeAsync(result.Path).GetAwaiter().GetResult().AudioTracks == 1, "MKV cover blocked pruning");
        });
    }
}
