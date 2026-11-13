using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class AudioPruneUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        var folder = Path.Combine(root, "prune-ui"); Directory.CreateDirectory(folder); var source = Path.Combine(folder, "two.mkv");
        var engine = new MediaEngine(tools);
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=2", "-f", "lavfi", "-i", "sine=d=2", "-f", "lavfi", "-i", "sine=frequency=880:d=2", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-threads", "2", "-c:a", "pcm_s16le", source]));
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        var window = new MainWindow { DataContext = vm, Width = 760, Height = 520 }; window.Show();
        AudioPruneWindow? dialog = null;
        try {
            pump(vm.ImportAsync([source])); var item = vm.SelectedFile!; vm.ActiveEditor!.Quality = 28; var draft = vm.ActiveEditor;
            using var editor = vm.CreateAudioPruneEditor(item); dialog = new AudioPruneWindow { DataContext = editor }; dialog.Show();
            pump(editor.LoadCommand.ExecuteAsync(null));
            check(editor.Tracks.Count == 2 && !editor.CanSave && vm.HasInspectorChanges && item.Profile == null, "prune_load_keeps_conversion_draft_and_requires_explicit_selection");
            pump(editor.AnalyzeCommand.ExecuteAsync(null));
            check(!editor.CanSave && editor.Message.Contains("удаления нет"), "prune_no_change_does_not_enable_save");
            editor.Tracks[0].IsSelected = false; editor.PrimaryTrack = editor.Tracks[1]; pump(editor.AnalyzeCommand.ExecuteAsync(null));
            check(editor.CanSave && editor.Summary.Contains("№2") && ReferenceEquals(draft, vm.ActiveEditor), "prune_confirmed_selection_changes_no_profile");
            foreach (var theme in new[] { "Тёмная", "Светлая" }) foreach (var size in new[] { (760, 680), (620, 480) }) {
                vm.ThemeChoice = theme; dialog.Width = size.Item1; dialog.Height = size.Item2; Dispatcher.UIThread.RunJobs();
                var button = dialog.FindControl<Button>("SaveAudioPruneButton")!;
                check(button.IsEffectivelyVisible && button.TranslatePoint(new Point(0, button.Bounds.Height), dialog)?.Y <= dialog.Bounds.Height && !dialog.FindControl<TextBlock>("PruneSummaryLabel")!.GetVisualAncestors().OfType<ScrollViewer>().Any(), "prune_sticky_confirmation_" + theme + "_" + size.Item1);
                using var frame = dialog.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, $"prune-{(theme == "Тёмная" ? "dark" : "light")}-{size.Item1}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            var oldResult = item.ResultPath; pump(editor.SaveCommand.ExecuteAsync(null));
            check(editor.HasResult && editor.Summary.Contains("Результат сохранён") && editor.Result!.ResultBytes < editor.Result.SourceBytes && item.ResultPath == oldResult && item.Profile == null && ReferenceEquals(vm.ActiveEditor, draft) && draft.IsDirty, "prune_save_preserves_conversion_result_and_dirty_draft");
            vm.RefreshHistoryCommand.Execute(null); check(vm.History.Any(row => row.Output == editor.Result!.Path && row.Status.Contains("аудиодорожек")), "prune_result_saved_in_history");
            editor.NoAudio = true; check(!editor.CanSave && !editor.CanSelectTracks, "prune_selection_edit_invalidates_plan_and_mute_disables_track_choice");
            pump(editor.AnalyzeCommand.ExecuteAsync(null)); check(editor.CanSave && editor.Summary.Contains("без аудио"), "prune_explicit_no_audio_can_be_confirmed");
            var stamp = File.GetLastWriteTimeUtc(source); File.SetLastWriteTimeUtc(source, stamp.AddSeconds(2)); pump(editor.AnalyzeCommand.ExecuteAsync(null));
            check(!editor.CanSave && editor.Message.Contains("актуальный список"), "prune_editor_does_not_apply_stale_loaded_indices"); File.SetLastWriteTimeUtc(source, stamp);
        } finally { dialog?.Close(); vm.CancelInspectorCommand.Execute(null); window.Close(); vm.ReleaseResources(); }
    }
}
