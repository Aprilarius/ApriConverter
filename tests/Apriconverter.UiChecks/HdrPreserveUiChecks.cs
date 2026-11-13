using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class HdrPreserveUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root)
    {
        var folder = Path.Combine(root, "hdr-ui"); Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "hdr.mkv"); var engine = new MediaEngine(tools);
        pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=12:d=2", "-vf", "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc:range=limited", "-c:v", "libx265", "-threads", "2", "-x265-params", "pools=2:frame-threads=1:hdr10=1", source]));
        var state = Path.Combine(folder, "state"); var vm = new MainViewModel(tools, state) { OutputFolder = Path.Combine(folder, "exports") };
        pump(vm.ImportAsync([source])); vm.ShowFileInspector(vm.Files[0]); var item = vm.Files[0];
        var editor = vm.ActiveEditor!; var view = new FileOptionsView { DataContext = editor };
        var window = new Window { Content = view, Width = 620, Height = 640 }; window.Show();
        try {
            editor.Format = 2; editor.PreserveHdr10 = true; Dispatcher.UIThread.RunJobs();
            var options = editor.BuildOptions();
            check(options is { PreserveHdr10: true, ToneMapHdr: false } && item.Profile == null && editor.IsDirty && editor.IsEncoderFixed && editor.EncoderNote.Contains("CPU"), "hdr10_draft_explicitly_overrides_sdr_and_reports_cpu");
            check(view.FindControl<CheckBox>("PreserveHdr10Box")!.IsChecked == true && !view.FindControl<CheckBox>("ToneMapHdrBox")!.IsEnabled, "hdr10_controls_exclude_conflicting_color_routes");
            pump(editor.SampleCommand.ExecuteAsync(null)); var sample = engine.ProbeAsync(item.SamplePath!); pump(sample);
            check(sample.Result is { PixelFormat: "yuv420p10le", ColorTransfer: "smpte2084" } && item.Profile == null, "hdr10_sample_uses_draft_without_changing_profile"); pump(vm.ClosePreviewAsync());
            view.FindControl<Expander>("FileAdvanced")!.IsExpanded = true;
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme; ((ScrollViewer)view.Content!).Offset = new Vector(0, 2000); Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, theme == "Тёмная" ? "hdr-dark.png" : "hdr-light.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            editor.ApplyCommand.Execute(null);
            check(item.Profile is { PreserveHdr10: true, ToneMapHdr: false } && vm.WorkspaceEncoderLabel.Contains("CPU") && item.RowDetail.Contains("HDR10"), "hdr10_apply_updates_profile_queue_and_cpu_caption");
            vm.PresetName = "HDR10"; vm.SaveNewPresetCommand.Execute(null);
            check(vm.SavedPresets.Single().Settings is { PreserveHdr10: true, ToneMapHdr: false }, "hdr10_user_preset_preserves_explicit_policy");
            vm.SelectedPurposePreset = BuiltInPresets.All[0]; vm.LoadPurposePresetCommand.Execute(null);
            check(vm.ActiveEditor!.BuildOptions() is { PreserveHdr10: false, ToneMapHdr: true } && item.Profile!.PreserveHdr10, "hdr10_sdr_purpose_recipe_only_changes_draft"); vm.ActiveEditor.CloseCommand.Execute(null);
            vm.CommitOptions(null, new(vm.OutputFolder, Format: 3, ToneMapHdr: false, PreserveHdr10: true)); vm.ReleaseResources();
            var restored = new MainViewModel(tools, state);
            try {
                pump(restored.InitializeAsync([])); restored.ShowFileInspector(restored.Files[0]);
                check(restored.PreserveHdr10 && restored.Files[0].Profile!.PreserveHdr10 && !restored.ActiveEditor!.IsDirty && restored.ActiveEditor.BuildOptions().PreserveHdr10, "hdr10_defaults_profile_and_clean_draft_survive_restart");
            } finally { restored.ReleaseResources(); }
        } finally { window.Close(); vm.ReleaseResources(); }
    }
}

