using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class PurposePresetChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "purpose"); Directory.CreateDirectory(folder);
        var probe = new MediaEngine(tools); var engine = new UnifiedMediaEngine(new ProcessingContext(tools, folder, folder));
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        var resources = new EncodingResources(2, System.Diagnostics.ProcessPriorityClass.BelowNormal);
        test("purpose_catalog_is_separate_stable_and_requires_explicit_target", () => {
            Require(BuiltInPresets.All.Select(item => item.Id).SequenceEqual(new[] { "telegram-h264-v1", "phone-h264-v1", "reduce-size-h264-v1" }), "Catalog IDs changed");
            try { BuiltInPresets.All[2].Create(); throw new Exception("Implicit target accepted"); } catch (ArgumentException) { }
            var context = new EncodeOptions(folder, Start: 1, End: 2, AudioSelection: "1", AudioChannels: 1);
            var applied = BuiltInPresets.All[0].Create().ApplyTo(context);
            Require(applied is { Start: 1, End: 2, OutputFolder: var path, AudioSelection: null, AudioTrack: null, AudioBitrateKbps: 128, AudioChannels: null, MuteAudio: false, DropSubtitles: false } && path == folder, "Recipe changed context or silently removed streams");
        });
        foreach (var shape in new[] { (Name: "small", Size: "320x180", W: 320, H: 180), (Name: "portrait", Size: "180x320", W: 180, H: 320), (Name: "large", Size: "1440x810", W: 1280, H: 720) }) {
            test("purpose_real_export_no_upscale_" + shape.Name, () => {
                var source = Path.Combine(folder, shape.Name + ".mkv");
                probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=" + shape.Size + ":r=25:d=2", "-f", "lavfi", "-i", "sine=d=2", "-f", "lavfi", "-i", "sine=frequency=880:d=2", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-threads", "2", "-preset", "ultrafast", "-c:a", "aac", source]).GetAwaiter().GetResult();
                var media = probe.ProbeAsync(source).GetAwaiter().GetResult();
                foreach (var recipe in BuiltInPresets.All) {
                    var options = recipe.Create(recipe.NeedsTarget ? 1 : null).ApplyTo(new(folder));
                    var output = engine.EncodeAsync(media, options, null, default, resources).GetAwaiter().GetResult(); var actual = probe.ProbeAsync(output).GetAwaiter().GetResult();
                    Require(actual.VideoCodec == "h264" && actual.AudioTracks == 2 && actual.AudioStreams.All(track => track.Codec == "aac"), "Recipe changed audio track count or codec");
                    var expectedW = recipe.Id.StartsWith("telegram", StringComparison.Ordinal) ? shape.W : int.Parse(shape.Size.Split('x')[0]);
                    var expectedH = recipe.Id.StartsWith("telegram", StringComparison.Ordinal) ? shape.H : int.Parse(shape.Size.Split('x')[1]);
                    Require(actual.Width == expectedW && actual.Height == expectedH, "Recipe upscaled or distorted orientation");
                    Require(actual.Duration > 1.8 && actual.Duration < 2.2, "Duration changed");
                    probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-i", output, "-map", "0:v", "-map", "0:a", "-f", "null", "-"]).GetAwaiter().GetResult();
                    if (recipe.NeedsTarget) Require(new FileInfo(output).Length <= 1_050_000, "Target size exceeded bound");
                }
            });
        }
        test("purpose_rotation_is_applied_without_distortion", () => {
            var rotated = Path.Combine(folder, "rotated.mp4");
            probe.RunToolAsync(probe.Ffmpeg, ["-v", "error", "-n", "-display_rotation:v:0", "90", "-i", Path.Combine(folder, "small.mkv"), "-map", "0", "-c", "copy", rotated]).GetAwaiter().GetResult();
            var rotation = probe.RunToolAsync(probe.Ffprobe, ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream_side_data=rotation", "-of", "json", rotated]).GetAwaiter().GetResult();
            Require(rotation.Contains("90", StringComparison.Ordinal), "Test fixture has no rotation");
            var input = probe.ProbeAsync(rotated).GetAwaiter().GetResult();
            var output = engine.EncodeAsync(input, BuiltInPresets.All[1].Create().ApplyTo(new(folder)), null, default, resources).GetAwaiter().GetResult();
            var result = probe.ProbeAsync(output).GetAwaiter().GetResult(); Require(result.Width == 180 && result.Height == 320, "Rotation lost or applied twice");
        });
    }
}
