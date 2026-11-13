using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal static class BatchAudioUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        void Test(bool ok, string name) => check(ok, "batch_audio_" + name);
        PruneAudioTrack Track(int index, string tag, bool primary = false) => new(index, "Original title", primary, null, 2) { Language = tag, Codec = "aac", Title = "Готово · Тёмная" };
        var tracks = new[] { Track(0, " ENG "), Track(1, "rus", true), Track(2, "deu"), Track(3, "ru") };
        foreach (var pair in new[] { ("ru", "rus"), ("en", "eng"), ("az", "aze"), ("it", "ita"), ("de", "deu"), ("de", "ger") })
            Test(AudioLanguageResolver.Normalize(pair.Item1) == AudioLanguageResolver.Normalize(pair.Item2.ToUpperInvariant()), "alias_" + pair.Item2);
        var selected = AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Languages, ["ru", "en"]));
        Test(selected.IsValid && selected.Selected.SequenceEqual([0, 1, 3]) && selected.Primary == 1, "all_matches_source_order_and_original_default");
        Test(AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Languages, ["ru"], "ru")).Issue == AudioRuleIssue.AmbiguousPrimary, "multiple_preferred_dubs_require_choice");
        Test(AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Languages, ["it"])).Issue == AudioRuleIssue.MissingLanguage, "missing_language_blocks");
        Test(AudioLanguageResolver.Resolve([Track(0, "und")], new(AudioRuleMode.Languages, ["ru"])).Issue == AudioRuleIssue.UnknownLanguage, "unknown_language_not_guessed_from_title");
        Test(AudioLanguageResolver.Resolve([Track(0, "")], new(AudioRuleMode.Languages, ["ru"])).Issue == AudioRuleIssue.UnknownLanguage, "empty_tag_blocks");
        Test(AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Explicit, Indices: [3], PrimaryIndex: 3)).Primary == 3, "manual_relative_index");
        Test(AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Explicit, Indices: [99])).Issue == AudioRuleIssue.MissingTrack, "missing_number_blocks");
        Test(AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Explicit, Indices: [])).Issue == AudioRuleIssue.EmptySelection, "empty_selection_not_mute");
        Test(AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Silent)).Selected.Count == 0, "explicit_mute");
        Test(!AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Silent, Indices: [0])).IsValid, "mute_rejects_hidden_selection");
        Test(!AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Languages, ["ru", "rus"])).IsValid, "duplicate_normalized_language_rejected");
        Test(!AudioLanguageResolver.Resolve(tracks, new(AudioRuleMode.Languages, ["ru"], "en")).IsValid, "primary_must_be_retained_language");
        Test(!AudioLanguageResolver.Resolve(tracks, new((AudioRuleMode)99)).IsValid, "invalid_mode_rejected");
        Test(!AudioLanguageResolver.Resolve([Track(0, "ru"), Track(0, "en")], new(AudioRuleMode.All)).IsValid, "duplicate_metadata_indices_rejected");

        Test(!AudioLanguageResolver.Resolve([Track(9, "ru")], new(AudioRuleMode.All)).IsValid, "metadata_uses_relative_audio_indices");
        var folder = Path.Combine(root, "batch-audio"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools); var first = Path.Combine(folder, "languages-a.mkv"); var second = Path.Combine(folder, "languages-b.mkv"); var unknown = Path.Combine(folder, "languages-unknown.mkv");
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=10:duration=3", "-f", "lavfi", "-i", "sine=frequency=330:duration=3", "-f", "lavfi", "-i", "sine=frequency=660:duration=3", "-f", "lavfi", "-i", "sine=frequency=990:duration=3", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:a", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-metadata:s:a:0", "language=rus", "-metadata:s:a:1", "language=eng", "-metadata:s:a:2", "language=deu", "-disposition:a:0", "default", "-disposition:a:1", "0", "-disposition:a:2", "0", first]));
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", first, "-map", "0", "-c", "copy", "-metadata:s:a:0", "language=eng", "-metadata:s:a:1", "language=rus", "-metadata:s:a:2", "language=ita", second]));
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-n", "-i", first, "-map", "0", "-c", "copy", "-metadata:s:a:2", "language=und", unknown]));
        var originalHashes = new[] { first, second, unknown }.ToDictionary(x => x, Hash);
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        try {
            pump(vm.ImportAsync([first, second, unknown])); foreach (var item in vm.Files) item.IsMarked = true;
            var originalProfile = new EncodeOptions(vm.OutputFolder, AudioTrack: 2); vm.Files[0].Profile = originalProfile; vm.Files[0].RefreshProfile();
            using var editor = vm.CreateBatchAudioEditor(); editor.PrimaryLanguage = "ru";
            pump(editor.AnalyzeCommand.ExecuteAsync(null)); Test(!editor.CanSave, "analysis_requires_fresh_metadata");
            File.Move(first, first + ".hold");
            try {
                pump(editor.LoadCommand.ExecuteAsync(null));
                Test(editor.Rows.Single(x => x.Item.Media.Path == first).State.Length > 0, "later_success_does_not_erase_earlier_load_error");
            } finally { File.Move(first + ".hold", first); }
            pump(editor.LoadCommand.ExecuteAsync(null)); pump(editor.AnalyzeCommand.ExecuteAsync(null));
            Test(!editor.CanSave && editor.Rows.All(x => x.ResultPath.Length == 0), "one_problem_blocks_entire_group_without_output");
            var bad = editor.Rows.Single(x => x.Item.Media.Path == unknown); bad.KeepAll = true;
            pump(editor.AnalyzeCommand.ExecuteAsync(null)); Test(editor.CanSave, "explicit_keep_all_resolves_unknown_file_without_copy");
            Test(editor.Rows.Single(x => x.Item.Media.Path == first).Summary.Contains("основная №1") && editor.Rows.Single(x => x.Item.Media.Path == second).Summary.Contains("основная №2"), "preview_resolves_different_primary_indices");
            var manual = editor.Rows.Single(x => x.Item.Media.Path == first); manual.UseManual = true;
            Test(manual.Tracks.Where(x => x.IsSelected).Select(x => x.Index).SequenceEqual([0, 1]) && manual.ManualPrimary?.Index == 0 && !editor.CanSave, "manual_edit_starts_from_preview_and_invalidates_group");
            manual.UseManual = false;
            editor.Languages = "it"; Test(!editor.CanSave, "rule_edit_invalidates_all_plans"); editor.Languages = "ru,en";
            pump(editor.AnalyzeCommand.ExecuteAsync(null));
            var window = new BatchAudioWindow { DataContext = editor, Width = 760, Height = 520 }; window.Show(); Drain();
            try {
                foreach (var language in UiText.Languages) {
                    UiText.Current.SetLanguage(language.Code);
                    foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light }) {
                        Application.Current!.RequestedThemeVariant = theme; Drain();
                        var button = window.FindControl<Button>("SaveBatchAudioButton")!; var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window);
                        Test(bottom is { } p && p.X <= 761 && p.Y <= 521 && button.IsEffectivelyVisible, "save_fits_" + language.Code + "_" + theme);
                        if (language.Code != "ru") Test(!window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.IsEffectivelyVisible && Regex.IsMatch(text.Text ?? "", "[А-Яа-яЁё]")), "visible_text_localized_" + language.Code + "_" + theme);
                        using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, $"batch-{language.Code}-{theme}-760x520.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    }
                }
            } finally { window.Close(); UiText.Current.SetLanguage("ru"); }
            pump(editor.SaveCommand.ExecuteAsync(null));
            Test(editor.Rows.Count(x => x.Completed) == 2 && bad.ResultPath.Length == 0 && !editor.CanSave, "only_changed_files_written_once");
            Test(vm.Files[0].Profile == originalProfile && vm.Files.All(x => x.ResultPath == null), "conversion_profiles_and_outputs_not_replaced");
            foreach (var row in editor.Rows.Where(x => x.Completed)) {
                IReadOnlyList<PruneAudioTrack>? outputTracks = null; pump(Task.Run(async () => outputTracks = await new AudioPruneService(tools).ReadTracksAsync(row.ResultPath)));
                Test(outputTracks!.Count == 2 && outputTracks.Select(x => AudioLanguageResolver.Normalize(x.Language)).Order().SequenceEqual(new[] { "en", "ru" }), "output_languages_" + row.Name);
                foreach (var (track, outputIndex) in outputTracks.Select((track, index) => (track, index))) {
                    var sourceIndex = outputIndex; // Both fixtures retain original audio indices 0 and 1.
                    string? sourceHash = null, outputHash = null;
                    pump(Task.Run(async () => {
                        sourceHash = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-i", row.Item.Media.Path, "-map", "0:a:" + sourceIndex, "-c", "copy", "-f", "hash", "-hash", "sha256", "-"]);
                        outputHash = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-i", row.ResultPath, "-map", "0:a:" + outputIndex, "-c", "copy", "-f", "hash", "-hash", "sha256", "-"]);
                    })); Test(sourceHash == outputHash, "actual_audio_payload_unchanged_" + row.Name + "_" + outputIndex);
                }
                Test(AudioLanguageResolver.Normalize(outputTracks.Single(x => x.IsDefault).Language) == "ru", "output_primary_" + row.Name);
                string? before = null, after = null;
                pump(Task.Run(async () => {
                    before = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-i", row.Item.Media.Path, "-map", "0:v:0", "-c", "copy", "-f", "hash", "-hash", "sha256", "-"]);
                    after = await engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-i", row.ResultPath, "-map", "0:v:0", "-c", "copy", "-f", "hash", "-hash", "sha256", "-"]);
                })); Test(before == after, "actual_video_payload_unchanged_" + row.Name);
            }
            var outputs = Directory.GetFiles(vm.OutputFolder, "*_audio*.mkv"); pump(editor.AnalyzeCommand.ExecuteAsync(null)); pump(editor.SaveCommand.ExecuteAsync(null));
            Test(Directory.GetFiles(vm.OutputFolder, "*_audio*.mkv").Length == outputs.Length, "completed_files_not_repeated");
            using (var cancelled = vm.CreateBatchAudioEditor()) {
                pump(cancelled.LoadCommand.ExecuteAsync(null)); cancelled.Rows.Single(x => x.Item.Media.Path == unknown).Excluded = true;
                pump(cancelled.AnalyzeCommand.ExecuteAsync(null));
                cancelled.Rows.First(x => x.Item.Media.Path == first).PropertyChanged += (_, e) => { if (e.PropertyName == nameof(BatchAudioRow.Completed)) cancelled.CancelCommand.Execute(null); };
                pump(cancelled.SaveCommand.ExecuteAsync(null)); Test(cancelled.Rows.Count(x => x.Completed) == 1 && vm.IsIdle, "cancel_between_files_preserves_completed_and_releases_owner");
                Test(!Directory.GetDirectories(vm.OutputFolder, ".apri-job-*").Any(), "cancel_cleans_owned_staging");
            }
            using (var changed = vm.CreateBatchAudioEditor()) {
                pump(changed.LoadCommand.ExecuteAsync(null)); changed.Rows.Single(x => x.Item.Media.Path == unknown).Excluded = true; pump(changed.AnalyzeCommand.ExecuteAsync(null));
                var count = Directory.GetFiles(vm.OutputFolder).Length; var stamp = File.GetLastWriteTimeUtc(second); File.SetLastWriteTimeUtc(second, stamp.AddSeconds(2));
                try { pump(changed.SaveCommand.ExecuteAsync(null)); Test(!changed.Rows.Any(x => x.Completed) && Directory.GetFiles(vm.OutputFolder).Length == count, "changed_source_blocks_group_before_first_output"); }
                finally { File.SetLastWriteTimeUtc(second, stamp); }
            }
            Test(originalHashes.All(x => Hash(x.Key) == x.Value), "all_sources_unchanged");
        } finally { vm.ReleaseResources(); UiText.Current.SetLanguage("ru"); }
        string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    }
    private static void Drain() { for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(15); } }
}
