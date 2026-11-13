using System.Text.Json;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    public bool CanLosslessCut => IsIdle && !released && SelectedFile is { Media.IsAudioOnly: false };
    public event Action<QueueItem>? LosslessCutRequested;
    [ObservableProperty] private string losslessPreviewLabel = "";
    partial void OnLosslessPreviewLabelChanged(string value) => OnPropertyChanged(nameof(PreviewTrimSummary));
    [RelayCommand] private void OpenLosslessCut() { if (CanLosslessCut) LosslessCutRequested?.Invoke(SelectedFile!); }
    public LosslessCutEditor CreateLosslessCutEditor(QueueItem item)
    {
        if (released || IsBusy || !Files.Contains(item) || item.Media.IsAudioOnly) throw new InvalidOperationException("Выберите видео в свободной очереди.");
        var options = GetFileOptions(item);
        var start = ActiveEditor?.Item == item ? ActiveEditor.Start : EncodeRules.Number(options.Start);
        var end = ActiveEditor?.Item == item ? ActiveEditor.End : options.End is double finish ? EncodeRules.Number(finish) : "";
        return new(this, item, new LosslessCutService(processing.ToolsDirectory, CurrentEncodingResources()), start, end);
    }
    private EncodingResources CurrentEncodingResources() => CreateResourcePlan(1, true).PerJob;
    internal async Task<T> RunLosslessOperationAsync<T>(Func<CancellationToken, Task<T>> action)
    {
        if (released || IsBusy) throw new InvalidOperationException("Дождитесь завершения текущей операции.");
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); conversion = request; IsBusy = true;
        try { return await action(request.Token); }
        finally { if (ReferenceEquals(conversion, request)) conversion = null; IsBusy = false; }
    }
    internal async Task RecordLosslessAsync(QueueItem item, LosslessCutResult result)
    {
        Status = "Обрезка сохранена: " + result.Path;
        await AppendHistoryAsync([JsonSerializer.SerializeToElement(new { source = item.Media.Path, status = "Обрезка без перекодирования", output = result.Path, error = (string?)null })]);
    }
    internal bool PreviewLossless(QueueItem item, LosslessCutResult result)
    {
        if (released || IsBusy || !Files.Contains(item) || !File.Exists(result.Path)) return false;
        SelectedFile = item; if (SelectedFile != item) return false;
        Preview.SetFiles(item.Media, result.Path, item.SamplePath); Preview.SelectResultCommand.Execute(null);
        LosslessPreviewLabel = $"Без перекодирования · исходный диапазон ≈ {result.Start:0.###}–{result.End:0.###} с · файл {result.MeasuredDuration:0.###} с";
        WorkspaceSection = 2; IsPreviewOpen = true; return true;
    }
}
