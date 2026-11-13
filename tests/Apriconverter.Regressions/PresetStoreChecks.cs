using System.Text.Json;
using Apriconverter.Core;

internal static class PresetStoreChecks
{
    public static void Run(Action<string, Action> test, string root)
    {
        var folder = Path.Combine(root, "presets"); Directory.CreateDirectory(folder);
        var context = new EncodeOptions(Path.Combine(folder, "private-output"), Start: 2, End: 9, Format: 2,
            TargetMegabytes: 50, DropSubtitles: true, Resolution: "1280 × 720", ToneMapHdr: true, MuteAudio: true);
        var saved = new EncodingPreset(Guid.NewGuid(), "Мой пресет", PresetSettings.From(context));
        void Check(bool value) { if (!value) throw new Exception("Preset invariant failed"); }
        void Rejected(Action action) { try { action(); } catch (Exception e) when (e is ArgumentException or JsonException or IOException or UnauthorizedAccessException) { return; } throw new Exception("Invalid catalog was accepted"); }
        test("presets_roundtrip_without_source_paths_or_trim", () => {
            var path = Path.Combine(folder, "roundtrip.json"); var store = new PresetStore(path); store.Save([saved]);
            Check(store.Load().Single() == saved);
            var json = File.ReadAllText(path);
            Check(!json.Contains("OutputFolder") && !json.Contains("\"Start\"") && !json.Contains("\"End\"") && !json.Contains("IsValid"));
            var applied = store.Load()[0].Settings.ApplyTo(new(context.OutputFolder, Start: 1, End: 4));
            Check(applied.Start == 1 && applied.End == 4 && applied.OutputFolder == context.OutputFolder && applied.Format == 2 && applied.MuteAudio && applied.TargetMegabytes == 50);
        });
        test("presets_reject_duplicate_names_ids_and_invalid_settings", () => {
            var store = new PresetStore(Path.Combine(folder, "invalid.json"));
            Rejected(() => store.Save([saved, saved with { Id = Guid.NewGuid(), Name = "МОЙ ПРЕСЕТ" }]));
            Rejected(() => store.Save([saved, saved with { Name = "Другое имя" }]));
            Rejected(() => store.Save([saved with { Settings = saved.Settings with { Format = 99 } }]));
            Rejected(() => store.Save([saved with { Name = " \n " }]));
            Check(store.Load().Count == 0);
        });
        test("presets_unknown_schema_never_overwritten", () => {
            var path = Path.Combine(folder, "future.json"); File.WriteAllText(path, "{\"Schema\":9,\"Presets\":[]}");
            var before = File.ReadAllBytes(path); var store = new PresetStore(path);
            Rejected(() => store.Load()); Rejected(() => store.Save([saved])); Check(before.SequenceEqual(File.ReadAllBytes(path)));
        });
        test("presets_damaged_json_never_overwritten", () => {
            var path = Path.Combine(folder, "damaged.json"); File.WriteAllText(path, "{\"Schema\":1,");
            var before = File.ReadAllBytes(path); Rejected(() => new PresetStore(path).Save([saved])); Check(before.SequenceEqual(File.ReadAllBytes(path)));
        });
        test("presets_limits_and_null_entries_fail_closed", () => {
            var path = Path.Combine(folder, "limits.json"); var store = new PresetStore(path);
            Rejected(() => store.Save(Enumerable.Range(0, 201).Select(index => saved with { Id = Guid.NewGuid(), Name = "P" + index }).ToArray()));
            File.WriteAllText(path, "{\"Schema\":1,\"Presets\":[null]}"); Rejected(() => store.Load());
            File.WriteAllText(path, new string(' ', 1_048_577)); Rejected(() => store.Load());
        });
        test("presets_atomic_write_failure_preserves_old_library", () => {
            var path = Path.Combine(folder, "locked.json"); var store = new PresetStore(path); store.Save([saved]);
            var before = File.ReadAllBytes(path);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) Rejected(() => store.Save([saved with { Name = "Новое" }]));
            Check(before.SequenceEqual(File.ReadAllBytes(path)) && !Directory.EnumerateFiles(folder, "locked.json.*.tmp").Any());
        });
    }
}
