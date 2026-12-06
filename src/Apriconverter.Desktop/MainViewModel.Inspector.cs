using System.ComponentModel;
using System.Diagnostics;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    private bool inspectorCommon, changingInspectorSelection;
    private QueueItem? inspectorSelection, pendingInspectorSelection;
    private bool? pendingInspectorScope;
    private bool pendingInspectorExit;
    [ObservableProperty] private int workspaceSection;
    [ObservableProperty] private bool isNarrowWorkspace;
    public string[] WorkspaceSections { get; } = ["Файлы", "Параметры", "Просмотр"];
    [ObservableProperty] private bool hasPendingInspectorAction;
    public bool InspectorIsCommon => inspectorCommon || SelectedFile == null;
    public bool InspectorIsFile => !InspectorIsCommon;
    public bool HasInspectorChanges => ActiveEditor?.IsDirty == true;
    public string InspectorBlockReason => HasInspectorChanges ? "Примените или отмените изменения параметров перед запуском." : FlowValidationError;
    public bool HasInspectorBlockReason => InspectorBlockReason.Length > 0;
    public bool HasWorkspaceStatus => Status.Length > 0 && Status != InspectorBlockReason;
    public bool HasInspectorResult => InspectorIsFile && SelectedFile is { } item && File.Exists(item.ResultPath);
    public bool ShowWideAddBar => HasQueue && !IsNarrowWorkspace;
    partial void OnIsNarrowWorkspaceChanged(bool value) => OnPropertyChanged(nameof(ShowWideAddBar));
    public string WorkspaceEncoderLabel {
        get {
            try {
                var options = GetFileOptions(SelectedFile);
                if (options.StreamCopy) return "Без перекодирования";
                if (options.PreserveHdr10 && !UnifiedMediaEngine.IsAudioFormat(options.Format)) return "HDR10 · 10-bit · CPU";
                if (UnifiedMediaEngine.IsAudioFormat(options.Format)) return "Аудио · CPU";
                var extended = EncodeRules.UsesExtendedPipeline(options);
                var resolved = ResolveRuntimeEncoder(options);
                if (!extended && options.TargetMegabytes != null && resolved.Encoder == "libx264") return "CPU · два прохода";
                return "Выбор: " + (Encoders.FirstOrDefault(e => e.Id == options.Encoder)?.Label ?? options.Encoder);
            } catch (ArgumentException) { return "Проверьте параметры"; }
        }
    }
    public string PreviewTrimSummary => (Preview.IsResult || Preview.IsSample) && LosslessPreviewLabel.Length > 0 ? LosslessPreviewLabel
        : InspectorIsCommon ? "Диапазон выбранного файла — в разделе «Этот файл»" : "Экспорт: " + (ActiveEditor?.TrimSummary ?? "выберите файл") + (HasInspectorChanges ? " · черновик" : "");
    public bool CanTrimSelectedFile => IsIdle && SelectedFile != null && !SelectedFile.Media.IsAudioOnly && GetFileOptions(SelectedFile).Format != 1;
    public string WindowOpacityLabel => $"Непрозрачность окна: {WindowOpacity * 100:0}% · диапазон 75–100%";
    [RelayCommand] private void RevealInspectorResult()
    {
        if (SelectedFile?.ResultPath is not { } path || !MediaEngine.IsSafeMediaPath(path) || !File.Exists(path)) return;
        try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(path)!) { UseShellExecute = true }); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { Status = e.Message; }
    }
    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasWorkspaceStatus));
    public event EventHandler? InspectorCloseApproved;
    public string InspectorResultDescription {
        get {
            if (InspectorIsCommon) return "Общие параметры · для файлов без своего профиля";
            if (SelectedFile is not { } item || !File.Exists(item.ResultPath)) return "Фактический результат появится после обработки";
            try {
                var options = ActiveEditor?.BuildOptions();
                var current = options != null && EncodeRules.SameResultOptions(item.ResultOptions, options, item.Media);
                return (current ? "Фактический размер: " : "Предыдущий результат: ") + (item.ResultBytes is long bytes ? MediaInfo.FormatBytes(bytes) : "файл сохранён")
                    + (current ? "" : " · нужен повторный экспорт");
            } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return "Предыдущий результат не соответствует черновику"; }
        }
    }
    public void EnsureInspector() { if (ActiveEditor == null) RefreshInspector(); }
    private void RefreshInspector()
    {
        if (released) return;
        if (ActiveEditor is { } previous) { previous.PropertyChanged -= InspectorChanged; previous.CloseRequested -= InspectorClosed; previous.Dispose(); }
        inspectorSelection = SelectedFile;
        try {
            ActiveEditor = CreateEditor(InspectorIsCommon ? null : SelectedFile);
            ActiveEditor.IsInline = true;
            ActiveEditor.PropertyChanged += InspectorChanged;
            ActiveEditor.CloseRequested += InspectorClosed;
        } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { ActiveEditor = null; Status = e.Message; }
        UpdateInspectorPresentation();
    }
    private void RefreshCleanInspector() { if (ActiveEditor != null && !HasInspectorChanges) RefreshInspector(); }
    private void InspectorClosed(object? sender, EventArgs e) { if (ReferenceEquals(sender, ActiveEditor)) RefreshInspector(); }
    private void InspectorChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(FileOptionsEditor.IsDirty) or nameof(FileOptionsEditor.Error) or nameof(FileOptionsEditor.TrimSummary)) UpdateInspectorPresentation(); }
    private void UpdateInspectorPresentation()
    {
        foreach (var name in new[] { nameof(InspectorIsCommon), nameof(InspectorIsFile), nameof(HasInspectorChanges), nameof(InspectorBlockReason), nameof(HasInspectorBlockReason), nameof(FlowCanStart), nameof(InspectorResultDescription), nameof(HasWorkspaceStatus), nameof(HasInspectorResult), nameof(WorkspaceEncoderLabel), nameof(PreviewTrimSummary), nameof(CanTrimSelectedFile) }) OnPropertyChanged(name);
    }
    private bool AcceptInspectorSelection(QueueItem? next)
    {
        if (changingInspectorSelection) return true;
        if (HasInspectorChanges && !ReferenceEquals(next, inspectorSelection) && (inspectorSelection == null || Files.Contains(inspectorSelection))) {
            pendingInspectorSelection = next; pendingInspectorScope = inspectorCommon; HasPendingInspectorAction = true;
            changingInspectorSelection = true;
            try { SelectedFile = inspectorSelection; } finally { changingInspectorSelection = false; }
            return false;
        }
        inspectorSelection = next; RefreshInspector(); return true;
    }
    public void ShowFileInspector(QueueItem? item) { WorkspaceSection = 1; RequestInspector(item ?? SelectedFile, item == null); }
    private void RequestInspector(QueueItem? item, bool common)
    {
        if (IsBusy) return;
        // Re-entering the active scope is navigation, not a request to discard its draft.
        if (ActiveEditor != null && common == InspectorIsCommon && ReferenceEquals(item, SelectedFile)) return;
        if (HasInspectorChanges && (common != InspectorIsCommon || !ReferenceEquals(item, SelectedFile))) {
            pendingInspectorSelection = item; pendingInspectorScope = common; HasPendingInspectorAction = true; return;
        }
        inspectorCommon = common;
        changingInspectorSelection = true;
        try { SelectedFile = item; } finally { changingInspectorSelection = false; }
        RefreshInspector();
    }
    [RelayCommand] private void InspectFile() => RequestInspector(SelectedFile, false);
    [RelayCommand] private void InspectDefaults() => RequestInspector(SelectedFile, true);
    [RelayCommand] private void CancelInspector() { RefreshInspector(); ClearPendingInspector(); }
    [RelayCommand] private void ApplyPendingInspector()
    {
        var editor = ActiveEditor;
        if (editor == null || IsBusy) return;
        editor.ApplyCommand.Execute(null);
        if (!editor.HasError) FinishPendingInspector();
    }
    [RelayCommand] private void DiscardPendingInspector() { if (IsBusy) return; RefreshInspector(); FinishPendingInspector(); }
    [RelayCommand] private void StayInInspector() => ClearPendingInspector();
    private void FinishPendingInspector()
    {
        var exit = pendingInspectorExit; var item = pendingInspectorSelection; var scope = pendingInspectorScope;
        ClearPendingInspector();
        if (exit) { InspectorCloseApproved?.Invoke(this, EventArgs.Empty); return; }
        if (scope != null) RequestInspector(item, scope.Value);
    }
    private void ClearPendingInspector() { HasPendingInspectorAction = false; pendingInspectorSelection = null; pendingInspectorScope = null; pendingInspectorExit = false; }
    public void RequestInspectorClose() { pendingInspectorExit = true; HasPendingInspectorAction = true; }
    private void DisposeInspector()
    {
        if (ActiveEditor is { } editor) { editor.PropertyChanged -= InspectorChanged; editor.CloseRequested -= InspectorClosed; editor.Dispose(); }
        ActiveEditor = null;
    }
}
