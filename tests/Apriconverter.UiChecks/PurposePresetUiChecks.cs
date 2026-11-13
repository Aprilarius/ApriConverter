using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class PurposePresetUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "purpose-ui"); Directory.CreateDirectory(folder);
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        pump(vm.ImportAsync([source])); vm.SelectedFile = vm.Files[0]; vm.EnsureInspector();
        var window = new PresetsWindow { DataContext = vm }; window.Show();
        try {
            var item = vm.Files[0]; vm.PresetName = "Мой профиль"; vm.SaveNewPresetCommand.Execute(null);
            var library = File.ReadAllBytes(Path.Combine(folder, "state", "presets.json"));
            vm.CommitOptions(item, new(vm.OutputFolder, Start: 1, End: 2));
            vm.SelectedPurposePreset = BuiltInPresets.All[0]; vm.LoadPurposePresetCommand.Execute(null);
            check(vm.ActiveEditor!.IsDirty && vm.ActiveEditor.BuildOptions() is { Start: 1, End: 2, AudioBitrateKbps: 128, Resolution: "1280 × 720" } && item.Profile!.Resolution == "Same as source", "purpose_load_changes_draft_only_preserves_trim");
            vm.SelectedPurposePreset = BuiltInPresets.All[1]; vm.LoadPurposePresetCommand.Execute(null);
            check(vm.ActiveEditor.Resolution == "1280 × 720" && vm.PresetMessage.Contains("Сначала"), "purpose_cannot_overwrite_dirty_draft");
            vm.ActiveEditor.CloseCommand.Execute(null); vm.SelectedPurposePreset = BuiltInPresets.All[2]; vm.PurposeTarget = ""; vm.LoadPurposePresetCommand.Execute(null);
            check(!vm.ActiveEditor.IsDirty && vm.PresetMessage.Contains("Введите"), "purpose_size_requires_explicit_input_before_draft_mutation");
            vm.PurposeTarget = "2"; vm.LoadPurposePresetCommand.Execute(null);
            check(vm.ActiveEditor.BuildOptions() is { TargetMegabytes: 2, Start: 1, End: 2 }, "purpose_size_loads_explicit_target");
            vm.ActiveEditor.ApplyCommand.Execute(null);
            check(item.Profile is { TargetMegabytes: 2, AudioBitrateKbps: 128 } && !vm.ActiveEditor!.IsDirty && library.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "state", "presets.json"))), "purpose_apply_does_not_rewrite_user_library");
            vm.PresetName = "На основе встроенного"; vm.SaveNewPresetCommand.Execute(null);
            check(vm.SavedPresets.Count == 2 && vm.SavedPresets.Last().Settings.TargetMegabytes == 2 && BuiltInPresets.All.Count == 3, "purpose_can_save_as_custom_without_mutating_builtins");
            foreach (var theme in new[] { "Тёмная", "Светлая" }) {
                vm.ThemeChoice = theme; window.Width = 620; window.Height = 480;
                window.GetVisualDescendants().OfType<ScrollViewer>().First().Offset = default; Dispatcher.UIThread.RunJobs();
                check(window.FindControl<ComboBox>("PurposePresetBox")!.ItemCount == 3 && window.FindControl<TextBox>("PurposeTargetInput")!.IsVisible, "purpose_compact_controls_" + theme);
                using var frame = window.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, theme == "Тёмная" ? "purpose-dark.png" : "purpose-light.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
        } finally { window.Close(); vm.ReleaseResources(); }
    }
}
