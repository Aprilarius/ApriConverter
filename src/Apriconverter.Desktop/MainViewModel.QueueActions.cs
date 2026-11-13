using System.ComponentModel;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    private readonly HashSet<QueueItem> observedQueueItems = [];
    [ObservableProperty] private bool isMarkingQueue;
    public int MarkedCount => Files.Count(item => item.IsMarked);
    public string MarkedLabel => MarkedCount == 0 ? "Действия" : $"Отмечено: {MarkedCount}";
    public bool CanApplyMarked => IsIdle && !HasInspectorChanges && MarkedCount > 0;
    public bool CanMoveUp => IsIdle && !HasInspectorChanges && SelectedFile != null && Files.IndexOf(SelectedFile) > 0;
    public bool CanMoveDown => IsIdle && !HasInspectorChanges && SelectedFile != null && Files.IndexOf(SelectedFile) < Files.Count - 1;
    public bool CanRetryFailed => IsIdle && !HasInspectorChanges && Files.Any(item => item.IsError);
    private bool CanChangeQueue()
    {
        if (released || IsBusy) return false;
        if (HasInspectorChanges) { Status = InspectorBlockReason; return false; }
        return true;
    }
    private void InitializeQueueActions()
    {
        Files.CollectionChanged += (_, _) => {
            foreach (var item in observedQueueItems.Where(item => !Files.Contains(item)).ToArray()) {
                item.PropertyChanged -= QueueActionItemChanged; observedQueueItems.Remove(item);
            }
            foreach (var item in Files) if (observedQueueItems.Add(item)) item.PropertyChanged += QueueActionItemChanged;
            RefreshQueueActions();
        };
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(IsBusy) or nameof(HasInspectorChanges)) RefreshQueueActions(); };
    }
    private void QueueActionItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QueueItem.IsMarked) or nameof(QueueItem.Status)) RefreshQueueActions();
    }
    private void RefreshQueueActions()
    {
        foreach (var name in new[] { nameof(MarkedCount), nameof(MarkedLabel), nameof(CanRetryFailed), nameof(CanApplyMarked), nameof(CanMoveUp), nameof(CanMoveDown), nameof(CanLosslessCut), nameof(CanBatchAudio) }) OnPropertyChanged(name);
    }
    [RelayCommand] private void ToggleMarking()
    {
        if (released || IsBusy) return;
        IsMarkingQueue = !IsMarkingQueue;
        if (!IsMarkingQueue) foreach (var item in Files) item.IsMarked = false;
    }
    [RelayCommand] private void ToggleAllMarked()
    {
        if (released || IsBusy) return;
        IsMarkingQueue = true;
        var mark = Files.Any(item => !item.IsMarked); foreach (var item in Files) item.IsMarked = mark;
    }
    [RelayCommand] private void MoveFileUp() => MoveSelectedFile(-1);
    [RelayCommand] private void MoveFileDown() => MoveSelectedFile(1);
    private void MoveSelectedFile(int offset)
    {
        if (!CanChangeQueue() || SelectedFile is not { } item) return;
        var index = Files.IndexOf(item); var next = index + offset;
        if (index < 0 || next < 0 || next >= Files.Count) return;
        Files.Move(index, next); SelectedFile = item; SaveQueue();
        Status = "Порядок изменён. Задания запускаются по порядку очереди; параллельные могут завершиться раньше.";
    }
    [RelayCommand] private void RemoveCompleted()
    {
        if (!CanChangeQueue()) return;
        try {
            var options = Options(false);
            var completed = Files.Where(item => !IsPendingExport(item, options)).ToArray();
            foreach (var item in completed) Files.Remove(item);
            if (SelectedFile != null && !Files.Contains(SelectedFile)) SelectedFile = Files.FirstOrDefault();
            SaveQueue(); Status = $"Из списка убрано готовых файлов: {completed.Length}. Файлы на диске сохранены.";
        } catch (ArgumentException e) { Status = e.Message; }
    }
    [RelayCommand] private async Task RetryFailedAsync()
    {
        if (!CanChangeQueue()) return;
        var failed = Files.Where(item => item.IsError).ToArray();
        if (failed.Length == 0) { Status = "В очереди нет заданий с ошибкой."; return; }
        try {
            var validation = ValidateExportQueue(failed);
            if (validation.Length > 0) { Status = validation; return; }
            await RunAsync(failed, Options(false));
        } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Status = e.Message; }
    }
    [RelayCommand] private void ApplyOptionsToMarked()
    {
        if (!CanChangeQueue()) return;
        var marked = Files.Where(item => item.IsMarked).ToArray();
        if (marked.Length == 0) { Status = "Отметьте файлы флажками в очереди."; return; }
        try {
            var settings = PresetSettings.From(GetFileOptions(InspectorIsCommon ? null : SelectedFile));
            var changes = new List<(QueueItem Item, EncodeOptions Options)>();
            foreach (var item in marked) {
                using var validator = new FileOptionsEditor(this, item, settings.ApplyTo(GetFileOptions(item)));
                try { changes.Add((item, validator.BuildOptions())); }
                catch (ArgumentException e) { throw new ArgumentException(item.Name + ": " + e.Message); }
            }
            foreach (var (item, options) in changes) { item.Profile = options; item.RefreshProfile(); }
            RefreshInspector(); RefreshSizes(); RefreshFlow(); SaveQueue();
            Status = $"Параметры текущей области применены к {changes.Count} файлам. Диапазоны каждого файла сохранены.";
        } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Status = "Параметры не применены: " + e.Message; }
    }
}
