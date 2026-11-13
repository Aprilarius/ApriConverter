using Apriconverter.Core;
using Apriconverter.Desktop;

internal static class FinalAuditUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "final-audit-ui"); Directory.CreateDirectory(folder);
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        try {
            pump(vm.ImportAsync([source])); var item = vm.Files[0];
            using var cut = vm.CreateLosslessCutEditor(item); cut.Start = "0"; cut.End = "2";
            var pending = cut.AnalyzeCommand.ExecuteAsync(null); cut.End = "3"; pump(pending);
            check(!cut.CanExport, "final_audit_cut_does_not_confirm_range_changed_during_analysis");
            pump(cut.AnalyzeCommand.ExecuteAsync(null)); var notified = false;
            cut.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(LosslessCutEditor.OutputFolder)) notified = true; };
            vm.OutputFolder = Path.Combine(folder, "other-exports");
            check(!cut.CanExport && notified, "final_audit_cut_folder_change_requires_confirmation");
            cut.Dispose(); check(!cut.CanAnalyze && !cut.CanExport, "final_audit_disposed_cut_editor_cannot_run");
            item.Profile = new(vm.OutputFolder, Quality: 28); item.RefreshProfile();
            var previous = item.Profile;
            using var draft = vm.CreateEditor(item); draft.Quality = 10; draft.Dispose(); draft.ApplyCommand.Execute(null);
            check(item.Profile == previous, "final_audit_disposed_options_editor_cannot_apply");
            item.Profile = new(vm.OutputFolder, Quality: 28); item.RefreshProfile(); previous = item.Profile;
            using var reset = vm.CreateEditor(item); reset.Dispose(); reset.ResetCommand.Execute(null);
            check(item.Profile == previous, "final_audit_disposed_options_editor_cannot_reset_profile");
            item.Profile = new(vm.OutputFolder, Start: 1, End: 3); item.RefreshProfile();
            vm.SwitchToMkvRemuxCommand.Execute(null);
            var remux = vm.GetFileOptions(item);
            check(remux.StreamCopy && remux.Start == 0 && remux.End == null, "final_audit_quick_remux_does_not_retain_unsupported_trim");
            var twoAudio = Path.Combine(folder, "two-audio.mkv"); var engine = new MediaEngine(tools);
            pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-map", "0:V:0", "-map", "0:a:0", "-map", "0:a:0", "-t", "4", "-c", "copy", twoAudio]));
            pump(vm.ImportAsync([twoAudio])); var audioItem = vm.Files.Single(row => row.Media.Path == twoAudio);
            var singleAudio = new EncodeOptions(vm.OutputFolder, Format: 7, AudioTrack: 0, AudioSelection: "1");
            using var audioDraft = new FileOptionsEditor(vm, audioItem, singleAudio);
            check(EncodeRules.SelectedAudioIndices(audioItem.Media, audioDraft.BuildOptions()).SequenceEqual(new[] { 1 }), "final_audit_audio_selection_survives_single_audio_draft");
            using var presetDraft = vm.CreateEditor(audioItem); presetDraft.LoadPreset(PresetSettings.From(singleAudio));
            check(EncodeRules.SelectedAudioIndices(audioItem.Media, presetDraft.BuildOptions()).SequenceEqual(new[] { 1 }), "final_audit_audio_selection_survives_single_audio_preset");
        } finally { vm.ReleaseResources(); }
        var protectedState = Path.Combine(folder, "protected-state"); Directory.CreateDirectory(protectedState);
        var queue = Path.Combine(protectedState, "queue.json"); var unknown = "{\"Schema\":99,\"FuturePayload\":\"KEEP\"}";
        File.WriteAllText(queue, unknown);
        var restored = new MainViewModel(tools, protectedState); restored.ReleaseResources();
        check(File.ReadAllText(queue) == unknown, "final_audit_shutdown_preserves_unknown_queue_snapshot");
    }
}
