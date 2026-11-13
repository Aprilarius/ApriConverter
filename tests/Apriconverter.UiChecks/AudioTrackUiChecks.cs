using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class AudioTrackUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        var folder = Path.Combine(root, "audio-ui"); Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "Два языка.mkv"); var second = Path.Combine(folder, "Другой файл.mkv");
        var engine = new MediaEngine(tools);
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=2",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=2", "-f", "lavfi", "-i", "sine=frequency=880:duration=2",
            "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "pcm_s16le",
            "-metadata:s:a:0", "language=rus", "-metadata:s:a:0", "title=Оригинал", "-metadata:s:a:1", "language=eng", "-metadata:s:a:1", "title=English", source]));
        File.Copy(source, second, false);
        var state = Path.Combine(folder, "state");
        var vm = new MainViewModel(tools, state) { OutputFolder = Path.Combine(folder, "exports") };
        pump(vm.ImportAsync([source, second])); var item = vm.Files[0];
        using var editor = vm.CreateEditor(item);
        var view = new FileOptionsView { DataContext = editor };
        var window = new Window { Content = view, Width = 420, Height = 640 }; window.Show();
        var previousTheme = Application.Current!.RequestedThemeVariant;
        try {
            view.FindControl<Expander>("FileAdvanced")!.IsExpanded = true; Dispatcher.UIThread.RunJobs();
            var combo = view.FindControl<ComboBox>("FileAudioTrackBox")!;
            var mute = view.FindControl<CheckBox>("FileMuteAudioBox")!;
            check(combo.ItemCount == 3 && editor.AudioChoices[2].Label.Contains("eng") && editor.AudioChoices[2].Label.Contains("English"), "audio_editor_lists_number_language_title_and_codec");
            combo.SelectedItem = editor.AudioChoices.Single(choice => choice.Index == 1); Dispatcher.UIThread.RunJobs();
            check(editor.AudioChoice?.Index == 1 && item.Profile == null && vm.AudioTrack == null, "audio_combo_edits_draft_without_mutating_profiles");
            pump(editor.SampleCommand.ExecuteAsync(null));
            var sampleTask = engine.ProbeAsync(item.SamplePath!); pump(sampleTask);
            check(item.Profile == null && sampleTask.Result.AudioTracks == 1, "audio_sample_uses_draft_selection_without_applying_it");
            pump(vm.ClosePreviewAsync());
            mute.IsChecked = true; Dispatcher.UIThread.RunJobs();
            check(editor.MuteAudio && !combo.IsEnabled && item.Profile == null, "video_mute_disables_track_picker_without_applying_draft");
            foreach (var theme in new[] { "Светлая", "Тёмная" }) {
                vm.ThemeChoice = theme;
                ((ScrollViewer)view.Content!).Offset = new Vector(0, 260); Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame()!;
                frame.Save(Path.Combine(folder, theme == "Светлая" ? "audio-options-light.png" : "audio-options-dark.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            editor.ApplyCommand.Execute(null);
            check(item.Profile is { AudioTrack: 1, MuteAudio: true } && vm.Files[1].Profile == null && !vm.MuteAudio, "audio_apply_changes_only_selected_file");
            pump(vm.ConvertCommand.ExecuteAsync(null));
            var mutedOutput = engine.ProbeAsync(item.ResultPath!); pump(mutedOutput);
            var defaultOutput = engine.ProbeAsync(vm.Files[1].ResultPath!); pump(defaultOutput);
            check(mutedOutput.Result.AudioTracks == 0 && defaultOutput.Result.AudioTracks == 2, "queue_exports_own_mute_and_default_all_tracks_independently");
            var saved = new QueueStore(Path.Combine(state, "queue.json")).Load()!;
            check(saved.Files[0].Profile is { AudioTrack: 1, MuteAudio: true } && saved.Files[0].ResultOptions is { MuteAudio: true } && !saved.Defaults.MuteAudio, "audio_profile_and_result_persist_without_changing_defaults");
            using (var budget = vm.CreateEditor(new QueueItem(item.Media with { Duration = 3600 }))) {
                budget.Mode = 1; var all = budget.Minimum;
                budget.AudioChoice = budget.AudioChoices.Single(choice => choice.Index == 1); var one = budget.Minimum;
                budget.MuteAudio = true; var none = budget.Minimum;
                budget.Target = "invalid";
                check(all > one && one > none && budget.Minimum == none, "audio_editor_minimum_tracks_selected_audio_independent_of_target_text");
            }
            using (var common = vm.CreateEditor(null)) {
                common.AudioChoice = common.AudioChoices.Single(choice => choice.Index == 0); common.MuteAudio = true;
                common.ApplyCommand.Execute(null);
                check(vm.AudioTrack == 0 && vm.MuteAudio && item.Profile is { AudioTrack: 1, MuteAudio: true } && vm.GetFileOptions(vm.Files[1]) is { AudioTrack: 0, MuteAudio: true }, "common_audio_defaults_preserve_existing_file_override");
            }
            var previous = item.Profile;
            using (var invalid = vm.CreateEditor(item)) {
                invalid.MuteAudio = false; invalid.AudioChoice = new(99, "Недоступная дорожка"); invalid.ApplyCommand.Execute(null);
                check(invalid.HasError && item.Profile == previous, "invalid_audio_draft_does_not_replace_saved_profile");
            }
            item.Profile = previous! with { AudioTrack = 99, MuteAudio = false }; item.RefreshProfile();
            check(!vm.FlowCanStart && vm.FlowValidationError.Contains("аудиодорожки"), "missing_audio_track_blocks_queue_preflight");
            item.Profile = previous; item.RefreshProfile();
            using (var modes = vm.CreateEditor(item)) {
                modes.Format = 1; Dispatcher.UIThread.RunJobs();
                check(!modes.CanChooseAudio && !modes.IsTranscoding && modes.BuildOptions().StreamCopy, "remux_hides_transcoding_audio_controls_and_preserves_preferences");
                modes.Format = 9;
                check(modes.CanChooseAudio && modes.BuildOptions() is { AudioTrack: 1, MuteAudio: true, Format: 9 }, "audio_export_retains_track_selection_while_ignoring_video_mute");
            }
            vm.ReleaseResources();
            var restored = new MainViewModel(tools, state);
            try {
                pump(restored.InitializeAsync([]));
                using var restoredEditor = restored.CreateEditor(restored.Files[0]);
                check(restored.AudioTrack == 0 && restored.MuteAudio && restoredEditor.AudioChoice?.Index == 1 && restoredEditor.MuteAudio
                    && restoredEditor.AudioChoices[2].Label.Contains("English"), "audio_defaults_profiles_and_metadata_restore_after_restart");
            } finally { restored.ReleaseResources(); }
        }
        finally { window.Close(); vm.ReleaseResources(); Application.Current!.RequestedThemeVariant = previousTheme; }
    }
}
