using System.Security.Cryptography;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class MultiAudioChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "multi-audio"); Directory.CreateDirectory(folder);
        var probe = new MediaEngine(tools); var source = Path.Combine(folder, "three.mkv");
        probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=4", "-f", "lavfi", "-i", "sine=frequency=440:d=4", "-f", "lavfi", "-i", "sine=frequency=880:d=4", "-f", "lavfi", "-i", "sine=frequency=1320:d=4", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:a", "-c:v", "libx264", "-preset", "ultrafast", "-threads", "2", "-c:a", "pcm_s16le", "-ac", "2", "-metadata:s:a:0", "language=rus", "-metadata:s:a:0", "title=Original", "-metadata:s:a:1", "language=eng", "-metadata:s:a:2", "language=aze", "-metadata:s:a:2", "title=Third", source]).GetAwaiter().GetResult();
        var hash = SHA256.HashData(File.ReadAllBytes(source)); var media = probe.ProbeAsync(source).GetAwaiter().GetResult();
        var engine = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(folder, "state"), Path.Combine(folder, "downloads")));
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        string Encode(EncodeOptions options) => engine.EncodeAsync(media, options, null, default, new(2, System.Diagnostics.ProcessPriorityClass.BelowNormal)).GetAwaiter().GetResult();
        void Verify(string file, int tracks, int channels, bool languages = true, int? bitrate = null) {
            var result = probe.ProbeAsync(file).GetAwaiter().GetResult(); Require(result.AudioTracks == tracks && result.AudioStreams.All(track => track.Channels == channels), "Wrong selected tracks/channels");
            if (languages) Require(result.AudioStreams[0].Language == "rus" && result.AudioStreams[^1].Language == "aze" && result.AudioStreams[0].Title == "Original" && result.AudioStreams[^1].Title == "Third", "Audio language/title/order lost");
            if (bitrate is int kbps) {
                using var json = JsonDocument.Parse(probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-select_streams", "a", "-show_entries", "stream=bit_rate", "-of", "json", file]).GetAwaiter().GetResult());
                Require(json.RootElement.GetProperty("streams").EnumerateArray().All(track => double.Parse(track.GetProperty("bit_rate").GetString()!, System.Globalization.CultureInfo.InvariantCulture) is var actual && actual >= kbps * 800 && actual <= kbps * 1200), "Encoded audio bitrate ignored requested setting");
            }
            for (var track = 0; track < tracks; track++) {
                var raw = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pcm");
                probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-i", file, "-map", "0:a:" + track, "-ss", "0.3", "-t", "1", "-ac", "1", "-ar", "8000", "-f", "s16le", raw]).GetAwaiter().GetResult();
                var bytes = File.ReadAllBytes(raw); var crossings = 0; for (var index = 2; index < bytes.Length; index += 2) if ((BitConverter.ToInt16(bytes, index) >= 0) != (BitConverter.ToInt16(bytes, index - 2) >= 0)) crossings++;
                var hz = crossings * 8000d / bytes.Length; Require(Math.Abs(hz - (tracks == 1 || track == 1 ? 1320 : 440)) < 40, "Wrong selected audio content");
            }
        }
        test("multi_audio_legacy_selects_subset_channels_and_languages", () => Verify(Encode(new(folder, AudioSelection: "2,0", AudioBitrateKbps: 96, AudioChannels: 1)), 2, 1, bitrate: 96));
        test("multi_audio_two_pass_retains_selected_languages", () => Verify(Encode(new(folder, TargetMegabytes: 1, AudioSelection: "0,2", AudioBitrateKbps: 128, AudioChannels: 2)), 2, 2));
        foreach (var format in new[] { 2, 3, 4, 5, 6 }) {
            var selected = format;
            test("multi_audio_extended_format_" + selected, () => Verify(Encode(new(folder, Format: selected, Preset: "Turbo", AudioSelection: "0,2", AudioBitrateKbps: 96, AudioChannels: 1)), 2, 1, selected != 6));
        }
        test("multi_audio_extraction_uses_one_track_and_requested_channels", () => {
            foreach (var format in new[] { 7, 8, 9, 10 }) Verify(Encode(new(folder, Format: format, AudioSelection: "2", AudioBitrateKbps: 96, AudioChannels: 1)), 1, 1, false);
        });
        test("multi_audio_rejects_missing_duplicate_and_ambiguous_choices", () => {
            foreach (var selection in new[] { "0,3", "0,0", "", "-1", "x" }) {
                try { Encode(new(Path.Combine(folder, "invalid"), AudioSelection: selection)); throw new Exception("Invalid audio subset accepted"); } catch (ArgumentException) { }
            }
            try { Encode(new(Path.Combine(folder, "invalid"), Format: 7, AudioSelection: "0,2")); throw new Exception("Audio tracks were implicitly mixed"); } catch (ArgumentException) { }
            Require(!Directory.Exists(Path.Combine(folder, "invalid")), "Invalid selection wrote output");
        });
        test("multi_audio_remux_ignores_transcoding_preferences", () => {
            var result = probe.ProbeAsync(Encode(new(folder, StreamCopy: true, Format: 1, AudioSelection: "99", AudioBitrateKbps: 32, AudioChannels: 1))).GetAwaiter().GetResult();
            Require(result.AudioTracks == 3 && result.AudioStreams.All(track => track.Channels == 2), "Remux changed audio streams");
        });
        test("multi_audio_budget_and_result_comparison_use_effective_settings", () => {
            Require(EncodeRules.TargetVideoBitrate(10, 60, 2, 64) - EncodeRules.TargetVideoBitrate(10, 60, 2, 320) == 512, "Audio budget ignored bitrate");
            Require(EncodeRules.MinimumTargetMegabytes(600, 2, 320) > EncodeRules.MinimumTargetMegabytes(600, 2, 64), "Minimum target ignored audio budget");
            Require(EncodeRules.SameResultOptions(new(folder, AudioTrack: 2), new(folder, AudioSelection: "2", AudioBitrateKbps: 192), false), "Equivalent legacy/new selection invalidates result");
            Require(!EncodeRules.SameResultOptions(new(folder, AudioSelection: "0,2"), new(folder, AudioSelection: "0,1"), false), "Changed subset considered complete");
        });
        test("multi_audio_queue_presets_and_legacy_json_are_compatible", () => {
            var old = JsonSerializer.Deserialize<EncodeOptions>("{\"OutputFolder\":" + JsonSerializer.Serialize(folder) + ",\"AudioTrack\":1}")!;
            Require(old is { AudioTrack: 1, AudioSelection: null, AudioBitrateKbps: null, AudioChannels: null }, "Old audio contract changed");
            var options = new EncodeOptions(folder, AudioSelection: "0,2", AudioBitrateKbps: 96, AudioChannels: 1);
            var queue = new QueueStore(Path.Combine(folder, "queue.json")); queue.Save(new(1, options, 1, [new(source, null, null, options)]));
            Require(queue.Load()?.Files[0].Profile == options, "Queue lost new fields");
            var store = new PresetStore(Path.Combine(folder, "presets.json")); store.Save([new(Guid.NewGuid(), "Two languages", PresetSettings.From(options))]);
            var applied = store.Load()[0].Settings.ApplyTo(options with { Start = 1, End = 3 });
            Require(applied is { AudioSelection: "0,2", AudioBitrateKbps: 96, AudioChannels: 1, Start: 1, End: 3 }, "Preset lost fields or changed trim");
            Require(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))), "Source changed");
        });
    }
}
