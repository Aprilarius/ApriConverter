using System.Collections.ObjectModel;
using System.Text.Json;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    private PresetStore? presetStore;
    public IReadOnlyList<BuiltInPreset> PurposePresets => BuiltInPresets.Extended;
    [ObservableProperty] private BuiltInPreset? selectedPurposePreset = BuiltInPresets.All[0];
    [ObservableProperty] private string purposeTarget = "";
    public bool PurposeNeedsTarget => SelectedPurposePreset?.NeedsTarget == true;
    partial void OnSelectedPurposePresetChanged(BuiltInPreset? value) => OnPropertyChanged(nameof(PurposeNeedsTarget));
    [RelayCommand] private void LoadPurposePreset()
    {
        if (released || IsBusy || ActiveEditor == null || SelectedPurposePreset is not { } selected) return;
        if (HasInspectorChanges) { PresetMessage = "Сначала примените или отмените текущий черновик."; return; }
        try {
            int? target = null;
            if (selected.NeedsTarget) {
                if (!int.TryParse(PurposeTarget, out var size) || size <= 0) throw new ArgumentException("Введите положительный целевой размер в мегабайтах.");
                target = size;
            }
            var settings = selected.Create(target);
            // Validate against the actual file before changing even the draft.
            using var candidate = CreateEditor(ActiveEditor.Item);
            candidate.Start = ActiveEditor.Start; candidate.End = ActiveEditor.End;
            candidate.LoadPreset(settings); _ = candidate.BuildOptions();
            ActiveEditor.LoadPreset(settings);
            PresetMessage = "«" + selected.Name + "» загружен в черновик. Проверьте параметры и нажмите «Применить». Дорожки не исключаются; несовместимые субтитры потребуют явного решения.";
            WorkspaceSection = 1;
        } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { PresetMessage = e.Message; }
    }
    public ObservableCollection<EncodingPreset> SavedPresets { get; } = [];
    [ObservableProperty] private EncodingPreset? selectedPreset;
    [ObservableProperty] private string presetName = "";
    [ObservableProperty] private string presetMessage = "";
    public bool HasPresetMessage => PresetMessage.Length > 0;
    partial void OnPresetMessageChanged(string value) => OnPropertyChanged(nameof(HasPresetMessage));
    [ObservableProperty] private bool isPresetDeletePending;
    public bool HasSavedPresets => SavedPresets.Count > 0;
    public bool HasSelectedPreset => SelectedPreset != null;
    partial void OnSelectedPresetChanged(EncodingPreset? value) { PresetName = value?.Name ?? ""; IsPresetDeletePending = false; OnPropertyChanged(nameof(HasSelectedPreset)); }
    private void InitializePresets()
    {
        presetStore = new PresetStore(Path.Combine(dataFolder, "presets.json"));
        try { foreach (var item in presetStore.Load()) SavedPresets.Add(item); SelectedPreset = SavedPresets.FirstOrDefault(); }
        catch (Exception e) when (IsPresetError(e)) { PresetMessage = "Библиотека не загружена и не будет перезаписана: " + e.Message; }
    }
    private static bool IsPresetError(Exception error) => error is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    private bool SavePresets(IReadOnlyList<EncodingPreset> items, Guid? select)
    {
        try {
            presetStore!.Save(items);
            SavedPresets.Clear(); foreach (var item in items) SavedPresets.Add(item);
            SelectedPreset = SavedPresets.FirstOrDefault(item => item.Id == select);
            OnPropertyChanged(nameof(HasSavedPresets)); IsPresetDeletePending = false; return true;
        } catch (Exception e) when (IsPresetError(e)) { PresetMessage = "Не удалось сохранить пресеты: " + e.Message; return false; }
    }
    [RelayCommand] private void SaveNewPreset()
    {
        if (released || IsBusy || ActiveEditor == null) return;
        try {
            var name = PresetStore.ValidateName(PresetName);
            var item = new EncodingPreset(Guid.NewGuid(), name, PresetSettings.From(ActiveEditor.BuildOptions()));
            if (SavePresets([..SavedPresets, item], item.Id)) PresetMessage = "Пресет сохранён. Диапазон и папка вывода в него не входят.";
        } catch (Exception e) when (IsPresetError(e) || e is InvalidOperationException) { PresetMessage = e.Message; }
    }
    [RelayCommand] private void RenamePreset()
    {
        if (released || IsBusy || SelectedPreset is not { } selected) return;
        try {
            var name = PresetStore.ValidateName(PresetName);
            if (SavePresets(SavedPresets.Select(item => item.Id == selected.Id ? item with { Name = name } : item).ToArray(), selected.Id)) PresetMessage = "Пресет переименован.";
        } catch (Exception e) when (IsPresetError(e)) { PresetMessage = e.Message; }
    }
    [RelayCommand] private void RequestDeletePreset() { if (!released && IsIdle && SelectedPreset != null) IsPresetDeletePending = true; }
    [RelayCommand] private void CancelDeletePreset() => IsPresetDeletePending = false;
    [RelayCommand] private void ConfirmDeletePreset()
    {
        if (released || IsBusy || !IsPresetDeletePending || SelectedPreset is not { } selected) return;
        if (SavePresets(SavedPresets.Where(item => item.Id != selected.Id).ToArray(), null)) PresetMessage = "Пресет удалён. Профили файлов сохранены.";
    }
    [RelayCommand] private void LoadPreset()
    {
        if (released || IsBusy || ActiveEditor == null || SelectedPreset is not { } selected) return;
        if (HasInspectorChanges) { PresetMessage = "Сначала примените или отмените текущий черновик."; return; }
        var encoderAvailable = Encoders.Any(encoder => encoder.Id == selected.Settings.Encoder);
        ActiveEditor.LoadPreset(selected.Settings);
        PresetMessage = "Пресет загружен в черновик текущей области. Проверьте и нажмите «Применить»."
            + (encoderAvailable ? "" : " Сохранённый кодировщик недоступен: выбран CPU.");
        WorkspaceSection = 1;
    }
    public void ExportPresetsTo(string path)
    {
        if (released || IsBusy) return;
        try {
            PresetStore.ExportTo(path, SavedPresets.ToArray());
            PresetMessage = $"Пресеты экспортированы: {SavedPresets.Count}";
        } catch (Exception e) when (IsPresetError(e)) { PresetMessage = e.Message; }
    }
    public void ImportPresetsFrom(string path)
    {
        if (released || IsBusy) return;
        try {
            var imported = PresetStore.ImportFrom(path);
            var existingNames = new HashSet<string>(SavedPresets.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            var merged = SavedPresets.ToList();
            var added = 0;
            foreach (var preset in imported) {
                if (merged.Count >= PresetStore.MaximumCount) break;
                if (!existingNames.Add(preset.Name)) continue;
                merged.Add(preset with { Id = Guid.NewGuid() });
                added++;
            }
            if (added == 0) { PresetMessage = "Новых пресетов для импорта не найдено."; return; }
            if (SavePresets(merged, merged[^1].Id)) PresetMessage = $"Импортировано пресетов: {added}";
        } catch (Exception e) when (IsPresetError(e)) { PresetMessage = e.Message; }
    }
}
