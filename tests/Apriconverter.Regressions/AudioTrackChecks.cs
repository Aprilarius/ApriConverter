using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class AudioTrackChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "audio-tracks"); Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "Две дорожки & ;.mkv");
        var legacy = new MediaEngine(tools);
        legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=4",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=4", "-f", "lavfi", "-i", "sine=frequency=880:duration=4",
            "-map", "1:a", "-map", "0:v", "-map", "2:a", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "pcm_s16le",
            "-metadata:s:a:0", "language=rus", "-metadata:s:a:0", "title=Оригинал", "-metadata:s:a:1", "language=eng",
            "-metadata:s:a:1", "title=English", source]).GetAwaiter().GetResult();
        var media = legacy.ProbeAsync(source).GetAwaiter().GetResult();
        var engine = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(folder, "state"), Path.Combine(folder, "downloads")));
        static void Require(bool value, string message) { if (!value) throw new Exception(message); }
        string Encode(EncodeOptions options) => engine.EncodeAsync(media, options, null, default).GetAwaiter().GetResult();
        void Verify(string path, int count, double? expectedFrequency = null) {
            var info = legacy.ProbeAsync(path).GetAwaiter().GetResult();
            Require(info.AudioTracks == count, $"Expected {count} audio streams, got {info.AudioTracks}");
            if (expectedFrequency == null) return;
            var raw = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pcm");
            legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-n", "-i", path, "-map", "0:a:0", "-ss", "0.3", "-t", "1",
                "-ac", "1", "-ar", "8000", "-f", "s16le", raw]).GetAwaiter().GetResult();
            var bytes = File.ReadAllBytes(raw); var crossings = 0;
            for (var index = 2; index < bytes.Length; index += 2)
                if ((BitConverter.ToInt16(bytes, index) >= 0) != (BitConverter.ToInt16(bytes, index - 2) >= 0)) crossings++;
            var frequency = crossings * 8000d / bytes.Length;
            Require(Math.Abs(frequency - expectedFrequency.Value) < 40, $"Wrong audio content: expected {expectedFrequency}, measured {frequency:0.0} Hz");
        }
        test("probe_audio_metadata_uses_audio_relative_indices", () => {
            Require(media.AudioTracks == 2 && media.AudioStreams.Count == 2, "Audio stream list missing");
            Require(media.AudioStreams[0] is { Index: 0, Language: "rus", Title: "Оригинал", Channels: 1 }
                && media.AudioStreams[1] is { Index: 1, Language: "eng", Title: "English", Codec: "pcm_s16le" }, "Audio metadata or relative indices incorrect");
        });
        test("legacy_default_retains_all_audio", () => Verify(Encode(new(folder, End: 2)), 2));
        test("legacy_selects_second_audio_by_content", () => Verify(Encode(new(folder, End: 2, AudioTrack: 1)), 1, 880));
        test("legacy_two_pass_selection_and_mute", () => {
            Verify(Encode(new(folder, TargetMegabytes: 1, End: 2, AudioTrack: 1)), 1, 880);
            var muted = Encode(new(folder, TargetMegabytes: 1, End: 2, MuteAudio: true)); Verify(muted, 0);
            Require(new FileInfo(muted).Length <= 1_050_000, "Silent export exceeded the target tolerance");
        });
        foreach (var format in new[] { 2, 3, 4, 5, 6 }) {
            var selectedFormat = format;
            test($"extended_format_{format}_selection_and_mute", () => {
                Verify(Encode(new(folder, End: 1.5, Format: selectedFormat, Preset: "Turbo", AudioTrack: 1)), 1, 880);
                Verify(Encode(new(folder, End: 1.5, Format: selectedFormat, Preset: "Turbo", MuteAudio: true)), 0);
            });
        }
        foreach (var format in new[] { 7, 8, 9, 10 }) {
            var selectedFormat = format;
            test($"audio_format_{format}_selects_second_ignores_video_mute", () =>
                Verify(Encode(new(folder, End: 2, Format: selectedFormat, AudioTrack: 1, MuteAudio: true)), 1, 880));
        }
        test("extended_target_auto_selection_and_mute_survive_backend_choice", () => {
            Verify(Encode(new(folder, Encoder: "auto", TargetMegabytes: 1, End: 1.5, Format: 2, Preset: "Turbo", AudioTrack: 1)), 1, 880);
            Verify(Encode(new(folder, Encoder: "auto", TargetMegabytes: 1, End: 1.5, Format: 2, Preset: "Turbo", MuteAudio: true)), 0);
        });
        test("audio_default_still_extracts_first_stream", () => Verify(Encode(new(folder, End: 2, Format: 9)), 1, 440));
        test("remux_ignores_transcoding_audio_preferences", () =>
            Verify(Encode(new(folder, StreamCopy: true, Format: 1, AudioTrack: 99, MuteAudio: true)), 2));
        test("invalid_audio_selection_rejected_before_output", () => {
            var output = Path.Combine(folder, "invalid");
            foreach (var index in new[] { -1, 2 }) {
                try { Encode(new(output, AudioTrack: index)); throw new Exception("Missing track accepted"); }
                catch (ArgumentException) { }
            }
            Require(!Directory.Exists(output), "Invalid selection reached output creation");
        });
        test("silent_source_and_audio_only_input_are_handled", () => {
            var silent = Path.Combine(folder, "silent.mkv");
            legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0:V:0", "-c", "copy", "-an", silent]).GetAwaiter().GetResult();
            var silentMedia = legacy.ProbeAsync(silent).GetAwaiter().GetResult();
            Verify(engine.EncodeAsync(silentMedia, new(folder, MuteAudio: true, AudioTrack: 99), null, default).GetAwaiter().GetResult(), 0);
            try { engine.EncodeAsync(silentMedia, new(folder, Format: 9), null, default).GetAwaiter().GetResult(); throw new Exception("Silent input accepted for audio export"); }
            catch (ArgumentException) { }
            var audioOnly = Encode(new(folder, Format: 10, AudioTrack: 1));
            var audioMedia = legacy.ProbeAsync(audioOnly).GetAwaiter().GetResult();
            Require(audioMedia.IsAudioOnly && audioMedia.AudioStreams.Count == 1, "Audio-only metadata missing");
            Verify(engine.EncodeAsync(audioMedia, new(folder, Format: 9, AudioTrack: 0), null, default).GetAwaiter().GetResult(), 1, 880);
        });
        test("audio_budget_counts_only_exported_streams", () => {
            var defaults = new EncodeOptions(folder); var selected = defaults with { AudioTrack = 1 }; var muted = defaults with { MuteAudio = true };
            var all = EncodeRules.OutputAudioTracks(media, defaults); var one = EncodeRules.OutputAudioTracks(media, selected); var zero = EncodeRules.OutputAudioTracks(media, muted);
            Require(all == 2 && one == 1 && zero == 0, "Audio budget count incorrect");
            Require(EncodeRules.MinimumTargetMegabytes(3600, all) > EncodeRules.MinimumTargetMegabytes(3600, one)
                && EncodeRules.MinimumTargetMegabytes(3600, one) > EncodeRules.MinimumTargetMegabytes(3600, zero), "Minimum size did not shrink with audio budget");
            Require(EncodeRules.TargetVideoBitrate(300, 3600, zero) > EncodeRules.TargetVideoBitrate(300, 3600, one), "Silent budget was still reserved for audio");
        });
        test("selected_audio_outside_trim_does_not_reject_valid_video", () => {
            var input = Path.Combine(folder, "short-audio.mkv");
            legacy.RunToolAsync(legacy.Ffmpeg, ["-v", "error", "-n", "-i", source, "-f", "lavfi", "-i", "sine=frequency=440:duration=1",
                "-map", "0:V:0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "pcm_s16le", input]).GetAwaiter().GetResult();
            var info = legacy.ProbeAsync(input).GetAwaiter().GetResult();
            foreach (var format in new[] { 0, 5 }) {
                var result = engine.EncodeAsync(info, new(folder, Start: 3, End: 4, Format: format, AudioTrack: 0), null, default).GetAwaiter().GetResult();
                Verify(result, 0);
            }
        });
        test("audio_options_backward_compatibility_and_roundtrip", () => {
            var oldOptions = new { OutputFolder = folder, Quality = 23, Format = 0 };
            var path = Path.Combine(folder, "old-queue.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { Schema = 1, Defaults = oldOptions, ParallelJobs = 1,
                Files = new[] { new { SourcePath = source, ResultPath = (string?)null, Profile = oldOptions, ResultOptions = oldOptions } } }));
            var original = File.ReadAllText(path); var store = new QueueStore(path); var old = store.Load()!;
            Require(old.Defaults.AudioTrack == null && !old.Defaults.MuteAudio && old.Files[0].Profile?.AudioTrack == null && File.ReadAllText(path) == original, "Old queue changed on load or defaults changed");
            var options = new EncodeOptions(folder, AudioTrack: 1, MuteAudio: true);
            store.Save(old with { Defaults = options, Files = [old.Files[0] with { Profile = options, ResultOptions = options }] });
            var restored = store.Load()!;
            Require(restored.Schema == 1 && restored.Defaults == options && restored.Files[0].Profile == options && restored.Files[0].ResultOptions == options, "New audio settings lost in queue roundtrip");
        });
        test("audio_result_invalidation_respects_effective_choices", () => {
            var options = new EncodeOptions(folder);
            Require(!EncodeRules.SameResultOptions(options, options with { AudioTrack = 1 }, false)
                && !EncodeRules.SameResultOptions(options, options with { MuteAudio = true }, false), "Changed audio reused stale output");
            Require(EncodeRules.SameResultOptions(options with { MuteAudio = true }, options with { MuteAudio = true, AudioTrack = 1 }, false), "Muted output depended on hidden track");
            Require(EncodeRules.SameResultOptions(options with { Format = 9 }, options with { Format = 9, MuteAudio = true, AudioTrack = 0 }, false), "Audio export depended on video mute or implicit first-track spelling");
            Require(EncodeRules.SameResultOptions(options with { StreamCopy = true, Format = 1 }, options with { StreamCopy = true, Format = 1, AudioTrack = 1, MuteAudio = true }, false), "Remux depended on ignored audio preferences");
        });
    }
}
