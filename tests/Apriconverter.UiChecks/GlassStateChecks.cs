using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class GlassStateChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source, MainWindow window)
    {
        var folder = Path.Combine(root, "states"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools);
        var infoTask = engine.ProbeAsync(source); pump(infoTask); var info = infoTask.Result;
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports"), TrimEnd = "1", ThemeChoice = "Тёмная" };
        void Capture(string name) { Dispatcher.UIThread.RunJobs(); using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }
        try {
            window.DataContext = vm; window.Width = 1060; window.Height = 700;
            var missing = new QueueItem(info with { Path = Path.Combine(folder, "missing.mkv") }); var valid = new QueueItem(info);
            vm.Files.Add(missing); vm.Files.Add(valid); vm.SelectedFile = missing;
            pump(vm.ConvertCommand.ExecuteAsync(null));
            check(missing.Status == "Ошибка" && valid.Status == "Готово", "glass_partial_error_is_real_and_queue_continues");
            Capture("partial-error-dark-1060x700");
            vm.CommitOptions(valid, new(vm.OutputFolder, Format: 7, End: 1)); vm.WorkspaceSection = 1;
            check(vm.ActiveEditor is { IsVideo: false, CanAdjustVideo: false }, "glass_audio_output_has_only_supported_audio_controls"); Capture("audio-dark-1060x700");
            vm.CommitOptions(valid, new(vm.OutputFolder, Format: 1, StreamCopy: true));
            check(vm.ActiveEditor is { IsTranscoding: false, CanSample: false } && vm.ActiveEditor.TrimSummary.StartsWith("00:00"), "glass_remux_exposes_no_fake_trim_or_compression"); Capture("remux-dark-1060x700");
            var hdr = Path.Combine(folder, "HDR10.mkv");
            pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=25:d=2,setparams=color_primaries=bt2020:colorspace=bt2020nc:color_trc=smpte2084:range=tv", "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p10le",
                "-color_primaries", "bt2020", "-color_trc", "smpte2084", "-colorspace", "bt2020nc", "-color_range", "tv", hdr]));
            var subtitles = Path.Combine(folder, "titles.srt"); File.WriteAllText(subtitles, "1\n00:00:00,000 --> 00:00:01,000\nТестовые субтитры\n");
            var subVideo = Path.Combine(folder, "С субтитрами.mkv");
            pump(engine.RunToolAsync(engine.Ffmpeg, ["-v", "error", "-n", "-i", source, "-i", subtitles, "-map", "0:V:0", "-map", "0:a?", "-map", "1:0", "-t", "2", "-c:v", "copy", "-c:a", "copy", "-c:s", "srt", subVideo]));
            vm.Files.Clear(); pump(vm.ImportAsync([hdr, subVideo]));
            window.Width = 760; window.Height = 520; vm.WorkspaceSection = 0;
            check(vm.HasSubtitleWarning && !vm.FlowCanStart && vm.ShowSubtitleActions, "glass_subtitle_preflight_has_real_actions_at_minimum_size"); Capture("subtitles-dark-760x520");
            check(window.FindControl<ListBox>("QueueList")!.Bounds.Height >= 60,
                "glass_subtitle_preflight_keeps_readable_queue_at_minimum_size");
            vm.AcceptDropSubtitlesCommand.Execute(null);
            check(!vm.HasSubtitleWarning && vm.ActiveEditor?.DropSubtitles == true, "glass_subtitle_action_updates_clean_inline_editor");
            vm.SelectedFile = vm.Files[0]; vm.WorkspaceSection = 1;
            check(vm.SelectedFile.Media.IsHdr && vm.ActiveEditor?.ToneMapHdr == true && vm.SelectedFile.RowDetail.Contains("HDR"), "glass_hdr_uses_probed_metadata_and_existing_tonemap_policy"); Capture("hdr-dark-760x520");
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme;
                foreach (var section in Enumerable.Range(0, 4)) {
                    var toolsWindow = new ToolsWindow(section) { DataContext = vm, Width = 900, Height = 760 };
                    toolsWindow.Show(); Dispatcher.UIThread.RunJobs();
                    using var frame = toolsWindow.CaptureRenderedFrame()!;
                    frame.Save(Path.Combine(folder, $"tools-{(theme == "Тёмная" ? "dark" : "light")}-{section}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                    check(toolsWindow.FindControl<TabControl>("SettingsTabs")!.SelectedIndex == section, $"glass_tools_{theme}_{section}_functional"); toolsWindow.Close();
                }
            }
        }
        finally { vm.CancelInspectorCommand.Execute(null); window.DataContext = null; vm.ReleaseResources(); }
    }
}
