using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class LocalizationUiChecks
{
    public static void Run(Action<bool, string> check, Action<Task> pump, string tools, string root, string source)
    {
        var folder = Path.Combine(root, "localization"); Directory.CreateDirectory(folder);
        var culture = CultureInfo.CurrentCulture;
        var vm = new MainViewModel(tools, Path.Combine(folder, "state")) { OutputFolder = Path.Combine(folder, "exports") };
        var window = new MainWindow { DataContext = vm, Width = 760, Height = 520 };
        var settings = new ToolsWindow { DataContext = vm, Width = 680, Height = 480 };
        window.Show(); settings.Show(); Drain();
        var preferences = new LanguagePreferences(Path.Combine(folder, "preferences"));
        var assembly = typeof(UiText).Assembly;
        using var catalog = JsonDocument.Parse(assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(x => x.EndsWith(".Assets.Localization.messages.json", StringComparison.Ordinal)))!);
        var entries = catalog.RootElement.EnumerateArray().ToArray();
        string Slots(string value) => string.Join(",", Regex.Matches(value, @"\{\d+\}").Select(x => x.Value).Order());
        check(entries.Length >= 772 && entries.Select(x => x.GetProperty("source").GetString()).Distinct().Count() == entries.Length,
            "localization_catalog_has_unique_complete_source_keys");
        check(UiText.Sources.Select(UiText.ResourceKey).Distinct().Count() == entries.Length, "localization_resource_keys_have_no_collisions");
        try {
            pump(vm.ImportAsync([source])); var item = vm.Files.Single();
            var editor = vm.ActiveEditor!; editor.End = "1"; editor.Quality = 24;
            var draft = editor.Quality; var profile = item.Profile; var format = vm.SelectedFormat;
            var button = settings.FindControl<ComboBox>("InterfaceLanguageBox")!;
            var rawTitle = "Готово · Сжатие → Тёмная: Светлая";
            var metadata = new AudioTrackInfo(0, "aac", "rus", rawTitle, 2, "stereo");
            foreach (var language in UiText.Languages) {
                var code = language.Code;
                button.SelectedItem = language; Drain();
                check(UiText.Current.LanguageCode == code && new LanguagePreferences(Path.Combine(folder, "state")).Load() == code, "localization_live_selector_and_persistence_" + code);
                if (code != "ru") check(entries.All(x => {
                    var sourceText = x.GetProperty("source").GetString()!; var target = x.GetProperty(code).GetString()!;
                    return !string.IsNullOrWhiteSpace(target) && !Regex.IsMatch(target, "[А-Яа-яЁё]") && Slots(sourceText) == Slots(target);
                }), "localization_complete_translations_and_placeholders_" + code);
                if (code != "ru") check(new[] { vm.Status, vm.ResourceSummary, vm.WorkspaceEncoderLabel, vm.FlowSummary,
                    "Добавлено файлов: 3. Выберите результат и запустите подборку.", "Выбор: CPU · совместимый режим" }
                    .All(value => !Regex.IsMatch(UiText.T(value), "[А-Яа-яЁё]")), "localization_dynamic_sentences_and_nested_tokens_" + code);
                check(CultureInfo.CurrentCulture.Name == culture.Name && editor.Quality == draft && item.Profile == profile && vm.SelectedFormat == format && ReferenceEquals(vm.ActiveEditor, editor), "localization_preserves_culture_options_and_dirty_draft_" + code);
                check(LocalizedDisplayConverter.Display(new AudioTrackChoice(0, "unused") { Metadata = metadata }).Contains(rawTitle, StringComparison.Ordinal), "localization_preserves_user_track_title_" + code);
                check(UiText.T("Неверный выбор аудиодорожек.").Length > 0 && UiText.T("C:\\Тёмная\\Готово.mkv") == "C:\\Тёмная\\Готово.mkv", "localization_preserves_unknown_paths_" + code);
                preferences.Save(code); check(preferences.Load() == code, "localization_preferences_roundtrip_" + code);
                using (var audio = new AudioPruneEditor(vm, item, new AudioPruneService(tools)))
                using (var cut = new LosslessCutEditor(vm, item, new LosslessCutService(tools), "0", "1")) {
                    pump(audio.LoadCommand.ExecuteAsync(null)); pump(audio.AnalyzeCommand.ExecuteAsync(null));
                    pump(cut.AnalyzeCommand.ExecuteAsync(null));
                    foreach (var dialog in new Window[] {
                        new AudioPruneWindow { DataContext = audio }, new LosslessCutWindow { DataContext = cut }, new PresetsWindow { DataContext = vm }
                    }) {
                        dialog.Width = 620; dialog.Height = 480; dialog.Show(); Drain();
                        var untranslated = dialog.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && Regex.IsMatch(x.Text ?? "", "[А-Яа-яЁё]")).Select(x => x.Text).ToArray();
                        if (code != "ru") check(untranslated.Length == 0, "localization_dialog_" + dialog.GetType().Name + "_" + code + string.Join(" / ", untranslated));
                        Capture(dialog, $"{dialog.GetType().Name}-{code}-620x480.png"); dialog.Close();
                    }
                }
                foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light }) {
                    Application.Current!.RequestedThemeVariant = theme; Drain();
                    var run = window.FindControl<Button>("RunQueueButton")!;
                    var point = run.TranslatePoint(new Point(run.Bounds.Width, run.Bounds.Height), window);
                    check(point is { } p && p.X <= 761 && p.Y <= 521 && run.IsEffectivelyVisible, "localization_primary_action_fits_" + code + "_" + theme);
                    Capture(window, $"main-{code}-{theme}-760x520.png");
                    Capture(settings, $"settings-{code}-{theme}-680x480.png");
                }
                var languageCaption = UiText.T("Язык интерфейса");
                check(settings.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == languageCaption), "localization_static_resources_update_live_" + code);
                if (code != "ru") {
                    for (var section = 0; section < 3; section++) {
                        vm.WorkspaceSection = section; Drain();
                        var untranslated = window.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && Regex.IsMatch(x.Text ?? "", "[А-Яа-яЁё]")).Select(x => x.Text).ToArray();
                        check(untranslated.Length == 0, "localization_workspace_" + section + "_has_no_untranslated_text_" + code + string.Join(" / ", untranslated));
                        Capture(window, $"section-{section}-{code}-760x520.png");
                    }
                    vm.WorkspaceSection = 0;
                    for (var tab = 0; tab < 4; tab++) {
                        settings.FindControl<TabControl>("SettingsTabs")!.SelectedIndex = tab; Drain();
                        var untranslated = settings.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && Regex.IsMatch(x.Text ?? "", "[А-Яа-яЁё]")).Select(x => x.Text).ToArray();
                        check(untranslated.Length == 0, "localization_settings_" + tab + "_has_no_untranslated_text_" + code + string.Join(" / ", untranslated));
                        Capture(settings, $"settings-tab-{tab}-{code}-680x480.png");
                    }
                    settings.FindControl<TabControl>("SettingsTabs")!.SelectedIndex = 0;
                }
                var face = new Typeface(window.FontFamily).GlyphTypeface;
                check("ƏəĞğİıŞşÇçÖöÜüÄäẞßÈèÉéÀàЖж".All(c => face.CharacterToGlyphMap.TryGetGlyph(c, out var glyph) && glyph != 0), "localization_embedded_font_glyphs_" + code);
            }
            foreach (var bad in new[] { "{", "{\"Schema\":99,\"Language\":\"de\"}", new string('x', 4097) }) {
                var path = Path.Combine(folder, "preferences", "language.json"); File.WriteAllText(path, bad);
                check(preferences.Load() == "ru", "localization_invalid_preferences_safe_fallback_" + bad.Length);
                bool rejected = false; try { preferences.Save("en"); } catch (IOException) { rejected = true; }
                check(rejected && File.ReadAllText(path) == bad && !Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Any(), "localization_invalid_preferences_not_overwritten_" + bad.Length);
            }
            UiText.Current.SetLanguage("unknown"); check(UiText.Current.LanguageCode == "ru", "localization_unsupported_language_falls_back");
        } finally { UiText.Current.SetLanguage("ru"); settings.Close(); window.Close(); vm.ReleaseResources(); CultureInfo.CurrentCulture = culture; }
        void Capture(Window target, string name) { Drain(); using var frame = target.CaptureRenderedFrame()!; frame.Save(Path.Combine(folder, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }
    }
    private static void Drain() { for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(15); } }
}
