using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class ProductivityUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "productivity"); Directory.CreateDirectory(folder);
        var state = Path.Combine(folder, "state");
        var vm = new MainViewModel(tools, state) { OutputFolder = Path.Combine(folder, "exports"), TrimEnd = "0.5" };
        var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; window.Show();
        var engine = new MediaEngine(tools);
        void Capture(string name, Window target) { Dispatcher.UIThread.RunJobs(); using var image = target.CaptureRenderedFrame()!; image.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }
        try {
            pump(vm.ImportAsync([source])); var first = vm.SelectedFile!; var draft = vm.ActiveEditor!;
            var actionsButton = window.FindControl<Button>("QueueActionsButton")!;
            var menu = (MenuFlyout)actionsButton.Flyout!; menu.ShowAt(actionsButton); Dispatcher.UIThread.RunJobs();
            var actions = menu.Items.OfType<MenuItem>().ToArray();
            check(actions.Length >= 7 && actions.All(item => item.Command != null), "queue_menu_resolves_real_commands"); menu.Hide();
            draft.Mode = 1; draft.Target = "2"; draft.Start = "0.1"; draft.End = "0.5";
            vm.PresetName = "До 2 МБ"; vm.SaveNewPresetCommand.Execute(null);
            var saved = vm.SavedPresets.Single();
            check(draft.IsDirty && first.Profile == null && saved.Settings.TargetMegabytes == 2, "presets_save_draft_does_not_apply_profile");
            vm.PresetName = "ДО 2 МБ"; vm.SaveNewPresetCommand.Execute(null);
            check(vm.SavedPresets.Count == 1 && vm.PresetMessage.Contains("повторяющийся"), "presets_duplicate_save_keeps_library");
            vm.PresetName = "Размер 2 МБ"; vm.RenamePresetCommand.Execute(null);
            check(vm.SelectedPreset is { Name: "Размер 2 МБ" } && vm.SelectedPreset.Id == saved.Id, "presets_rename_preserves_identity");
            vm.SelectedPreset = vm.SavedPresets[0]; vm.LoadPresetCommand.Execute(null);
            check(ReferenceEquals(draft, vm.ActiveEditor) && draft.Start == "0.1" && vm.PresetMessage.Contains("Сначала"), "presets_loading_cannot_replace_dirty_draft");
            vm.CancelInspectorCommand.Execute(null); var range = vm.ActiveEditor!.End; vm.LoadPresetCommand.Execute(null);
            check(vm.ActiveEditor!.IsDirty && vm.ActiveEditor.Target == "2" && vm.ActiveEditor.End == range && first.Profile == null, "presets_load_is_draft_and_preserves_current_trim");
            vm.ActiveEditor.ApplyCommand.Execute(null);
            check(first.Profile is { TargetMegabytes: 2, Start: 0, End: 0.5 }, "presets_explicit_apply_commits_current_file_only");
            vm.InspectDefaultsCommand.Execute(null); vm.LoadPresetCommand.Execute(null); vm.ActiveEditor!.ApplyCommand.Execute(null);
            check(vm.SelectedMode == 1 && vm.TargetSize == "2" && first.Profile != null, "presets_apply_defaults_preserves_file_profile");
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme;
                var manager = new PresetsWindow { DataContext = vm, Width = 620, Height = 480 }; manager.Show();
                Capture("library-" + (theme == "Тёмная" ? "dark" : "light"), manager);
                check(manager.FindControl<ListBox>("PresetLibraryList")!.ItemCount == 1 && manager.FindControl<TextBox>("PresetNameInput") != null, "presets_library_native_controls_" + theme);
                manager.Width = 760; manager.Height = 680; Capture("library-wide-" + (theme == "Тёмная" ? "dark" : "light"), manager);
                manager.Close();
            }
            using (var restart = new PresetLifetime(new MainViewModel(tools, state)))
                check(restart.Model.SavedPresets.Single().Name == "Размер 2 МБ", "presets_restart_restores_library");
            vm.RequestDeletePresetCommand.Execute(null); vm.CancelDeletePresetCommand.Execute(null);
            check(vm.SavedPresets.Count == 1 && !vm.IsPresetDeletePending, "presets_delete_requires_explicit_confirmation");
            vm.RequestDeletePresetCommand.Execute(null); vm.ConfirmDeletePresetCommand.Execute(null);
            check(vm.SavedPresets.Count == 0 && first.Profile != null, "presets_delete_keeps_file_profiles");
            var shortPath = Path.Combine(folder, "short.mkv"); var silentPath = Path.Combine(folder, "silent.mkv");
            pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-t", "2", "-c", "copy", shortPath]));
            pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-t", "2", "-an", "-c:v", "copy", silentPath]));
            pump(vm.ImportAsync([shortPath, silentPath])); vm.SelectedFile = first; vm.InspectFileCommand.Execute(null);
            first.IsMarked = true; vm.Files[1].IsMarked = true; vm.IsMarkingQueue = true;
            vm.CommitOptions(vm.Files[1], new(vm.OutputFolder, Start: 0.2, End: 0.7)); vm.SelectedFile = first;
            vm.ApplyOptionsToMarkedCommand.Execute(null);
            check(vm.MarkedCount == 2 && vm.Files[1].Profile is { TargetMegabytes: 2, Start: 0.2, End: 0.7 } && vm.Files[2].Profile == null, "queue_batch_copies_only_marked_and_preserves_individual_trim");
            var before = vm.Files[1].Profile; vm.Files[2].IsMarked = true; vm.CommitOptions(first, new(vm.OutputFolder, Format: 7, End: 0.5));
            vm.ApplyOptionsToMarkedCommand.Execute(null);
            check(ReferenceEquals(before, vm.Files[1].Profile) && vm.Files[2].Profile == null && vm.Status.Contains("не применены"), "queue_batch_validates_all_before_any_mutation");
            vm.ActiveEditor!.Quality = 28; vm.MoveFileDownCommand.Execute(null); vm.RemoveCompletedCommand.Execute(null);
            check(vm.Files[0] == first && vm.Files.Count == 3 && vm.HasInspectorChanges, "queue_actions_do_not_discard_dirty_editor"); vm.CancelInspectorCommand.Execute(null);
            vm.CommitOptions(first, new(vm.OutputFolder, End: 0.5)); pump(vm.LoadQueueThumbnailAsync(first)); var thumbnail = first.QueueThumbnail;
            vm.MoveFileDownCommand.Execute(null);
            check(vm.Files[1] == first && vm.SelectedFile == first && ReferenceEquals(first.QueueThumbnail, thumbnail), "queue_move_preserves_selection_and_thumbnail");
            var persisted = new QueueStore(Path.Combine(state, "queue.json")).Load()!;
            check(persisted.Files[1].SourcePath == first.Media.Path, "queue_changed_order_persists");
            vm.Files[2].IsMarked = false; vm.ToggleAllMarkedCommand.Execute(null);
            check(vm.Files.All(item => item.IsMarked), "queue_toggle_all_completes_partial_selection");
            vm.ToggleAllMarkedCommand.Execute(null);
            check(vm.Files.All(item => !item.IsMarked), "queue_toggle_all_can_clear_marks");
            foreach (var item in vm.Files) vm.CommitOptions(item, new(vm.OutputFolder, End: 0.5));
            vm.SelectedFile = first; var starts = new List<QueueItem>();
            foreach (var item in vm.Files) item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(QueueItem.Status) && item.IsEncoding) starts.Add(item); };
            var order = vm.Files.ToArray(); pump(vm.ConvertCommand.ExecuteAsync(null));
            check(starts.SequenceEqual(order) && vm.Files.All(item => item.Status == "Готово"), "queue_export_obeys_visible_order_with_one_worker");
            var result = first.ResultPath!; var resultBytes = File.ReadAllBytes(result);
            var missing = new QueueItem(first.Media with { Path = Path.Combine(folder, "recovered.mkv") }); vm.Files.Add(missing); vm.SelectedFile = missing;
            pump(vm.ConvertCommand.ExecuteAsync(null)); check(missing.IsError && vm.CanRetryFailed, "queue_real_failure_enables_retry");
            File.Copy(source, missing.Media.Path, false); starts.Clear(); pump(vm.RetryFailedCommand.ExecuteAsync(null));
            check(missing.Status == "Готово" && starts.Count == 0 && resultBytes.SequenceEqual(File.ReadAllBytes(result)), "queue_retry_only_failed_preserves_completed_outputs");
            vm.SelectedFile = first; vm.CommitOptions(first, first.Profile! with { Quality = 28 });
            vm.RemoveCompletedCommand.Execute(null);
            check(vm.Files.Count == 1 && vm.Files[0] == first && File.Exists(result) && vm.SelectedFile == first, "queue_remove_completed_keeps_stale_jobs_and_files_on_disk");
            window.Width = 760; window.Height = 520; vm.IsMarkingQueue = true; first.IsMarked = true; Capture("queue-dark-760x520", window);
            check(window.GetVisualDescendants().OfType<CheckBox>().Any(box => box.Classes.Contains("queueMark") && box.IsEffectivelyVisible) && window.FindControl<Button>("QueueActionsButton")!.IsEffectivelyVisible,
                "queue_batch_controls_reachable_at_minimum_size");
            vm.WorkspaceSection = 1; Capture("inspector-760x520", window);
            check(window.FindControl<Button>("PresetsButton")!.IsEffectivelyVisible, "presets_entry_reachable_at_minimum_size");
        }
        finally { vm.CancelInspectorCommand.Execute(null); window.Close(); vm.ReleaseResources(); }
    }
    private sealed class PresetLifetime(MainViewModel model) : IDisposable
    {
        public MainViewModel Model { get; } = model;
        public void Dispose() => Model.ReleaseResources();
    }
}
