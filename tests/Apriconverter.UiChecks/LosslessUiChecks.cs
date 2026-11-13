using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class LosslessUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "lossless"); Directory.CreateDirectory(folder);
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        var owner = new MainWindow { DataContext = vm, Width = 1060, Height = 700 }; owner.Show();
        LosslessCutWindow? dialog = null; LosslessCutEditor? editor = null;
        try {
            pump(vm.ImportAsync([source])); var item = vm.SelectedFile!;
            vm.ActiveEditor!.Start = "0.25"; vm.ActiveEditor.End = "0.75"; var draft = vm.ActiveEditor;
            check(vm.CanLosslessCut && vm.HasInspectorChanges, "lossless_entry_supports_unapplied_range_without_committing");
            editor = vm.CreateLosslessCutEditor(item);
            check(editor.Start == "0.25" && editor.End == "0.75" && !editor.CanExport, "lossless_editor_snapshots_range_and_requires_plan");
            dialog = new LosslessCutWindow { DataContext = editor, Width = 760, Height = 680 }; dialog.Show();
            pump(editor.AnalyzeCommand.ExecuteAsync(null));
            check(editor.CanExport && ReferenceEquals(draft, vm.ActiveEditor) && draft.IsDirty && item.Profile == null && !vm.IsBusy, "lossless_analysis_preserves_original_dirty_draft");
            check(dialog.FindControl<Button>("FullCutAnalysisButton")?.Command == editor.AnalyzeFullCommand, "lossless_full_analysis_is_explicit_action");
            pump(editor.AnalyzeFullCommand.ExecuteAsync(null));
            check(editor.CanExport && ReferenceEquals(draft, vm.ActiveEditor) && draft.IsDirty && item.Profile == null && !vm.IsBusy, "lossless_full_analysis_preserves_draft_and_does_not_export");
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme;
                foreach (var size in new[] { (760, 680), (620, 480) }) {
                    dialog.Width = size.Item1; dialog.Height = size.Item2; Dispatcher.UIThread.RunJobs();
                    using var frame = dialog.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, $"cut-{(theme == "Тёмная" ? "dark" : "light")}-{size.Item1}x{size.Item2}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    var save = dialog.FindControl<Button>("SaveCutButton")!; var point = save.TranslatePoint(new Avalonia.Point(0, save.Bounds.Height), dialog);
                    check(save.IsEffectivelyVisible && point?.Y <= dialog.Bounds.Height && save.IsEnabled, $"lossless_{theme}_{size.Item1}_save_remains_visible");
                    var label = dialog.FindControl<TextBlock>("CutPlanLabel")!;
                    check(!label.GetVisualAncestors().OfType<ScrollViewer>().Any() && label.TranslatePoint(new Point(0, label.Bounds.Height), dialog)?.Y <= dialog.Bounds.Height,
                        $"lossless_{theme}_{size.Item1}_confirmed_range_is_sticky");
                }
            }
            editor.End = "1.5"; check(!editor.CanExport, "lossless_range_edit_invalidates_confirmed_plan");
            pump(editor.AnalyzeCommand.ExecuteAsync(null)); var oldResult = item.ResultPath;
            pump(editor.ExportCommand.ExecuteAsync(null));
            check(editor.HasResult && File.Exists(editor.Result!.Path) && item.ResultPath == oldResult && item.Profile == null && vm.HasInspectorChanges,
                "lossless_export_does_not_replace_conversion_result_or_apply_draft");
            vm.RefreshHistoryCommand.Execute(null);
            check(vm.History.Any(row => row.Output == editor.Result!.Path && row.Status.Contains("без перекодирования")), "lossless_result_is_persisted_in_history");
            editor.PreviewResultCommand.Execute(null);
            check(vm.Preview.IsResult && vm.Preview.CurrentPath == editor.Result!.Path && !vm.Preview.HasActiveSession && vm.PreviewTrimSummary.Contains("Без перекодирования"), "lossless_result_preview_has_context_without_autoplay");
            vm.Preview.SelectSourceCommand.Execute(null);
            check(!vm.PreviewTrimSummary.Contains("Без перекодирования"), "lossless_source_tab_keeps_original_draft_context");
            editor.Start = "bad"; pump(editor.AnalyzeCommand.ExecuteAsync(null));
            check(!editor.CanExport && !editor.IsWorking && !vm.IsBusy && editor.Message.Contains("числом"), "lossless_invalid_input_releases_busy_state");
            editor.Start = "0"; editor.End = "1";
            var analyzing = editor.AnalyzeCommand.ExecuteAsync(null); editor.CancelCommand.Execute(null); pump(analyzing);
            check(!editor.IsWorking && !vm.IsBusy && !editor.CanExport, "lossless_cancel_analysis_releases_owner");
            vm.CancelInspectorCommand.Execute(null);
            var copy = item.Media with { Width = 0, Height = 0 }; var audio = new QueueItem(copy); vm.Files.Add(audio); vm.SelectedFile = audio;
            check(!vm.CanLosslessCut, "lossless_entry_disabled_for_audio_only");
        }
        finally { dialog?.Close(); editor?.Dispose(); vm.CancelInspectorCommand.Execute(null); owner.Close(); vm.ReleaseResources(); }
    }
}
