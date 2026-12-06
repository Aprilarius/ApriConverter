using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class PruneTrackItem(PruneAudioTrack track) : ObservableObject
{
    public int Index => track.Index;
    public string Label => track.Label;
    public string DisplayLabel => string.Join(" · ", new[] { $"№{track.Index + 1}", track.Language.Length == 0 ? UiText.T("язык не указан") : track.Language,
        track.Title, track.Codec.ToUpperInvariant(), track.Channels > 0 ? UiText.T($"{track.Channels} кан.") : "", track.IsDefault ? UiText.T("основная") : "" }.Where(part => part.Length > 0));
    [ObservableProperty] private bool isSelected = true;
    public override string ToString() => Label;
}

public partial class AudioPruneEditor : ObservableObject, IDisposable
{
    private readonly MainViewModel owner;
    private readonly QueueItem item;
    private readonly AudioPruneService service;
    private AudioPrunePlan? plan;
    private long inputRevision;
    private bool disposed;
    private (long Bytes, long Stamp)? loadedFingerprint;
    private (long Bytes, long Stamp) Fingerprint() => (new FileInfo(item.Media.Path).Length, File.GetLastWriteTimeUtc(item.Media.Path).Ticks);
    public AudioPruneResult? Result { get; private set; }
    public string Name => item.Name;
    public string SourcePath => item.Media.Path;
    public string OutputFolder => owner.OutputFolder;
    public string[] Containers { get; } = ["MKV · сохранить остальные потоки", "MP4 · только совместимые потоки"];
    public ObservableCollection<PruneTrackItem> Tracks { get; } = [];
    public ObservableCollection<PruneTrackItem> PrimaryTracks { get; } = [];
    [ObservableProperty] private PruneTrackItem? primaryTrack;
    [ObservableProperty] private bool noAudio;
    [ObservableProperty] private int container;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string message = "Загрузите дорожки. Исходник и обычный профиль останутся без изменений.";
    public bool CanEdit => !disposed && !IsWorking && owner.IsIdle;
    public bool CanSelectTracks => CanEdit && !NoAudio;
    public bool CanSave => CanEdit && plan != null;
    public bool HasResult => Result != null && File.Exists(Result.Path);
    public string Summary => plan == null ? HasResult ? "Результат сохранён · для повторного сохранения проверьте состав" : "Состав результата ещё не проверен" : plan.SelectedAudio.Count == 0 ? "Видео без аудиодорожек · без перекодирования"
        : "Оставить аудио №" + string.Join(", ", plan.SelectedAudio.Select(index => index + 1)) + " · основная №" + (plan.PrimaryAudio + 1) + " · остальные удалить";
    public string SizeLabel => plan != null
        ? plan.EstimatedBytes is long bytes ? $"{plan.Source.Size} → ≈ {MediaInfo.FormatBytes(bytes)} · предварительный прогноз" : "Предварительный прогноз недоступен · размер станет известен после сохранения"
        : Result is { } result ? $"Последний результат: {MediaInfo.FormatBytes(result.SourceBytes)} → {MediaInfo.FormatBytes(result.ResultBytes)} · фактически {(result.ResultBytes < result.SourceBytes ? "меньше на " + MediaInfo.FormatBytes(result.SourceBytes - result.ResultBytes) : "размер не уменьшился")}" : "Размер станет известен после сохранения";
    public AudioPruneEditor(MainViewModel owner, QueueItem item, AudioPruneService service)
    { this.owner = owner; this.item = item; this.service = service; container = Path.GetExtension(item.Media.Path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ? 1 : 0; owner.PropertyChanged += OwnerChanged; }
    private void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsBusy)) Refresh();
        if (e.PropertyName == nameof(MainViewModel.OutputFolder)) { OnPropertyChanged(nameof(OutputFolder)); Invalidate(); }
    }
    private void Refresh() { foreach (var name in new[] { nameof(CanEdit), nameof(CanSelectTracks), nameof(CanSave), nameof(Summary), nameof(SizeLabel), nameof(HasResult) }) OnPropertyChanged(name); }
    private void Invalidate() { inputRevision++; plan = null; Refresh(); }
    private void TrackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (disposed || e.PropertyName != nameof(PruneTrackItem.IsSelected) || sender is not PruneTrackItem row || !Tracks.Contains(row)) return;
        var primary = PrimaryTrack;
        PrimaryTracks.Clear();
        foreach (var selected in Tracks.Where(track => track.IsSelected)) PrimaryTracks.Add(selected);
        PrimaryTrack = primary?.IsSelected == true ? primary : PrimaryTracks.FirstOrDefault();
        Invalidate();
    }
    partial void OnNoAudioChanged(bool value) => Invalidate();
    partial void OnContainerChanged(int value) => Invalidate();
    partial void OnPrimaryTrackChanged(PruneTrackItem? value) => Invalidate();
    partial void OnIsWorkingChanged(bool value) => Refresh();
    [RelayCommand] private async Task LoadAsync()
    {
        if (!CanEdit) return; IsWorking = true; plan = null;
        try {
            var before = Fingerprint(); loadedFingerprint = null;
            var tracks = await owner.RunLosslessOperationAsync(token => service.ReadTracksAsync(item.Media.Path, token));
            if (disposed) return;
            if (before != Fingerprint()) throw new InvalidOperationException("Исходник изменился во время чтения. Обновите список.");
            loadedFingerprint = before;
            foreach (var row in Tracks) row.PropertyChanged -= TrackChanged;
            Tracks.Clear(); PrimaryTracks.Clear();
            foreach (var track in tracks) {
                var row = new PruneTrackItem(track); Tracks.Add(row); PrimaryTracks.Add(row);
                row.PropertyChanged += TrackChanged;
            }
            PrimaryTrack = Tracks.FirstOrDefault(row => tracks.First(track => track.Index == row.Index).IsDefault) ?? Tracks.FirstOrDefault();
            Message = tracks.Count == 0 ? "В файле нет аудиодорожек." : "Снимите отметки с лишних дорожек, выберите основную и проверьте состав. Ничего не удаляется из исходника.";
        } catch (OperationCanceledException) { Message = "Чтение отменено."; }
        catch (Exception error) when (Expected(error)) { Message = error.Message; }
        finally { IsWorking = false; Refresh(); }
    }
    [RelayCommand] private async Task AnalyzeAsync()
    {
        if (!CanEdit) return; IsWorking = true; plan = null;
        try {
            if (loadedFingerprint == null || loadedFingerprint != Fingerprint()) throw new InvalidOperationException("Загрузите актуальный список дорожек: исходник мог измениться.");
            var selected = NoAudio ? [] : Tracks.Where(track => track.IsSelected).Select(track => track.Index).ToArray();
            var revision = inputRevision;
            var silent = NoAudio;
            var primary = silent ? null : PrimaryTrack?.Index;
            var container = (LosslessContainer)Container;
            var analyzed = await owner.RunLosslessOperationAsync(token => service.AnalyzeAsync(item.Media.Path, selected, silent, primary, container, token));
            if (disposed || revision != inputRevision) { Message = "Параметры изменились во время проверки. Проверьте состав ещё раз."; return; }
            plan = analyzed;
            if (loadedFingerprint != Fingerprint()) { plan = null; throw new InvalidOperationException("Исходник изменился. Обновите список дорожек."); }
            Message = "Проверьте состав ниже. Видео, оставшийся звук, совместимые субтитры, обложки/вложения и главы копируются. Проверка содержимого прочитает файлы целиком; потребуется место для нового файла.";
        } catch (OperationCanceledException) { Message = "Проверка отменена."; }
        catch (Exception error) when (Expected(error)) { Message = error.Message; }
        finally { IsWorking = false; Refresh(); }
    }
    [RelayCommand] private async Task SaveAsync()
    {
        if (!CanSave || plan == null) return; var confirmed = plan; IsWorking = true;
        try {
            Result = await owner.RunLosslessOperationAsync(token => service.ExportAsync(confirmed, owner.OutputFolder, new InlineProgress<EncodeProgress>(progress => Message = progress.Detail), token));
            await owner.RecordAudioPruneAsync(item, Result); Message = "Готово. Исходник, профиль и результат обычной конвертации сохранены.";
        } catch (OperationCanceledException) { Message = "Операция отменена. Незавершённый файл не опубликован."; }
        catch (Exception error) when (Expected(error)) { Message = error.Message; }
        finally { IsWorking = false; plan = null; Refresh(); }
    }
    private static bool Expected(Exception error) => error is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception;
    [RelayCommand] private void Cancel() { if (IsWorking) owner.CancelCommand.Execute(null); }
    [RelayCommand] private void RevealResult() { if (HasResult && Result != null) try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(Result.Path)!) { UseShellExecute = true }); } catch (Exception error) when (Expected(error)) { Message = error.Message; } }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        owner.PropertyChanged -= OwnerChanged;
        foreach (var row in Tracks) row.PropertyChanged -= TrackChanged;
        Invalidate();
    }
}
