using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class LosslessCutEditor : ObservableObject, IDisposable
{
    private readonly MainViewModel owner;
    private readonly QueueItem item;
    private readonly LosslessCutService service;
    private LosslessCutPlan? plan;
    private long revision;
    private bool disposed;
    public LosslessCutResult? Result { get; private set; }
    public event EventHandler? CloseRequested;
    public string Name => item.Name;
    public string SourcePath => item.Media.Path;
    public string OutputFolder => owner.OutputFolder;
    public string[] Containers { get; } = ["MKV · все дорожки и вложения", "MP4 · совместимые дорожки"];
    [ObservableProperty] private string start;
    [ObservableProperty] private string end;
    [ObservableProperty] private int container;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string message = "Укажите диапазон и найдите ключевые кадры. Экспорт начнётся только после подтверждения.";
    public bool CanAnalyze => !disposed && !IsWorking && owner.IsIdle;
    public bool CanExport => CanAnalyze && plan != null;
    public bool HasResult => Result != null && File.Exists(Result.Path);
    public string PlanLabel => plan == null ? "Фактический диапазон ещё не рассчитан" : $"Будет скопировано ≈ {plan.Start:0.###}–{plan.End:0.###} с · {plan.End - plan.Start:0.###} с";
    public string ResultLabel => Result == null ? "" : $"Сохранено: {Path.GetFileName(Result.Path)} · измеренная длительность {Result.MeasuredDuration:0.###} с";
    public LosslessCutEditor(MainViewModel owner, QueueItem item, LosslessCutService service, string start, string end)
    { this.owner = owner; this.item = item; this.service = service; this.start = start; this.end = end; owner.PropertyChanged += OwnerChanged; }
    private void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsBusy)) Refresh();
        if (e.PropertyName == nameof(MainViewModel.OutputFolder)) { OnPropertyChanged(nameof(OutputFolder)); InvalidatePlan(); }
    }
    private void Refresh() { foreach (var name in new[] { nameof(CanAnalyze), nameof(CanExport), nameof(PlanLabel), nameof(HasResult), nameof(ResultLabel) }) OnPropertyChanged(name); }
    private void InvalidatePlan() { revision++; plan = null; Refresh(); }
    partial void OnStartChanged(string value) => InvalidatePlan();
    partial void OnEndChanged(string value) => InvalidatePlan();
    partial void OnContainerChanged(int value) => InvalidatePlan();
    partial void OnIsWorkingChanged(bool value) => Refresh();
    private static double Parse(string value) => double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
        ? number : throw new ArgumentException("Введите время в секундах числом.");
    [RelayCommand] private Task AnalyzeAsync() => AnalyzeRangeAsync(false);
    [RelayCommand] private Task AnalyzeFullAsync() => AnalyzeRangeAsync(true);
    private async Task AnalyzeRangeAsync(bool full)
    {
        if (!CanAnalyze) return;
        plan = null; IsWorking = true; Message = full ? "Полный анализ видеопотока, до 10 минут. Можно отменить…" : "Быстрый поиск ключевых кадров и проверка дорожек…";
        try {
            var from = Parse(Start); var to = string.IsNullOrWhiteSpace(End) ? (double?)null : Parse(End);
            var inputRevision = revision;
            var container = (LosslessContainer)Container;
            var analyzed = await owner.RunLosslessOperationAsync(token => service.AnalyzeAsync(item.Media.Path, from, to, container, token, fullScan: full));
            if (disposed || inputRevision != revision) { Message = "Диапазон или папка изменились во время анализа. Найдите ключевые кадры ещё раз."; return; }
            plan = analyzed;
            Message = "Проверьте фактические границы ниже. Начало сдвигается к предыдущему ключевому кадру, конец — к следующему. Копирование сохранит кодеки и HDR.";
        } catch (OperationCanceledException) { Message = "Поиск отменён или достиг лимита времени. Файл не создавался. Можно повторить полный анализ либо использовать точную обрезку."; }
        catch (Exception error) when (IsExpected(error)) { Message = error.Message; }
        finally { IsWorking = false; Refresh(); }
    }
    [RelayCommand] private async Task ExportAsync()
    {
        if (!CanExport || plan == null) return;
        var confirmed = plan; IsWorking = true;
        try {
            var progress = new InlineProgress<EncodeProgress>(value => Message = value.Detail);
            Result = await owner.RunLosslessOperationAsync(token => service.ExportAsync(confirmed, owner.OutputFolder, progress, token));
            await owner.RecordLosslessAsync(item, Result); Message = "Готово. Исходник, профиль и результат конвертации сохранены. Возможна небольшая разница длительности контейнера из-за аудиопакетов.";
        } catch (OperationCanceledException) { Message = "Операция отменена. Незавершённый результат не публиковался."; }
        catch (Exception error) when (IsExpected(error)) { Message = error.Message; }
        finally { IsWorking = false; Refresh(); }
    }
    private static bool IsExpected(Exception error) => error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception;
    [RelayCommand] private void Cancel() { if (IsWorking) owner.CancelCommand.Execute(null); }
    [RelayCommand] private void PreviewResult() { if (Result != null && owner.PreviewLossless(item, Result)) CloseRequested?.Invoke(this, EventArgs.Empty); }
    [RelayCommand] private void RevealResult()
    {
        if (!HasResult || Result == null) return;
        try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(Result.Path)!) { UseShellExecute = true }); }
        catch (Exception error) when (IsExpected(error)) { Message = error.Message; }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; owner.PropertyChanged -= OwnerChanged; InvalidatePlan();
    }
}
