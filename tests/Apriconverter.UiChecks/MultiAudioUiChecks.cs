using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class MultiAudioUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        var folder = Path.Combine(root, "multi-audio-ui"); Directory.CreateDirectory(folder); var source = Path.Combine(folder, "three.mkv");
        var engine = new MediaEngine(tools);
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=2", "-f", "lavfi", "-i", "sine=frequency=440:d=2", "-f", "lavfi", "-i", "sine=frequency=880:d=2", "-f", "lavfi", "-i", "sine=frequency=1320:d=2", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:a", "-c:v", "libx264", "-preset", "ultrafast", "-threads", "2", "-c:a", "aac", "-metadata:s:a:0", "language=rus", "-metadata:s:a:1", "language=eng", "-metadata:s:a:2", "language=aze", source]));
        var state = Path.Combine(folder, "state"); var vm = new MainViewModel(tools, state) { OutputFolder = Path.Combine(folder, "exports") };
        pump(vm.ImportAsync([source])); var item = vm.Files[0]; using var editor = vm.CreateEditor(item);
        var view = new FileOptionsView { DataContext = editor }; var window = new Window { Content = view, Width = 620, Height = 700 }; window.Show();
        try {
            view.FindControl<Expander>("FileAdvanced")!.IsExpanded = true;
            editor.UseMultipleAudio = true; editor.AudioSelectionItems[0].IsSelected = true; editor.AudioSelectionItems[2].IsSelected = true;
            editor.AudioBitrateChoice = "96 кбит/с"; editor.AudioChannelsChoice = 2; Dispatcher.UIThread.RunJobs();
            var options = editor.BuildOptions();
            check(options is { AudioSelection: "0,2", AudioBitrateKbps: 96, AudioChannels: 2 } && editor.IsDirty && item.Profile == null && !editor.CanChooseSingleAudio, "multi_audio_checkboxes_edit_only_draft_in_source_order");
            check(view.FindControl<ComboBox>("AudioBitrateBox")?.SelectedItem as string == "96 кбит/с" && view.FindControl<ComboBox>("AudioChannelsBox")?.SelectedIndex == 2, "multi_audio_controls_bind_bitrate_and_channels");
            pump(editor.SampleCommand.ExecuteAsync(null)); var sample = engine.ProbeAsync(item.SamplePath!); pump(sample);
            check(sample.Result.AudioTracks == 2 && sample.Result.AudioStreams.All(track => track.Channels == 2) && item.Profile == null, "multi_audio_sample_uses_draft_without_applying_profile"); pump(vm.ClosePreviewAsync());
            editor.ApplyCommand.Execute(null); var profile = item.Profile;
            check(profile is { AudioSelection: "0,2", AudioBitrateKbps: 96, AudioChannels: 2 } && vm.AudioSelection == null, "multi_audio_apply_changes_file_only");
            editor.MuteAudio = true; Dispatcher.UIThread.RunJobs();
            check(!editor.CanChooseAudio && !view.FindControl<ComboBox>("AudioChannelsBox")!.IsEnabled && editor.BuildOptions().MuteAudio && item.Profile == profile, "multi_audio_mute_disables_controls_without_silently_applying");
            editor.MuteAudio = false;
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme; ((ScrollViewer)view.Content!).Offset = new Vector(0, 260); Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, theme == "Тёмная" ? "multi-dark.png" : "multi-light.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            using (var invalid = vm.CreateEditor(item)) {
                invalid.UseMultipleAudio = true; invalid.AudioNumbers = "1, 99"; invalid.ApplyCommand.Execute(null);
                check(invalid.HasError && item.Profile == profile, "multi_audio_missing_track_cannot_replace_saved_profile");
            }
            using (var preset = vm.CreateEditor(item)) {
                preset.LoadPreset(PresetSettings.From(profile! with { AudioBitrateKbps = 129 }));
                check(preset.AudioBitrateChoices.Contains("129 кбит/с") && preset.BuildOptions() is { AudioSelection: "0,2", AudioBitrateKbps: 129 }, "multi_audio_preset_retains_valid_nonstandard_bitrate");
                preset.Format = 9; check(!preset.CanSetAudioBitrate && preset.CanChooseSingleAudio && preset.BuildOptions() is { AudioSelection: null, AudioBitrateKbps: null }, "multi_audio_audio_export_uses_single_choice_and_lossless_bitrate_policy");
            }
            vm.CommitOptions(null, new(vm.OutputFolder, AudioSelection: "0,1", AudioBitrateKbps: 128, AudioChannels: 1));
            check(vm.AudioSelection == "0,1" && vm.AudioBitrateKbps == 128 && vm.AudioChannels == 1 && item.Profile == profile, "multi_audio_defaults_do_not_erase_file_override");
            vm.ReleaseResources(); var restored = new MainViewModel(tools, state);
            try {
                pump(restored.InitializeAsync([])); using var reloaded = restored.CreateEditor(restored.Files[0]);
                check(restored.AudioSelection == "0,1" && restored.AudioBitrateKbps == 128 && reloaded.BuildOptions() is { AudioSelection: "0,2", AudioBitrateKbps: 96, AudioChannels: 2 } && !reloaded.IsDirty, "multi_audio_defaults_and_profile_survive_restart");
            } finally { restored.ReleaseResources(); }
        } finally { window.Close(); vm.ReleaseResources(); }
    }
}
