using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class PathStressChecks
{
    public static void Run(Action<string, Action> test, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "path-stress"); Directory.CreateDirectory(folder);
        var probe = new MediaEngine(tools);
        test("long_output_name_preserves_complete_unicode_and_suffix", () => {
            var name = Path.GetFileName(OutputNames.Combine(folder, new string('a', 245) + "😀", "_apri", ".mp4"));
            _ = new System.Text.UTF8Encoding(false, true).GetBytes(name);
            if (name.Length > 255 || !name.EndsWith("_apri.mp4", StringComparison.Ordinal)) throw new Exception("Truncated Unicode/suffix");
        });
        foreach (var extended in new[] { false, true }) {
            test("long_filename_" + (extended ? "extended" : "legacy") + "_collision_safe", () => {
                var inputFolder = Path.Combine(folder, extended ? "extended-input" : "legacy-input"); Directory.CreateDirectory(inputFolder);
                var input = Path.Combine(inputFolder, new string('a', 250) + ".mkv"); File.Copy(source, input, false);
                var info = probe.ProbeAsync(input).GetAwaiter().GetResult();
                var output = Path.Combine(folder, extended ? "extended-output" : "legacy-output");
                var engine = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(output, "state"), Path.Combine(output, "downloads")));
                var options = new EncodeOptions(output, End: 0.5, Preset: extended ? "Turbo" : "Balanced");
                var first = engine.EncodeAsync(info, options, null, default).GetAwaiter().GetResult(); var before = File.ReadAllBytes(first);
                var second = engine.EncodeAsync(info, options, null, default).GetAwaiter().GetResult();
                if (first == second || !File.Exists(second) || !before.SequenceEqual(File.ReadAllBytes(first))) throw new Exception("Collision overwrote output");
                probe.ValidateMp4Async(second, 0.5).GetAwaiter().GetResult();
                if (Directory.EnumerateFileSystemEntries(output).Any(path => Path.GetFileName(path).StartsWith(".apri", StringComparison.Ordinal))) throw new Exception("Staging leak");
            });
            test("deep_unicode_path_" + (extended ? "extended" : "legacy"), () => {
                var deep = Path.Combine(folder, extended ? "deep-extended" : "deep-legacy");
                while (Path.GetFullPath(deep).Length < 330) deep = Path.Combine(deep, "Длинная папка & ; 0123456789");
                Directory.CreateDirectory(deep); var input = Path.Combine(deep, "Исходник.mkv"); File.Copy(source, input, false);
                var info = probe.ProbeAsync(input).GetAwaiter().GetResult();
                var engine = new UnifiedMediaEngine(new ProcessingContext(tools, Path.Combine(folder, "data"), Path.Combine(folder, "downloads")));
                var result = engine.EncodeAsync(info, new(deep, End: 0.5, Preset: extended ? "Turbo" : "Balanced"), null, default).GetAwaiter().GetResult();
                if (result.Length <= 260 || !File.Exists(result)) throw new Exception("Did not exercise a real long path");
                probe.ValidateMp4Async(result, 0.5).GetAwaiter().GetResult();
            });
        }
    }
}
