using System.Security.Cryptography;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class HdrPreserveChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "hdr-preserve"); Directory.CreateDirectory(folder);
        var probe = new MediaEngine(tools); var source = Path.Combine(folder, "hdr10.mkv");
        probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=12:d=2", "-f", "lavfi", "-i", "sine=d=2", "-c:v", "libx265", "-threads", "2", "-pix_fmt", "yuv420p10le", "-vf", "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc:range=limited", "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-color_range", "tv", "-x265-params", "pools=2:frame-threads=1:hdr10=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,50):max-cll=1000,400", "-c:a", "aac", "-metadata:s:a:0", "title=Dub - iTunes Russia", source]).GetAwaiter().GetResult();
        var media = probe.ProbeAsync(source).GetAwaiter().GetResult(); var hash = SHA256.HashData(File.ReadAllBytes(source));
        var engine = new UnifiedMediaEngine(new ProcessingContext(tools, folder, folder));
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        test("hdr10_probe_reads_real_bit_depth_and_static_metadata", () => Require(media.PixelFormat == "yuv420p10le" && media.Hdr10?.MaxCll == "1000,400" && media.Hdr10.MasterDisplay!.Contains("L(10000000,50)"), "Fixture metadata not read"));
        foreach (var format in new[] { 2, 3 }) foreach (var size in new int?[] { null, 1 }) {
            test("hdr10_cpu_export_" + format + (size == null ? "_quality" : "_size"), () => {
                var updates = new List<string>();
                var options = new EncodeOptions(folder, Encoder: "h264_amf", Quality: 28, TargetMegabytes: size, Start: .2, End: 1.8, Format: format, Preset: "Turbo", ToneMapHdr: false, PreserveHdr10: true);
                var output = engine.EncodeAsync(media, options, new InlineProgress<EncodeProgress>(p => updates.Add(p.Detail)), default, new(2, System.Diagnostics.ProcessPriorityClass.BelowNormal)).GetAwaiter().GetResult();
                var result = probe.ProbeAsync(output).GetAwaiter().GetResult(); Hdr10Policy.EnsureOutput(media, options, result);
                Require(result.VideoCodec == (format == 2 ? "hevc" : "av1") && result.ColorTransfer == "smpte2084" && result.AudioTracks == 1 && Math.Abs(result.Duration - 1.6) < .25, "Output HDR/streams/duration lost");
                Require(updates.Any(text => text.Contains("CPU", StringComparison.Ordinal)) && !updates.Any(text => text.Contains("zero-copy", StringComparison.Ordinal)), "HDR route claimed GPU");
                probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-i", output, "-map", "0:v", "-map", "0:a", "-f", "null", "-"]).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(folder, "output-" + format + "-" + (size ?? 0) + ".json"), probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-select_streams", "V:0", "-read_intervals", "%+#32", "-show_frames", "-show_streams", "-of", "json", output]).GetAwaiter().GetResult());
            });
        }
        test("hdr10_refuses_lost_metadata_or_8bit_before_publication", () => {
            var options = new EncodeOptions(folder, Format: 2, PreserveHdr10: true);
            foreach (var wrong in new[] { media with { PixelFormat = "yuv420p" }, media with { ColorTransfer = "bt709" }, media with { Hdr10 = null } }) {
                try { Hdr10Policy.EnsureOutput(media, options, wrong); throw new Exception("Broken HDR accepted"); } catch (InvalidOperationException) { }
            }
        });
        test("hdr10_rejects_unsupported_policies_and_retains_legacy_false", () => {
            var options = new EncodeOptions(folder, Format: 2, ToneMapHdr: false, PreserveHdr10: true);
            foreach (var wrong in new[] { media with { ColorTransfer = "arib-std-b67" }, media with { HasDolbyVision = true }, media with { HasDynamicHdr = true }, media with { IsHdr = false }, media with { PixelFormat = "yuv420p" } }) {
                try { EncodeRules.EnsureHdrAllowed(wrong, options); throw new Exception("Unsupported HDR accepted"); } catch (InvalidOperationException) { }
            }
            foreach (var wrong in new[] { options with { Format = 0 }, options with { ToneMapHdr = true } }) {
                try { EncodeRules.EnsureHdrAllowed(media, wrong); throw new Exception("Contradictory policy accepted"); } catch (ArgumentException) { }
            }
            try { EncodeRules.EnsureHdrAllowed(media, options with { PreserveHdr10 = false }); throw new Exception("Old false reinterpreted as HDR preservation"); } catch (InvalidOperationException) { }
            Require(EncodeRules.ShouldToneMapHdr(media, options with { PreserveHdr10 = false, ToneMapHdr = true }) && !EncodeRules.ShouldToneMapHdr(media, options), "SDR policy changed");
        });
        test("hdr10_data_preset_and_result_options_roundtrip", () => {
            var options = new EncodeOptions(folder, Format: 3, ToneMapHdr: false, PreserveHdr10: true);
            Require(JsonSerializer.Deserialize<EncodeOptions>(JsonSerializer.Serialize(options)) == options && PresetSettings.From(options).ApplyTo(options) == options, "HDR policy lost during serialization");
            var legacy = JsonSerializer.Deserialize<EncodeOptions>("{\"OutputFolder\":" + JsonSerializer.Serialize(folder) + ",\"ToneMapHdr\":false}")!;
            Require(!legacy.PreserveHdr10 && !EncodeRules.SameResultOptions(options, options with { PreserveHdr10 = false }, true), "Old policy or result comparison changed");
            Require(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))), "Source overwritten");
        });
        test("chapter_titles_survive_trim_and_dangling_mp4_reference_is_rejected", () => {
            var tags = Path.Combine(folder, "chapters.ffmetadata");
            File.WriteAllText(tags, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=500\ntitle=Opening\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=500\nEND=2000\ntitle=Second\n");
            var chapterSource = Path.Combine(folder, "chapters.mkv");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", source, "-f", "ffmetadata", "-i", tags, "-map", "0", "-map_metadata", "1", "-map_chapters", "1", "-c", "copy", chapterSource]).GetAwaiter().GetResult();
            var input = probe.ProbeAsync(chapterSource).GetAwaiter().GetResult();
            var output = engine.EncodeAsync(input, new(folder, Format: 2, ToneMapHdr: false, PreserveHdr10: true, Start: .2, End: 1.8, Preset: "Turbo"), null, default, new(2, System.Diagnostics.ProcessPriorityClass.BelowNormal)).GetAwaiter().GetResult();
            using var chapters = JsonDocument.Parse(probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-show_chapters", "-of", "json", output]).GetAwaiter().GetResult());
            Require(chapters.RootElement.GetProperty("chapters").EnumerateArray().Select(chapter => chapter.GetProperty("tags").GetProperty("title").GetString()).SequenceEqual(new[] { "Opening", "Second" }), "Chapter titles lost during trim");
            Mp4Inspector.Validate(output);
            var start = new System.Diagnostics.ProcessStartInfo(probe.Ffprobe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[] { "-v", "warning", "-show_chapters", "-of", "json", output }) start.ArgumentList.Add(argument);
            using (var process = System.Diagnostics.Process.Start(start)!) {
                var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                Task.WhenAll(stdout, stderr).GetAwaiter().GetResult(); process.WaitForExit();
                Require(process.ExitCode == 0 && !stderr.Result.Contains("UDTA parsing failed", StringComparison.Ordinal) && !stderr.Result.Contains("Referenced QT", StringComparison.Ordinal), "Chapter/audio metadata causes parser warnings: " + stderr.Result);
            }
            var bytes = File.ReadAllBytes(output); var position = bytes.AsSpan().IndexOf("chap"u8);
            Require(position > 0, "Fixture has no chapter reference");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(position + 4, 4), uint.MaxValue);
            var invalid = Path.Combine(folder, "dangling.mp4"); File.WriteAllBytes(invalid, bytes);
            try { Mp4Inspector.Validate(invalid); throw new Exception("Dangling chapter reference accepted"); } catch (InvalidOperationException) { }
        });
    }
}


