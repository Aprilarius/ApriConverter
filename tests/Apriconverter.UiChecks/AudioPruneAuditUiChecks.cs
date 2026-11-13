using Apriconverter.Core;
using Apriconverter.Desktop;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.Styling;

internal static class AudioPruneAuditUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        var folder = Path.Combine(root, "prune-audit-ui"); Directory.CreateDirectory(folder); var source = Path.Combine(folder, "two.mkv"); var engine = new MediaEngine(tools);
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=2", "-f", "lavfi", "-i", "sine=d=2", "-f", "lavfi", "-i", "sine=frequency=880:d=2", "-map", "0:v", "-map", "1:a", "-map", "2:a", "-c:v", "libx264", "-threads", "2", "-c:a", "pcm_s16le", source]));
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        pump(vm.ImportAsync([source])); using var editor = vm.CreateAudioPruneEditor(vm.Files[0]);
        try {
            pump(editor.LoadCommand.ExecuteAsync(null));
            check(editor.Tracks.All(track => !Regex.IsMatch(track.Label, @"·\s*·")), "prune_audit_empty_titles_have_no_empty_label_segments");
            editor.NoAudio = true; pump(editor.AnalyzeCommand.ExecuteAsync(null)); pump(editor.SaveCommand.ExecuteAsync(null));
            editor.NoAudio = false; editor.Tracks[1].IsSelected = false; editor.PrimaryTrack = editor.Tracks[0]; pump(editor.AnalyzeCommand.ExecuteAsync(null));
            check(editor.CanSave && editor.SizeLabel.Contains("прогноз") && !editor.SizeLabel.Contains("фактически"), "prune_audit_new_plan_does_not_show_previous_actual_size");
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme;
                // This isolated editor has no MainWindow to apply the VM theme to Application.
                Avalonia.Application.Current!.RequestedThemeVariant = theme == "Тёмная" ? ThemeVariant.Dark : ThemeVariant.Light;
                var dialog = new AudioPruneWindow { DataContext = editor, Width = 620, Height = 480 };
                dialog.Show(); Dispatcher.UIThread.RunJobs();
                try {
                    using var frame = dialog.CaptureRenderedFrame()!;
                    frame.Save(Path.Combine(folder, theme == "Тёмная" ? "new-plan-dark.png" : "new-plan-light.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                } finally { dialog.Close(); }
            }
            var stale = editor.Tracks[1]; pump(editor.LoadCommand.ExecuteAsync(null)); editor.Tracks[1].IsSelected = false; editor.PrimaryTrack = editor.Tracks[0]; pump(editor.AnalyzeCommand.ExecuteAsync(null));
            stale.IsSelected = !stale.IsSelected;
            check(editor.CanSave, "prune_audit_replaced_track_handlers_cannot_invalidate_current_plan");
            var analysis = editor.AnalyzeCommand.ExecuteAsync(null); editor.NoAudio = true; pump(analysis);
            check(!editor.CanSave, "prune_audit_async_input_change_cannot_confirm_stale_selection");
            pump(editor.AnalyzeCommand.ExecuteAsync(null)); var folderNotified = false;
            editor.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(AudioPruneEditor.OutputFolder)) folderNotified = true; };
            vm.OutputFolder = Path.Combine(folder, "changed-output");
            check(!editor.CanSave && folderNotified, "prune_audit_output_folder_change_requires_new_confirmation");
            editor.Dispose(); check(!editor.CanEdit && !editor.CanSave, "prune_audit_disposed_editor_cannot_start_operations");
        } finally { vm.ReleaseResources(); }
    }
}
