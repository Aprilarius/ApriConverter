using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class AudioLanguageExportUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        void Test(bool ok, string name) => check(ok, "language_export_" + name);
        var folder = Path.Combine(root, "language-export"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools); var first = Path.Combine(folder, "source-a.mkv"); var second = Path.Combine(folder, "source-b.mkv");
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=3", "-f", "lavfi", "-i", "sine=frequency=330:duration=3", "-f", "lavfi", "-i", "sine=frequency=660:duration=3", "-f", "lavfi", "-i", "sine=frequency=990:duration=3", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:a", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-metadata:s:a:0", "language=rus", "-metadata:s:a:1", "language=eng", "-metadata:s:a:2", "language=deu", "-disposition:a:0", "default", "-disposition:a:1", "0", "-disposition:a:2", "0", first]));
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", first, "-map", "0", "-c", "copy", "-metadata:s:a:0", "language=ita", "-metadata:s:a:1", "language=eng", "-metadata:s:a:2", "language=rus", second]));
        var state = Path.Combine(folder, "state"); var vm = new MainViewModel(tools, state) { OutputFolder = Path.Combine(folder, "exports") };
        try {
            pump(vm.ImportAsync([first, second])); var a = vm.Files.Single(x => x.Media.Path == first); var b = vm.Files.Single(x => x.Media.Path == second);
            var symbolic = new EncodeOptions(vm.OutputFolder, End: 1.5, AudioLanguages: "ru,en", AudioPrimaryLanguage: "ru");
            var ra = EncodeRules.ResolveAudioOptions(a.Media, symbolic); var rb = EncodeRules.ResolveAudioOptions(b.Media, symbolic);
            Test(ra.AudioSelection == "0,1" && rb.AudioSelection == "1,2" && ra.PrimaryAudioTrack == 0 && rb.PrimaryAudioTrack == 2, "same_rule_resolves_distinct_indices_and_primary");
            Test(EncodeRules.OutputAudioTracks(b.Media, symbolic) == 2 && EncodeRules.SameResultOptions(rb, symbolic, b.Media), "budget_and_result_comparison_use_resolved_selection");
            Test(!EncodeRules.AreValidOptions(symbolic with { AudioSelection = "0" }) && !EncodeRules.AreValidOptions(symbolic with { AudioPrimaryLanguage = "de" }), "conflicting_or_invalid_rule_rejected");
            Test(EncodeRules.SelectedAudioIndices(a.Media, symbolic with { Format = 1, StreamCopy = true }).Length == 3, "full_remux_unchanged");
            bool multiRejected = false; try { EncodeRules.EnsureAudioAllowed(a.Media, symbolic with { Format = 7 }); } catch (ArgumentException) { multiRejected = true; }
            Test(multiRejected, "audio_export_requires_one_match");
            var legacyJson = JsonSerializer.Serialize(new { OutputFolder = vm.OutputFolder, Format = 0 }); var legacy = JsonSerializer.Deserialize<EncodeOptions>(legacyJson)!;
            Test(legacy.AudioLanguages == null && EncodeRules.SelectedAudioIndices(a.Media, legacy).Length == 3, "old_options_json_preserves_all_audio");
            using (var defaults = vm.CreateEditor(null)) { defaults.UseLanguageRule = true; defaults.LanguageCodes = " ENG , rus "; defaults.PreferredLanguage = "rus"; defaults.ApplyCommand.Execute(null); Test(!defaults.HasError && vm.AudioLanguages == "en,ru", "defaults_apply_canonical_rule"); }
            a.Profile = new EncodeOptions(vm.OutputFolder, End: 1.5, AudioTrack: 2); a.RefreshProfile();
            Test(vm.GetFileOptions(a).AudioLanguages == null && vm.GetFileOptions(a).AudioTrack == 2, "individual_manual_profile_overrides_language_defaults");
            using (var draft = vm.CreateEditor(b)) {
                draft.UseLanguageRule = true; draft.LanguageCodes = "ru,en"; draft.PreferredLanguage = "ru";
                var before = b.Profile; Test(draft.IsDirty && b.Profile == before, "language_changes_are_draft_only");
                var view = new FileOptionsView { DataContext = draft }; view.FindControl<Expander>("FileAdvanced")!.IsExpanded = true;
                var window = new Window { Content = view, Width = 620, Height = 480 }; window.Show();
                view.GetVisualDescendants().OfType<ScrollViewer>().First().Offset = new Vector(0, 330);
                try { foreach (var language in UiText.Languages) { UiText.Current.SetLanguage(language.Code); foreach(var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light }) { Application.Current!.RequestedThemeVariant = theme; Drain(); using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, $"editor-{language.Code}-{theme}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); } } }
                finally { window.Close(); UiText.Current.SetLanguage("ru"); }
                draft.ApplyCommand.Execute(null); Test(!draft.HasError && b.Profile?.AudioLanguages == "en,ru" && b.Profile?.AudioSourceIdentity == null, "applied_profile_stays_symbolic");
            }
            var preset = PresetSettings.From(rb); Test(preset.AudioSelection == null && preset.PrimaryAudioTrack == null && preset.IsValid, "preset_drops_source_bound_indices");
            var store = new PresetStore(Path.Combine(folder, "presets.json")); store.Save([new(Guid.NewGuid(), "Languages", preset)]);
            Test(store.Load().Single().Settings.AudioLanguages == "en,ru", "preset_roundtrip");
            using(var editor = vm.CreateEditor(a)) { editor.LoadPreset(preset); Test(editor.IsDirty && a.Profile!.AudioTrack == 2, "preset_load_does_not_apply_to_file"); }
            a.Profile = symbolic; b.Profile = symbolic; a.RefreshProfile(); b.RefreshProfile();
            foreach (var route in new[] { "quality-h264", "size-h264", "quality-mkv", "audio-aac" }) {
                foreach (var item in vm.Files) item.Profile = symbolic with { Format = route == "quality-mkv" ? 4 : route == "audio-aac" ? 8 : 0, TargetMegabytes = route == "size-h264" ? 1 : null,
                    AudioLanguages = route == "audio-aac" ? "ru" : "ru,en", AudioPrimaryLanguage = "ru" };
                pump(vm.ConvertCommand.ExecuteAsync(null));
                Test(vm.Files.All(x => x.Status == "Готово" && File.Exists(x.ResultPath)), "route_completed_" + route);
                foreach(var item in vm.Files) {
                    MediaInfo? output = null; pump(Task.Run(async () => output = await engine.ProbeAsync(item.ResultPath!)));
                    var codes = output!.AudioStreams.Select(x => AudioLanguageResolver.Normalize(x.Language)).ToArray();
                    if(route != "audio-aac") Test(output.AudioTracks == 2 && codes.Order().SequenceEqual(new[] { "en", "ru" }) && AudioLanguageResolver.Normalize(output.AudioStreams.Single(x => x.IsDefault).Language) == "ru", "actual_languages_and_primary_" + route + "_" + item.Name);
                    else Test(output.AudioTracks == 1, "single_audio_output_" + item.Name);
                    for (var index = 0; index < output.AudioTracks; index++) {
                        var raw = Path.Combine(folder, route + "-" + item.Name + "-" + index + ".pcm");
                        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", item.ResultPath!, "-map", "0:a:" + index, "-t", "1", "-ac", "1", "-ar", "8000", "-c:a", "pcm_s16le", "-f", "s16le", raw]));
                        var expected = route == "audio-aac" ? item == a ? 330 : 990 : item == a ? index == 0 ? 330 : 660 : index == 0 ? 660 : 990;
                        Test(DominantTone(File.ReadAllBytes(raw)) == expected, "actual_audio_signal_" + route + "_" + item.Name + "_" + index);
                    }
                    Test(item.ResultOptions?.AudioSourceIdentity != null && item.ResultOptions.AudioSelection == (item == a ? "0" + (route == "audio-aac" ? "" : ",1") : route == "audio-aac" ? "2" : "1,2"), "result_options_capture_actual_indices_" + route + "_" + item.Name);
                }
            }
            using (var sample = vm.CreateEditor(b)) {
                sample.Format = 0; sample.UseLanguageRule = true; sample.LanguageCodes = "ru,en"; sample.PreferredLanguage = "ru"; sample.End = "1.25";
                var profile = b.Profile; var result = b.ResultPath; pump(sample.SampleCommand.ExecuteAsync(null));
                Test(!sample.HasError && File.Exists(b.SamplePath) && b.Profile == profile && b.ResultPath == result, "sample_uses_draft_without_mutating_profile_or_result");
                MediaInfo? preview = null; pump(Task.Run(async () => preview = await engine.ProbeAsync(b.SamplePath!)));
                Test(preview!.AudioTracks == 2 && AudioLanguageResolver.Normalize(preview.AudioStreams.Single(x => x.IsDefault).Language) == "ru", "sample_contains_resolved_audio_and_default");
            }
            using (var named = new FileOptionsEditor(vm, new QueueItem(a.Media with { Path = Path.Combine(folder, "Готово · Светлая.mkv") }), new EncodeOptions(vm.OutputFolder))) {
                UiText.Current.SetLanguage("de"); var namedView = new FileOptionsView { DataContext = named }; var namedWindow = new Window { Content = namedView, Width = 620, Height = 480 };
                namedWindow.Show(); Drain(); Test(namedView.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible && text.Text == "Готово · Светлая.mkv"), "user_filename_not_translated_in_editor"); namedWindow.Close(); UiText.Current.SetLanguage("ru");
            }
            var saved = new QueueStore(Path.Combine(state,"queue.json")).Load()!;
            Test(saved.Schema == 1 && saved.Defaults.AudioLanguages == "en,ru" && saved.Files.All(x => x.Profile?.AudioLanguages == "ru" && x.ResultOptions?.AudioSourceIdentity != null), "queue_persists_rules_and_concrete_results");
            usingRestore();
            void usingRestore() {
                var restored = new MainViewModel(tools, state);
                try { var outputs = Directory.GetFiles(vm.OutputFolder).Length; pump(restored.InitializeAsync([]));
                    Test(restored.Files.Count == 2 && restored.Files.All(x => x.Profile?.AudioLanguages == "ru" && x.ResultOptions?.AudioSourceIdentity != null), "restore_profiles_and_captured_results");
                    Test(!restored.IsBusy && !restored.Preview.HasActiveSession && Directory.GetFiles(vm.OutputFolder).Length == outputs, "restore_does_not_start_work_or_decoder");
                } finally { restored.ReleaseResources(); }
            }
            var frozen = EncodeRules.ResolveAudioOptions(a.Media, symbolic); var stamp = File.GetLastWriteTimeUtc(first); File.SetLastWriteTimeUtc(first, stamp.AddSeconds(2));
            try {
                Test(!EncodeRules.SameResultOptions(frozen, symbolic, a.Media), "changed_source_invalidates_completed_result");
                bool rejected = false; try { pump(engine.EncodeAsync(a.Media, frozen, null)); } catch (ArgumentException) { rejected = true; }
                Test(rejected, "engine_reprobes_and_rejects_stale_plan");
            } finally { File.SetLastWriteTimeUtc(first, stamp); }
            var bytes = File.ReadAllText(Path.Combine(state,"queue.json"));
            File.WriteAllText(Path.Combine(state,"queue.json"), bytes.Replace("\"ru\"", "\"unsupported-language\""));
            var protectedStore = new QueueStore(Path.Combine(state,"queue.json")); var broken = File.ReadAllText(Path.Combine(state,"queue.json"));
            bool blocked = false; try { protectedStore.Save(saved); } catch (IOException) { blocked = true; }
            Test(blocked && File.ReadAllText(Path.Combine(state,"queue.json")) == broken, "invalid_language_snapshot_not_silently_overwritten");
            var orphan = saved with { Files = saved.Files.Select(row => row with { Profile = row.Profile! with { AudioLanguages = null, AudioPrimaryLanguage = "ru", AudioSelection = null, AudioSourceIdentity = null, PrimaryAudioTrack = null } }).ToArray() };
            File.WriteAllText(Path.Combine(state,"queue.json"), JsonSerializer.Serialize(orphan));
            Test(protectedStore.Load() == null, "orphan_language_field_does_not_drop_individual_profile");
            File.WriteAllText(Path.Combine(state,"queue.json"), bytes);
        } finally { vm.ReleaseResources(); UiText.Current.SetLanguage("ru"); }
    }
    private static int DominantTone(byte[] bytes)
    {
        double Energy(int frequency) { double real = 0, imaginary = 0; for (var i = 0; i < bytes.Length / 2; i++) {
            var sample = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2, 2));
            var angle = 2 * Math.PI * frequency * i / 8000; real += sample * Math.Cos(angle); imaginary += sample * Math.Sin(angle);
        } return real * real + imaginary * imaginary; }
        return new[] { 330, 660, 990 }.MaxBy(Energy);
    }
    private static void Drain() { for(var i=0;i<5;i++){Dispatcher.UIThread.RunJobs();Thread.Sleep(15);} }
}
