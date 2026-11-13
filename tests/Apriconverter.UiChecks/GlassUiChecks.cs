using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class GlassUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "glass"); Directory.CreateDirectory(folder);
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports"), ThemeChoice = "Тёмная" };
        // Other isolated VMs share Application in this suite; assigning the default
        // value to a fresh VM does not raise OnThemeChoiceChanged.
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; window.Show(); Drain();
        var engine = new MediaEngine(tools);
        void Capture(string name) {
            Drain();
            var expected = name.Contains("-light-", StringComparison.Ordinal) ? ThemeVariant.Light : ThemeVariant.Dark;
            if (window.ActualThemeVariant != expected) throw new InvalidOperationException("Screenshot theme mismatch: " + name);
            using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        bool Inside(Control control) { var point = control.TranslatePoint(new Point(0, control.Bounds.Height), window); return point != null && point.Value.Y <= window.Bounds.Height + 1 && control.Bounds.Width > 0; }
        try {
            Capture("empty-dark-1440x900");
            check(window.FindControl<Border>("EmptyQueue")!.IsEffectivelyVisible && !vm.Preview.HasActiveSession, "glass_empty_has_drop_area_without_decoder");
            var paths = new[] { "Поездка & ; исходник.mkv", "Интервью — длинное название исходного видео.mkv", "Экранная запись.mkv" }.Select(name => Path.Combine(folder, name)).ToArray();
            foreach (var path in paths) File.Copy(source, path, false);
            pump(vm.ImportAsync(paths)); pump(Task.Delay(300));
            check(vm.Files.Count == 3 && vm.ActiveEditor?.Item == vm.SelectedFile && !vm.Preview.HasActiveSession, "glass_selection_has_one_inline_draft_without_autoplay");
            Capture("crf-dark-1440x900"); vm.EnterCompressionCommand.Execute(null); Drain();
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme;
                foreach (var size in new[] { (1440, 900), (1280, 800), (1060, 700), (760, 520) }) {
                    vm.WorkspaceSection = 0; window.Width = size.Item1; window.Height = size.Item2; Drain();
                    var run = window.FindControl<Button>("RunQueueButton")!;
                    check(Inside(run) && run.IsEffectivelyVisible && window.FindControl<ListBox>("QueueList")!.Bounds.Height >= 60, $"glass_{theme}_{size.Item1}_queue_and_run_fit");
                    check(size.Item1 < 1060 ? window.FindControl<TabStrip>("CompactSections")!.IsVisible : window.FindControl<Border>("PreviewDrawer")!.IsVisible && window.FindControl<Grid>("InspectorPane")!.IsVisible, $"glass_{theme}_{size.Item1}_adaptive_composition");
                    if (size.Item1 == 1060) check(window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Classes.Contains("queueName")).All(text => text.Bounds.Width >= 100), "glass_medium_queue_preserves_readable_filename_" + theme);
                    Capture($"ready-{(theme == "Тёмная" ? "dark" : "light")}-{size.Item1}x{size.Item2}");
                }
            }
            vm.ThemeChoice = "Тёмная"; vm.WorkspaceSection = 1; Drain(); Capture("parameters-dark-760x520");
            var original = vm.SelectedFile!; var editor = vm.ActiveEditor!;
            var previousRow = original.RowResult;
            editor.Mode = 1; editor.Target = "2"; editor.Start = "1.25"; editor.End = "7.5";
            check(vm.HasInspectorChanges && !vm.FlowCanStart && original.Profile == null && original.RowResult == previousRow, "glass_dirty_draft_does_not_publish_into_queue");
            vm.ShowFileInspector(original);
            check(ReferenceEquals(editor, vm.ActiveEditor) && editor.IsDirty && editor.Start == "1.25", "glass_reopening_same_scope_preserves_dirty_editor");
            vm.RemoveCommand.Execute(null);
            check(vm.Files.Count == 3 && ReferenceEquals(vm.SelectedFile, original) && editor.IsDirty, "glass_remove_command_cannot_discard_dirty_draft");
            pump(editor.SampleCommand.ExecuteAsync(null));
            check(File.Exists(original.SamplePath) && ReferenceEquals(editor, vm.ActiveEditor) && editor.IsDirty && original.Profile == null,
                "glass_sampling_inline_draft_preserves_unapplied_options");
            vm.WorkspaceSection = 1;
            pump(vm.ConvertCommand.ExecuteAsync(null));
            check(vm.Files.All(file => file.ResultPath == null) && vm.Status.Contains("Примените"), "glass_direct_start_command_cannot_bypass_dirty_guard");
            foreach (var width in new[] { 1440, 1060, 760 }) {
                window.Width = width; Drain();
                check(ReferenceEquals(editor, vm.ActiveEditor) && editor.Start == "1.25" && editor.End == "7.5", "glass_resize_" + width + "_preserves_draft_identity");
            }
            check(Inside(window.FindControl<Button>("ApplyInspectorButton")!), "glass_apply_stays_visible_at_minimum_size");
            Capture("dirty-dark-760x520");
            vm.SelectedFile = vm.Files[0]; Drain();
            check(vm.SelectedFile == original && vm.HasPendingInspectorAction && ReferenceEquals(editor, vm.ActiveEditor), "glass_selection_prompts_without_losing_dirty_draft");
            Capture("selection-resolution-dark-760x520");
            vm.StayInInspectorCommand.Execute(null);
            check(!vm.HasPendingInspectorAction && editor.IsDirty && vm.SelectedFile == original, "glass_stay_keeps_original_draft");
            vm.SelectedFile = vm.Files[0]; editor.End = "0"; vm.ApplyPendingInspectorCommand.Execute(null);
            check(vm.HasPendingInspectorAction && vm.SelectedFile == original && original.Profile == null && editor.HasError, "glass_invalid_pending_apply_cannot_switch_or_commit");
            editor.End = "7.5"; vm.ApplyPendingInspectorCommand.Execute(null);
            check(vm.SelectedFile == vm.Files[0] && original.Profile is { Start: 1.25, End: 7.5, TargetMegabytes: 2 } && !vm.HasInspectorChanges, "glass_apply_then_switch_commits_only_original_file");
            vm.ActiveEditor!.Target = "invalid"; vm.InspectDefaultsCommand.Execute(null);
            check(vm.HasPendingInspectorAction && vm.InspectorIsFile, "glass_scope_change_also_protects_dirty_draft");
            vm.DiscardPendingInspectorCommand.Execute(null);
            check(vm.InspectorIsCommon && vm.ActiveEditor!.Item == null && !vm.HasInspectorChanges, "glass_discard_resolves_scope_without_applying");
            vm.ActiveEditor!.Format = 2; vm.ActiveEditor.Quality = 28; vm.ActiveEditor.ApplyCommand.Execute(null);
            check(vm.SelectedFormat == 2 && original.Profile?.Format == 0 && vm.Files[0].Profile == null, "glass_apply_defaults_preserves_file_override");
            vm.InspectFileCommand.Execute(null); vm.ActiveEditor!.Start = "0"; vm.ActiveEditor.End = "1"; vm.ActiveEditor.Format = 0; vm.ActiveEditor.Mode = 0; vm.ActiveEditor.ApplyCommand.Execute(null);
            var selected = vm.SelectedFile!; vm.Files.Clear(); vm.Files.Add(selected); vm.SelectedFile = selected;
            var exporting = vm.ConvertCommand.ExecuteAsync(null);
            vm.PauseResumeCommand.Execute(null);
            check(vm.IsProcessing && vm.IsPaused, "glass_real_export_can_pause_without_losing_inspector");
            Drain(); Capture("paused-real-dark-760x520");
            vm.PauseResumeCommand.Execute(null); Capture("processing-real-dark-760x520"); pump(exporting);
            check(selected.Status == "Готово" && File.Exists(selected.ResultPath) && vm.InspectorResultDescription.Contains("Фактический"), "glass_completed_forecast_uses_measured_result");
            window.Width = 1440; window.Height = 900; vm.WorkspaceSection = 0; Drain(); Capture("completed-dark-1440x900");
            vm.OpenPreview(selected); pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null));
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (vm.Preview.DisplayedFrames < 2 && DateTime.UtcNow < deadline) pump(Task.Delay(50));
            check(vm.Preview.HasActiveSession && vm.Preview.IsPlaying && vm.Preview.DisplayedFrames >= 2, "glass_real_preview_opens_on_explicit_play");
            window.Width = 760; window.Height = 520; Drain(); Capture("preview-dark-760x520");
            pump(vm.ClosePreviewAsync());
            check(!vm.Preview.HasActiveSession && !vm.Preview.IsPlaying, "glass_close_preview_releases_decoder");
            var moved = paths[0] + ".moved"; File.Move(paths[0], moved, false); File.Move(moved, paths[0], false);
            check(File.Exists(paths[0]), "glass_preview_close_releases_source_file_handle");
            vm.WorkspaceSection = 0;
            for (var index = 0; index < 100; index++) {
                var path = Path.Combine(folder, $"Очередь {index:000}.mkv"); File.Copy(source, path, false);
                vm.Files.Add(new QueueItem(selected.Media with { Path = path }));
            }
            Drain();
            check(vm.Files.Count == 101 && !vm.Preview.HasActiveSession && Inside(window.FindControl<Button>("RunQueueButton")!), "glass_long_queue_keeps_footer_and_does_not_open_decoders");
            Capture("long-queue-dark-760x520");
            vm.IsBusy = true; vm.IsProcessing = true; Drain();
            check(window.FindControl<Button>("CancelQueueButton")!.IsEffectivelyVisible && Inside(window.FindControl<Button>("CancelQueueButton")!), "glass_busy_cancel_visible_at_760x520");
            vm.IsProcessing = false; vm.IsBusy = false;
            vm.ActiveEditor!.Quality = 30; window.Close(); Drain();
            check(window.IsVisible && vm.HasPendingInspectorAction, "glass_close_protects_dirty_draft");
            vm.StayInInspectorCommand.Execute(null); vm.CancelInspectorCommand.Execute(null);
            GlassStateChecks.Run(check, pump, tools, folder, source, window);
        }
        finally { vm.CancelInspectorCommand.Execute(null); window.Close(); vm.ReleaseResources(); }
    }
    private static void Drain() => Dispatcher.UIThread.RunJobs();
}
