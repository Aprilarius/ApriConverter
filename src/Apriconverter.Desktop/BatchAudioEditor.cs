using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

/// <summary>A separate, transient operation. It never applies settings to EncodeOptions or queue profiles.</summary>
public partial class BatchAudioEditor : ObservableObject, IDisposable
{
    private readonly MainViewModel owner;
    private readonly AudioPruneService service;
    private bool disposed;
    private long revision;
    private bool confirmed;
    public ObservableCollection<BatchAudioRow> Rows { get; } = [];
    public string[] Modes { get; } = ["Выбранные языки", "Оставить весь звук", "Удалить весь звук"];
    public string OutputFolder => owner.OutputFolder;
    [ObservableProperty] private int mode;
    [ObservableProperty] private bool rulesExpanded = true;
    public string RuleSummary => Mode == 0 ? $"Языки: {Languages} · основной: {(string.IsNullOrWhiteSpace(PrimaryLanguage) ? "—" : PrimaryLanguage)}" : Modes[Math.Clamp(Mode, 0, 2)];
    [ObservableProperty] private string languages = "ru, en";
    [ObservableProperty] private string primaryLanguage = "";
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string message = "Выберите языки, загрузите дорожки и проверьте каждый файл.";
    public bool CanEdit => !disposed && !IsWorking && owner.IsIdle;
    public bool CanSave => CanEdit && confirmed && Rows.Any(x => x.Plan != null && !x.Completed && !x.Excluded);
    public BatchAudioEditor(MainViewModel owner, IEnumerable<QueueItem> items, AudioPruneService service)
    {
        this.owner = owner; this.service = service;
        foreach (var item in items) { var row = new BatchAudioRow(item); row.Edited += Invalidate; Rows.Add(row); }
        owner.PropertyChanged += OwnerChanged;
    }
    private void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.OutputFolder)) { OnPropertyChanged(nameof(OutputFolder)); Invalidate(); }
        if (e.PropertyName == nameof(MainViewModel.IsBusy)) Refresh();
    }
    private void Refresh() { OnPropertyChanged(nameof(CanEdit)); OnPropertyChanged(nameof(CanSave)); }
    private void Invalidate()
    {
        revision++; confirmed = false;
        foreach (var row in Rows) { row.Plan = null; if (!row.Completed) { row.Selection = null; row.Summary = "Состав результата ещё не проверен"; row.State = ""; row.Estimate = ""; } }
        OnPropertyChanged(nameof(RuleSummary)); Refresh();
    }
    partial void OnModeChanged(int value) => Invalidate();
    partial void OnLanguagesChanged(string value) => Invalidate();
    partial void OnPrimaryLanguageChanged(string value) => Invalidate();
    partial void OnIsWorkingChanged(bool value) => Refresh();
    private static (long Bytes, long Stamp) Fingerprint(BatchAudioRow row) => (new FileInfo(row.Item.Media.Path).Length, File.GetLastWriteTimeUtc(row.Item.Media.Path).Ticks);
    private bool StillPresent(BatchAudioRow row) => owner.Files.Contains(row.Item);
    private AudioLanguageRule Rule()
    {
        if (Mode == 1) return new(AudioRuleMode.All);
        if (Mode == 2) return new(AudioRuleMode.Silent);
        if (Mode != 0 || Languages.Length > 512 || PrimaryLanguage.Length > 32) throw new ArgumentException("Проверьте языковые коды.");
        return new(AudioRuleMode.Languages, Languages.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            string.IsNullOrWhiteSpace(PrimaryLanguage) ? null : PrimaryLanguage.Trim());
    }
    [RelayCommand] private async Task LoadAsync()
    {
        if (!CanEdit) return; Invalidate(); IsWorking = true;
        try {
            await owner.RunLosslessOperationAsync(async token => {
                foreach (var row in Rows.Where(x => !x.Completed && !x.Excluded)) {
                    token.ThrowIfCancellationRequested();
                    try {
                        if (!StillPresent(row)) throw new InvalidOperationException("Файл уже убран из очереди.");
                        row.ClearLoaded();
                        if (row.Item.Media.IsAudioOnly) throw new InvalidOperationException("Выберите видео в свободной очереди.");
                        var before = Fingerprint(row);
                        var tracks = await service.ReadTracksAsync(row.Item.Media.Path, token);
                        if (disposed) return false;
                        if (before != Fingerprint(row)) throw new InvalidOperationException("Исходник изменился во время чтения. Обновите список.");
                        row.SetTracks(tracks, before); row.State = "Дорожки загружены. Проверьте правило.";
                    } catch (Exception error) when (Expected(error)) { row.State = error.Message; }
                }
                return true;
            });
            RulesExpanded = false; Message = "Дорожки загружены. Разрешите проблемы и проверьте состав.";
        } catch (OperationCanceledException) { Message = "Чтение отменено."; }
        catch (Exception error) when (Expected(error)) { Message = error.Message; }
        finally { IsWorking = false; }
    }
    [RelayCommand] private async Task AnalyzeAsync()
    {
        if (!CanEdit) return; Invalidate(); IsWorking = true;
        try {
            var rule = Rule(); var version = revision;
            var plans = new List<(BatchAudioRow Row, AudioPrunePlan Plan)>(); var problems = false;
            await owner.RunLosslessOperationAsync(async token => {
                foreach (var row in Rows.Where(x => !x.Completed)) {
                    token.ThrowIfCancellationRequested(); if (row.Excluded) { row.State = "Исключён из операции"; continue; }
                    try {
                        if (!StillPresent(row) || row.Metadata == null || row.Fingerprint != Fingerprint(row)) throw new InvalidOperationException("Загрузите актуальный список дорожек: исходник мог измениться.");
                        var effective = row.KeepAll ? new AudioLanguageRule(AudioRuleMode.All) : row.UseManual ? row.ManualRule() : rule;
                        if (row.Metadata.Count == 0 || effective.Mode == AudioRuleMode.All && effective.PrimaryIndex == null && effective.PrimaryLanguage == null) {
                            row.Selection = new ResolvedAudioRule(Array.AsReadOnly(row.Metadata.Select(x => x.Index).ToArray()), row.Metadata.Count(x => x.IsDefault) == 1 ? row.Metadata.Single(x => x.IsDefault).Index : null, AudioRuleIssue.None);
                            row.Summary = "Нет изменений · новый файл не создаётся"; row.State = ""; continue;
                        }
                        var selection = AudioLanguageResolver.Resolve(row.Metadata, effective); row.Selection = selection;
                        if (!selection.IsValid) throw new InvalidOperationException(IssueText(selection.Issue));
                        var removed = row.Metadata.Where(x => !selection.Selected.Contains(x.Index)).Select(x => x.Index + 1).ToArray();
                        if (removed.Length == 0) {
                            // AudioPrune only removes streams; it cannot perform a default-flag-only remux.
                            if (row.Metadata.Count(x => x.IsDefault) != 1 || !row.Metadata.Any(x => x.IsDefault && x.Index == selection.Primary)) throw new InvalidOperationException("Смена основной без удаления пока не поддерживается. Выберите дорожки для удаления или оставьте весь звук.");
                            row.Summary = "Нет изменений · новый файл не создаётся"; row.State = ""; continue;
                        }
                        row.Summary = selection.Selected.Count == 0 ? "Видео без аудиодорожек · без перекодирования" : $"Оставить №{Numbers(selection.Selected)} · основная №{selection.Primary + 1} · удалить №{string.Join(", ", removed)}";
                        var container = Path.GetExtension(row.Item.Media.Path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ? LosslessContainer.Mp4 : LosslessContainer.Mkv;
                        var plan = await service.AnalyzeAsync(row.Item.Media.Path, selection.Selected, effective.Mode == AudioRuleMode.Silent, selection.Primary, container, token);
                        if (disposed) return false;
                        if (row.Fingerprint != Fingerprint(row)) throw new InvalidOperationException("Исходник изменился. Обновите список дорожек.");
                        row.Estimate = plan.EstimatedBytes is long bytes ? $"{plan.Source.Size} → ≈ {MediaInfo.FormatBytes(bytes)} · предварительный прогноз" : "Предварительный прогноз недоступен · размер станет известен после сохранения";
                        plans.Add((row, plan)); row.State = "Готов к сохранению нового файла";
                    } catch (Exception error) when (Expected(error)) { row.State = error.Message; problems = true; }
                }
                return true;
            });
            if (disposed || version != revision) { Message = "Параметры изменились во время проверки. Проверьте состав ещё раз."; return; }
            if (problems) { Message = "Есть нерешённые проблемы. Исправьте выбор или явно исключите файлы; группа не применена."; return; }
            foreach (var (row, plan) in plans) row.Plan = plan;
            confirmed = true;
            Message = plans.Count == 0 ? "Нет изменений · новый файл не создаётся" : "Состав группы проверен. Сохранение создаст отдельные файлы без перекодирования.";
        } catch (OperationCanceledException) { Message = "Проверка отменена. Частичные результаты не применены."; }
        catch (Exception error) when (Expected(error)) { Message = error.Message; }
        finally { IsWorking = false; Refresh(); }
    }
    [RelayCommand] private async Task SaveAsync()
    {
        if (!CanSave) return;
        var confirmedRows = Rows.Where(x => x.Plan != null && !x.Completed && !x.Excluded).Select(x => (Row: x, Plan: x.Plan!)).ToArray();
        var folder = owner.OutputFolder; confirmed = false; IsWorking = true;
        try {
            await owner.RunLosslessOperationAsync(async token => {
                // Revalidate the entire group before writing any output. Export also guards each source under a read lock.
                foreach (var (row, plan) in confirmedRows) if (!StillPresent(row) || row.Fingerprint != Fingerprint(row)) throw new InvalidOperationException("Исходник изменился. Повторите выбор дорожек.");
                foreach (var (row, plan) in confirmedRows) {
                    token.ThrowIfCancellationRequested();
                    try {
                        row.State = "Копирование видео и выбранных дорожек без перекодирования…";
                        var result = await service.ExportAsync(plan, folder, new InlineProgress<EncodeProgress>(value => row.State = value.Detail), token);
                        row.ResultPath = result.Path; row.State = "Готово. Исходник сохранён.";
                        await owner.RecordAudioPruneAsync(row.Item, result);
                    } catch (Exception error) when (Expected(error)) { row.State = error.Message; }
                }
                return true;
            });
            Message = "Обработка группы завершена. Проверьте результаты по каждому файлу.";
        } catch (OperationCanceledException) { Message = "Операция отменена. Готовые файлы сохранены; остальные не запускались."; }
        catch (Exception error) when (Expected(error)) { Message = error.Message; }
        finally { foreach (var row in Rows) row.Plan = null; IsWorking = false; Refresh(); }
    }
    internal static string IssueText(AudioRuleIssue issue) => issue switch {
        AudioRuleIssue.UnknownLanguage => "Есть дорожки без известного языка. Выберите звук вручную или явно оставьте весь звук.",
        AudioRuleIssue.MissingLanguage => "Запрошенный язык отсутствует. Выберите звук вручную, оставьте весь звук или исключите файл.",
        AudioRuleIssue.AmbiguousPrimary => "Основная дорожка неоднозначна. Выберите её вручную.",
        AudioRuleIssue.EmptySelection => "Выберите хотя бы одну дорожку или явно включите режим без звука.",
        AudioRuleIssue.MissingTrack => "Проверьте номера аудиодорожек.",
        _ => "Проверьте языковые коды."
    };
    private static string Numbers(IEnumerable<int> indices) => string.Join(", ", indices.Select(x => (x + 1).ToString(CultureInfo.InvariantCulture)));
    private static bool Expected(Exception error) => error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception;
    [RelayCommand] private void Cancel() { if (IsWorking) owner.CancelCommand.Execute(null); }
    public void Dispose() { if (disposed) return; disposed = true; owner.PropertyChanged -= OwnerChanged; foreach (var row in Rows) row.Detach(); Invalidate(); }
}
