using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Media;

internal static class Program
{
    private static readonly List<string> passed = [];
    [STAThread] public static void Main(string[] args)
    {
        var output = Path.GetFullPath(args[0]); Directory.CreateDirectory(output);
        var source = Path.GetFullPath(args[1]); var tools = Path.GetFullPath(args[2]);
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        if (args.Contains("--subtitle-burn-only")) { SubtitleBurnUiChecks.Run(Check, Pump, tools, output); Console.WriteLine("COMPLETE: " + passed.Count + " Subtitle burn checks passed"); return; }
        if (args.Contains("--subtitle-only")) { SubtitleUiChecks.Run(Check, Pump, tools, output); Console.WriteLine("COMPLETE: " + passed.Count + " Subtitle checks passed"); return; }
        if (args.Contains("--language-export-only")) {
            var failures = 0;
            AudioLanguageExportUiChecks.Run((ok, name) => { if(ok) Check(true, name); else { Console.WriteLine("FAIL " + name); failures++; } }, Pump, tools, output);
            Console.WriteLine("COMPLETE: " + passed.Count + " Language export checks passed; failed: " + failures);
            Environment.ExitCode = failures == 0 ? 0 : 1; return;
        }
        if (args.Contains("--batch-audio-only")) {
            var failures = 0;
            BatchAudioUiChecks.Run((ok, name) => { if (ok) Check(true, name); else { Console.WriteLine("FAIL " + name); failures++; } }, Pump, tools, output);
            Console.WriteLine("COMPLETE: " + passed.Count + " Batch audio checks passed; failed: " + failures);
            Environment.ExitCode = failures == 0 ? 0 : 1; return;
        }
        if (args.Contains("--localization-only")) { LocalizationUiChecks.Run(Check, Pump, tools, output, source); Console.WriteLine("COMPLETE: " + passed.Count + " Localization checks passed"); return; }
        if (args.Contains("--final-audit-only")) {
            var failures = 0;
            FinalAuditUiChecks.Run((ok, name) => { if (ok) Check(true, name); else { Console.WriteLine("FAIL " + name); failures++; } }, Pump, tools, output, source);
            if (failures > 0) throw new InvalidOperationException("FAILED final audit UI: " + failures);
            Console.WriteLine("COMPLETE: final audit UI"); return;
        }
        if (args.Contains("--lossless-only")) { LosslessUiChecks.Run(Check, Pump, tools, output, source); Console.WriteLine("COMPLETE: " + passed.Count + " Lossless UI checks passed"); return; }
        if (args.Contains("--audio-multi-only")) { MultiAudioUiChecks.Run(Check, Pump, tools, output); Console.WriteLine("COMPLETE: " + passed.Count + " Multi audio UI checks passed"); return; }
        if (args.Contains("--purpose-only")) { PurposePresetUiChecks.Run(Check, Pump, tools, output, source); Console.WriteLine("COMPLETE: " + passed.Count + " Purpose UI checks passed"); return; }
        if (args.Contains("--hdr-only")) { HdrPreserveUiChecks.Run(Check, Pump, tools, output); Console.WriteLine("COMPLETE: " + passed.Count + " HDR UI checks passed"); return; }
        if (args.Contains("--prune-only")) { AudioPruneUiChecks.Run(Check, Pump, tools, output); Console.WriteLine("COMPLETE: " + passed.Count + " Audio prune UI checks passed"); return; }
        if (args.Contains("--prune-audit-only")) {
            var failures = 0;
            AudioPruneAuditUiChecks.Run((ok, name) => { if (ok) Check(true, name); else { Console.WriteLine("FAIL " + name); failures++; } }, Pump, tools, output);
            if (failures > 0) throw new InvalidOperationException("FAILED prune audit UI: " + failures);
            Console.WriteLine("COMPLETE: prune audit UI"); return;
        }
        if (args.Contains("--productivity-only")) { ProductivityUiChecks.Run(Check, Pump, tools, output, source); Console.WriteLine("COMPLETE: " + passed.Count + " Productivity checks passed"); return; }
        if (args.Contains("--redesign-only")) { GlassUiChecks.Run(Check, Pump, tools, output, source); Console.WriteLine("COMPLETE: " + passed.Count + " Glass checks passed"); return; }
        SubtitleBurnUiChecks.Run(Check, Pump, tools, output);
        SubtitleUiChecks.Run(Check, Pump, tools, output);
        AudioLanguageExportUiChecks.Run(Check, Pump, tools, output);
        BatchAudioUiChecks.Run(Check, Pump, tools, output);
        LocalizationUiChecks.Run(Check, Pump, tools, output, source);
        var budgetEngine = new MediaEngine(tools); var budgetSource = Path.Combine(output, "budget-source.mkv");
        FinalAuditUiChecks.Run(Check, Pump, tools, output, source);
        Pump(budgetEngine.RunToolAsync(budgetEngine.Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=25:duration=60", "-f", "lavfi", "-i", "sine=duration=60", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", budgetSource]));
        var budgetVm = new MainViewModel(tools, Path.Combine(output, "budget-state")) { OutputFolder = Path.Combine(output, "budget-export"), SelectedMode = 1, TargetSize = "1" };
        Pump(budgetVm.ImportAsync([budgetSource])); var budgetItem = budgetVm.Files.Single(); budgetItem.Profile = new EncodeOptions(budgetVm.OutputFolder, TargetMegabytes: 1, End: 2); budgetItem.RefreshProfile();
        Check(budgetVm.FlowCanStart, "valid_individual_budget_is_not_blocked_by_global_budget"); Pump(budgetVm.ConvertCommand.ExecuteAsync(null));
        Check(budgetItem.Status == "Готово" && File.Exists(budgetItem.ResultPath), "export_preflight_uses_actual_file_profile_instead_of_global_range"); budgetVm.ReleaseResources();
        var vm = new MainViewModel(tools, Path.Combine(output, "state")) { OutputFolder = Path.Combine(output, "exports"), ThemeChoice = "Светлая" };
        var window = new MainWindow { DataContext = vm, Width = 1120, Height = 810 }; window.Show(); Drain();
        Check(window.FindControl<Border>("EmptyQueue")!.IsVisible && !vm.IsPreviewOpen, "empty_screen_has_no_permanent_player");
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold, FontWeight.Bold }) {
            var face = new Typeface(window.FontFamily, weight: weight).GlyphTypeface;
            Check(face.FamilyName.StartsWith("Onest") && face.Weight == weight && face.FontSimulations == FontSimulations.None && face.CharacterToGlyphMap.TryGetGlyph('Ж', out var glyph) && glyph != 0, "embedded_cyrillic_font_weight_" + weight);
        }
        Capture(window, output, "flow-empty.png");
        var second = Path.Combine(output, "Второй файл & ;.mkv"); var third = Path.Combine(output, "Третий файл.mkv"); File.Copy(source, second, true); File.Copy(source, third, true);
        Pump(vm.ImportAsync([source, second, third])); Drain();
        Check(vm.Files.Count == 3 && !window.FindControl<Border>("EmptyQueue")!.IsVisible, "import_populates_one_continuous_queue");
        Check(window.FindControl<ComboBox>("GlobalFormatBox")!.ItemCount == 13 && window.FindControl<Button>("DownloadsButton") != null && window.FindControl<Button>("SettingsButton") != null, "all_eleven_formats_downloads_and_settings_remain_reachable");
        var item = vm.Files[0];
        var rowButton = window.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == item && b.Classes.Contains("resultSize"));
        rowButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Drain();
        Check(vm.ActiveEditor?.Item == item, "row_size_action_opens_editor_for_clicked_file");
        var editor = vm.ActiveEditor!; editor.Mode = 1; editor.Target = "0"; editor.ApplyCommand.Execute(null);
        Check(editor.HasError && item.Profile == null, "invalid_draft_is_rejected_without_changing_profile");
        editor.Target = "2"; editor.End = "2";
        Check(item.Profile == null && vm.SelectedMode == 0 && vm.Files[1].Profile == null, "draft_changes_do_not_leak_to_global_or_other_files");
        var view = new FileOptionsView { DataContext = editor }; var optionsWindow = new Window { Content = view, Width = 420, Height = 640 }; optionsWindow.Show(); Drain();
        view.FindControl<Slider>("TargetSizeSlider")!.Value = 3; Drain();
        Check(editor.Target == "3" && view.FindControl<TextBox>("TargetSizeInput")!.Text == "3", "native_slider_updates_draft_and_numeric_input");
        view.FindControl<TextBox>("TargetSizeInput")!.Text = "2"; Drain();
        Check(editor.SliderValue == 2, "numeric_input_updates_native_slider");
        Capture(optionsWindow, output, "flow-file-options.png"); optionsWindow.Close();
        editor.ApplyCommand.Execute(null); Drain();
        Check(item.Profile is { TargetMegabytes: 2, End: 2 } && vm.SelectedMode == 0 && vm.Files[1].Profile == null, "apply_saves_only_the_targeted_file");
        Check(item.RowResult.Contains("2,0") || item.RowResult.Contains("2.0"), "row_displays_its_own_size_budget");
        using (var cancelled = vm.CreateEditor(item)) { cancelled.Target = "5"; cancelled.CloseCommand.Execute(null); Check(item.Profile!.TargetMegabytes == 2, "closing_draft_does_not_commit_changes"); }
        using (var busyEditor = vm.CreateEditor(item)) { busyEditor.Target = "6"; vm.IsBusy = true; busyEditor.ApplyCommand.Execute(null); Check(busyEditor.HasError && !busyEditor.IsIdle && item.Profile!.TargetMegabytes == 2, "busy_state_blocks_an_already_open_editor"); vm.IsBusy = false; }
        using (var invalidRange = vm.CreateEditor(item)) { invalidRange.Start = "5"; invalidRange.End = "2"; invalidRange.ApplyCommand.Execute(null); Check(invalidRange.HasError && item.Profile!.Start == 0, "invalid_file_trim_is_rejected_before_profile_changes"); }
        using (var minimum = vm.CreateEditor(new QueueItem(item.Media with { Duration = 3600 }))) { minimum.Mode = 1; var before = minimum.Minimum; minimum.Target = "invalid"; Check(before > 100 && minimum.Minimum == before, "minimum_size_does_not_depend_on_validity_of_target_text"); }
        using (var hevc = vm.CreateEditor(vm.Files[1])) { hevc.Format = 2; hevc.Mode = 0; hevc.Quality = 28; hevc.End = "1.5"; hevc.ApplyCommand.Execute(null); }
        using (var audio = vm.CreateEditor(vm.Files[2])) { audio.Format = 7; audio.End = "1.5"; audio.ApplyCommand.Execute(null); }
        Check(vm.Files[1].RowFormat.Contains("HEVC") && vm.Files[2].RowFormat.Contains("MP3"), "row_format_labels_respect_individual_profiles");
        Pump(vm.LoadQueueThumbnailAsync(item)); Drain();
        Check(!vm.IsPreviewOpen && !vm.Preview.HasActiveSession, "queue_thumbnails_do_not_autoplay_video");
        Capture(window, output, "flow-light.png");
        vm.ThemeChoice = "Тёмная"; Drain(); Capture(window, output, "flow-dark.png");
        Check(Application.Current!.ActualThemeVariant == ThemeVariant.Dark, "dark_theme_is_applied");
        window.Width = 800; window.Height = 600; Drain();
        var action = window.FindControl<Button>("RunQueueButton")!;
        Check(action.IsEffectivelyVisible && action.TranslatePoint(new Point(0, action.Bounds.Height), window)!.Value.Y <= 600 && action.Bounds.Width >= 190, "primary_action_fits_at_800_by_600");
        Capture(window, output, "flow-compact.png"); window.Width = 1120; window.Height = 810;
        window.Width = 760; window.Height = 520; Drain();
        Check(action.TranslatePoint(new Point(0, action.Bounds.Height), window)!.Value.Y <= 520 && window.FindControl<ListBox>("QueueList")!.Bounds.Height >= 60, "queue_and_action_bar_fit_a_small_scaled_desktop"); window.Width = 1120; window.Height = 810; Drain();
        vm.OpenPreview(item); Drain();
        Check(window.FindControl<Border>("PreviewDrawer")!.IsVisible && !vm.Preview.IsPlaying, "thumbnail_opens_preview_without_autoplay");
        Capture(window, output, "flow-preview.png"); Pump(vm.ClosePreviewAsync());
        Check(!vm.IsPreviewOpen && !vm.Preview.HasActiveSession, "closing_preview_releases_decoder");
        vm.IsBusy = true; Drain();
        Check(!item.CanEdit && !vm.FlowCanStart && window.FindControl<Button>("CancelQueueButton")!.IsEffectivelyVisible, "busy_queue_blocks_edits_and_exposes_cancel"); vm.IsBusy = false;
        Pump(vm.ConvertCommand.ExecuteAsync(null));
        Check(vm.Files.All(f => f.Status == "Готово" && File.Exists(f.ResultPath)), "flow_queue_exports_three_real_files");
        var engine = new MediaEngine(tools);
        var firstProbe = Task.Run(() => engine.ProbeAsync(item.ResultPath!)); Pump(firstProbe);
        var secondProbe = Task.Run(() => engine.ProbeAsync(vm.Files[1].ResultPath!)); Pump(secondProbe);
        var thirdProbe = Task.Run(() => engine.ProbeAsync(vm.Files[2].ResultPath!)); Pump(thirdProbe);
        Check(firstProbe.Result.VideoCodec == "h264" && secondProbe.Result.VideoCodec == "hevc" && thirdProbe.Result.IsAudioOnly, "per_file_h264_hevc_and_audio_settings_reach_the_engine");
        Check(Math.Abs(firstProbe.Result.Duration - 2) < .15 && Math.Abs(secondProbe.Result.Duration - 1.5) < .2, "individual_trim_ranges_are_honored");
        Check(new FileInfo(item.ResultPath!).Length <= 2_100_000 && item.RowResult == MediaInfo.FormatBytes(item.ResultBytes!.Value), "completed_row_shows_measured_output_size");
        var completed = item.ResultPath;
        using (var changed = vm.CreateEditor(item)) { changed.Target = "3"; changed.ApplyCommand.Execute(null); }
        Check(item.RowDetail.Contains("Параметры изменены"), "completed_row_marks_changed_settings_as_needing_export");
        using (var original = vm.CreateEditor(item)) { original.Target = "2"; original.ApplyCommand.Execute(null); }
        using (var sample = vm.CreateEditor(item)) { sample.Target = "1"; Pump(sample.SampleCommand.ExecuteAsync(null)); }
        Check(item.Profile!.TargetMegabytes == 2 && item.ResultPath == completed && item.Status == "Готово" && File.Exists(item.SamplePath), "sample_uses_unsaved_draft_without_overwriting_profile_or_completed_export");
        Check(vm.IsPreviewOpen && vm.Preview.IsSample, "completed_sample_opens_the_sample_tab"); Pump(vm.ClosePreviewAsync());
        File.Delete(completed!); Pump(vm.ConvertCommand.ExecuteAsync(null));
        Check(File.Exists(item.ResultPath), "deleted_completed_output_can_be_exported_again");
        vm.RefreshHistoryCommand.Execute(null); Check(vm.History.Count == 3 && vm.History.All(h => h.Output != null), "history_preserves_results_for_every_queue_item");
        var saved = new QueueStore(Path.Combine(output, "state", "queue.json")).Load();
        Check(saved?.Files[0].Profile?.TargetMegabytes == 2 && saved.Files[1].Profile?.Format == 2 && saved.Files[2].Profile?.Format == 7, "individual_profiles_are_persisted");
        var restoredState = Path.Combine(output, "restored-state"); Directory.CreateDirectory(restoredState); File.Copy(Path.Combine(output, "state", "queue.json"), Path.Combine(restoredState, "queue.json"), true);
        var restored = new MainViewModel(tools, restoredState); Pump(restored.InitializeAsync([]));
        Check(restored.Files.Count == 3 && restored.Files[0].Profile?.TargetMegabytes == 2 && restored.Files[1].Profile?.Format == 2 && restored.Files[2].Profile?.Format == 7 && restored.Files.All(f => f.Status == "Готово"), "restart_restores_mixed_profiles_and_completed_results"); restored.ReleaseResources();
        vm.ApplyDefaultsToAll(); Check(vm.Files.All(f => f.Profile == null), "apply_defaults_to_all_explicitly_clears_file_overrides");
        vm.SelectedFormat = 1; Drain(); Check(vm.Files.All(f => f.RowFormat.Contains("без перекодирования") && f.RowResult.StartsWith("≈")), "remux_rows_show_original_size_instead_of_compression_budget");
        foreach (var section in Enumerable.Range(0, 4)) { var toolsWindow = new ToolsWindow(section) { DataContext = vm }; toolsWindow.Show(); Drain(); Check(toolsWindow.FindControl<TabControl>("SettingsTabs")!.SelectedIndex == section, "tools_section_" + section + "_remains_available"); toolsWindow.Close(); }
        var failedSample = new QueueItem(item.Media with { Path = Path.Combine(output, "missing-source.mkv") }) { SamplePath = item.SamplePath }; vm.Files.Add(failedSample);
        Pump(vm.SampleFileAsync(failedSample, new EncodeOptions(vm.OutputFolder, End: 1)));
        Check(!vm.IsPreviewOpen && failedSample.SamplePath == item.SamplePath, "failed_sample_does_not_open_an_older_sample_as_new"); vm.SelectedFile = failedSample; vm.RemoveCommand.Execute(null);
        var closingVm = new MainViewModel(tools, Path.Combine(output, "closing-state")); var closingWindow = new MainWindow { DataContext = closingVm }; closingWindow.Show();
        var import = closingVm.ImportAsync([source]); closingWindow.Close(); Pump(import);
        var closingDeadline = DateTime.UtcNow.AddSeconds(4); while (closingWindow.IsVisible && DateTime.UtcNow < closingDeadline) { Drain(); Thread.Sleep(10); }
        Check(!closingWindow.IsVisible && !closingVm.IsBusy, "close_during_import_cancels_and_closes_without_a_second_click");
        var hdrSource = Path.Combine(output, "hdr-ui.mp4");
        Pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=2,setparams=color_primaries=bt2020:colorspace=bt2020nc:color_trc=smpte2084:range=tv", "-f", "lavfi", "-i", "sine=duration=2", "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le", "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-color_range", "tv", "-c:a", "aac", hdrSource]));
        var hdrVm = new MainViewModel(tools, Path.Combine(output, "hdr-state")) { OutputFolder = Path.Combine(output, "hdr-exports") };
        Pump(hdrVm.ImportAsync([hdrSource]));
        var hdrItem = hdrVm.Files.Single();
        Check(hdrItem.Media.IsHdr && hdrVm.ToneMapHdr && hdrItem.RowDetail.Contains("HDR → SDR") && hdrVm.FlowCanStart, "hdr_ui_defaults_enable_automatic_tonemapping");
        using (var hdrEditor = hdrVm.CreateEditor(hdrItem)) { hdrEditor.ToneMapHdr = false; hdrEditor.ApplyCommand.Execute(null); Check(hdrEditor.HasError && hdrItem.Profile == null, "disabling_hdr_tonemap_is_rejected_without_mkv_remux"); }
        hdrVm.ToneMapHdr = false;
        Check(hdrVm.HasFlowValidationError && !hdrVm.FlowCanStart, "global_hdr_disable_blocks_queue_with_clear_error");
        hdrVm.ToneMapHdr = true;
        Check(hdrVm.FlowCanStart && !hdrVm.HasFlowValidationError, "re_enabling_hdr_tonemap_restores_queue_start");
        Pump(hdrVm.ConvertCommand.ExecuteAsync(null));
        Check(hdrItem.Status == "Готово" && File.Exists(hdrItem.ResultPath), "flow_exports_hdr_to_verified_sdr");
        var hdrUiProbe = Task.Run(() => engine.ProbeAsync(hdrItem.ResultPath!)); Pump(hdrUiProbe);
        Check(!hdrUiProbe.Result.IsHdr && hdrUiProbe.Result.ColorTransfer == "bt709", "flow_hdr_export_outputs_bt709_sdr");
        hdrVm.ReleaseResources();
        var toolsState = Path.Combine(output, "transparency-state");
        var toolsVm = new MainViewModel(tools, toolsState);
        var toolsAppearanceWindow = new ToolsWindow(0) { DataContext = toolsVm };
        toolsAppearanceWindow.Show(); Drain();
        var slider = toolsAppearanceWindow.FindControl<Slider>("TransparencySlider")!;
        slider.Value = 40; Drain();
        Check(Math.Abs(toolsVm.WindowOpacity - 0.90) < .001 && Math.Abs(toolsAppearanceWindow.Opacity - 0.90) < .001, "transparency_slider_updates_window_opacity");
        toolsAppearanceWindow.Close(); Drain();
        var reloadedAppearance = new MainViewModel(tools, toolsState);
        Check(Math.Abs(reloadedAppearance.GlassIntensity - 40) < .001 && Math.Abs(reloadedAppearance.WindowOpacity - 0.90) < .001, "transparency_setting_persists_when_tools_window_closes");
        reloadedAppearance.ReleaseResources();
        toolsVm.ReleaseResources();
        AudioTrackUiChecks.Run(Check, Pump, tools, output);
        MultiAudioUiChecks.Run(Check, Pump, tools, output);
        PurposePresetUiChecks.Run(Check, Pump, tools, output, source);
        HdrPreserveUiChecks.Run(Check, Pump, tools, output);
        AudioPruneUiChecks.Run(Check, Pump, tools, output);
        AudioPruneAuditUiChecks.Run(Check, Pump, tools, output);
        GlassUiChecks.Run(Check, Pump, tools, output, source);
        ProductivityUiChecks.Run(Check, Pump, tools, output, source);
        LosslessUiChecks.Run(Check, Pump, tools, output, source);
        Check(AppInfo.DisplayVersion == "4.0.0", "display_version_matches_release_4_0_0");
        window.Close();
        File.WriteAllText(Path.Combine(output, "flow-results.json"), JsonSerializer.Serialize(new { passed = passed.Count, checks = passed,
            consumer = typeof(MainWindow).Assembly.Location, desktopSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(typeof(MainWindow).Assembly.Location))).ToLowerInvariant(), displayVersion = AppInfo.DisplayVersion }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("COMPLETE: " + passed.Count + " Flow checks passed");
    }
    private static void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed.Add(name); Console.WriteLine("PASS " + name); }
    private static void Drain() { Dispatcher.UIThread.RunJobs(); }
    private static void Capture(Window window, string output, string name) { Drain(); using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(output, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }
    private static void Pump(Task task) { var end = DateTime.UtcNow.AddSeconds(120); while (!task.IsCompleted && DateTime.UtcNow < end) { Drain(); Thread.Sleep(5); } if (!task.IsCompleted) throw new TimeoutException(); task.GetAwaiter().GetResult(); Drain(); }
}
