using System.Collections.ObjectModel;
using System.ComponentModel;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class SubtitleTrackItem(SubtitleTrackInfo track) : ObservableObject
{
    public SubtitleTrackInfo Track => track;
    public string DisplayLabel => string.Join(" · ",new[]{"№"+(track.Index+1),track.Language,track.Title,track.Codec.ToUpperInvariant(),track.IsDefault?UiText.T("основная"):"",track.IsForced?UiText.T("принудительная"):""}.Where(x=>x.Length>0));
    public override string ToString() => DisplayLabel;
    [ObservableProperty] private bool isSelected=true;
}

public partial class SubtitleEditor : ObservableObject, IDisposable
{
    private readonly MainViewModel owner;
    private readonly QueueItem item;
    private readonly SubtitleService service;
    private SubtitleEditPlan? plan;
    private long revision;
    private bool disposed;
    private (long Bytes,long Stamp)? loaded;
    private (long,long) Fingerprint() => (new FileInfo(item.Media.Path).Length,File.GetLastWriteTimeUtc(item.Media.Path).Ticks);
    public string Name => item.Name;
    public string SourcePath => item.Media.Path;
    public string OutputFolder => owner.OutputFolder;
    public ObservableCollection<SubtitleTrackItem> Tracks { get; }=[];
    public string[] Containers { get; }=["MKV · сохранить остальные потоки","MP4 · только совместимые потоки"];
    [ObservableProperty] private SubtitleTrackItem? extractionTrack;
    [ObservableProperty] private int container;
    [ObservableProperty] private string externalSrt="";
    [ObservableProperty] private string externalLanguage="und";
    [ObservableProperty] private bool externalDefault;
    [ObservableProperty] private bool allowTextConversion;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string message="Загрузите дорожки, отметьте сохраняемые субтитры или подключите SRT.";
    [ObservableProperty] private string resultPath="";
    public bool CanEdit => !disposed && !IsWorking && owner.IsIdle;
    public bool HasResult => File.Exists(ResultPath);
    partial void OnResultPathChanged(string value)=>OnPropertyChanged(nameof(HasResult));
    [RelayCommand] private void RevealResult(){if(!CanEdit||!HasResult)return;try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(ResultPath)!){UseShellExecute=true});}catch(Exception e)when(Expected(e)){Message=e.Message;}}
    public bool CanSave => CanEdit && plan!=null;
    public bool CanExtract => CanEdit && ExtractionTrack!=null;
    public string Summary => plan==null ? "Состав результата ещё не проверен" : $"Видео и звук копируются; субтитров в результате: {plan.Request.Retained.Count+(plan.Request.ExternalSrt==null?0:1)}";
    public SubtitleEditor(MainViewModel owner,QueueItem item,SubtitleService service)
    { this.owner=owner;this.item=item;this.service=service; container=Path.GetExtension(item.Media.Path).Equals(".mp4",StringComparison.OrdinalIgnoreCase)?1:0;owner.PropertyChanged+=OwnerChanged; }
    private void OwnerChanged(object? sender,PropertyChangedEventArgs e) { if(e.PropertyName==nameof(MainViewModel.OutputFolder)){Invalidate();OnPropertyChanged(nameof(OutputFolder));}if(e.PropertyName==nameof(MainViewModel.IsBusy))Refresh(); }
    private void Refresh(){ OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(CanSave));OnPropertyChanged(nameof(CanExtract));OnPropertyChanged(nameof(Summary)); }
    private void Invalidate(){revision++;plan=null;Refresh();}
    private void TrackChanged(object? sender,PropertyChangedEventArgs e){if(e.PropertyName==nameof(SubtitleTrackItem.IsSelected))Invalidate();}
    partial void OnContainerChanged(int value)=>Invalidate();
    partial void OnExternalSrtChanged(string value)=>Invalidate();
    partial void OnExternalLanguageChanged(string value)=>Invalidate();
    partial void OnExternalDefaultChanged(bool value)=>Invalidate();
    partial void OnAllowTextConversionChanged(bool value)=>Invalidate();
    partial void OnExtractionTrackChanged(SubtitleTrackItem? value)=>Refresh();
    partial void OnIsWorkingChanged(bool value)=>Refresh();
    [RelayCommand] private async Task LoadAsync()
    {
        if(!CanEdit)return;IsWorking=true;plan=null;loaded=null;
        try {
            var fingerprint=Fingerprint();var tracks=await owner.RunLosslessOperationAsync(token=>service.ReadTracksAsync(item.Media.Path,token));
            if(disposed)return;if(fingerprint!=Fingerprint())throw new InvalidOperationException("Исходник изменился во время чтения. Обновите список.");
            foreach(var track in Tracks)track.PropertyChanged-=TrackChanged;Tracks.Clear();
            foreach(var track in tracks){var row=new SubtitleTrackItem(track);row.PropertyChanged+=TrackChanged;Tracks.Add(row);}
            ExtractionTrack=Tracks.FirstOrDefault();loaded=fingerprint;Message="Отметьте сохраняемые дорожки. Снятые отметки исключаются только из нового файла.";
        } catch(OperationCanceledException){Message="Чтение отменено.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{IsWorking=false;Refresh();}
    }
    private void RequireLoaded(){if(loaded==null||loaded!=Fingerprint())throw new InvalidOperationException("Загрузите актуальный список дорожек: исходник мог измениться.");}
    [RelayCommand] private async Task AnalyzeAsync()
    {
        if(!CanEdit)return;IsWorking=true;plan=null;var current=revision;
        try {
            RequireLoaded();var request=new SubtitleEditRequest(Tracks.Where(x=>x.IsSelected).Select(x=>x.Track.Index).ToArray(),(LosslessContainer)Container,string.IsNullOrWhiteSpace(ExternalSrt)?null:ExternalSrt,ExternalLanguage,ExternalDefault,AllowTextConversion);
            var analyzed=await owner.RunLosslessOperationAsync(token=>service.AnalyzeAsync(item.Media.Path,request,token));
            if(disposed||current!=revision)throw new InvalidOperationException("Параметры изменились во время проверки. Проверьте состав ещё раз.");RequireLoaded();plan=analyzed;Message="Состав проверен. Сохранение создаст новый файл и проверит содержимое и синхронизацию дорожек.";
        }catch(OperationCanceledException){Message="Проверка отменена.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{IsWorking=false;Refresh();}
    }
    [RelayCommand] private async Task SaveAsync()
    {
        if(!CanSave||plan==null)return;var confirmed=plan;IsWorking=true;
        try {ResultPath=await owner.RunLosslessOperationAsync(token=>service.ExportAsync(confirmed,owner.OutputFolder,new InlineProgress<EncodeProgress>(p=>Message=p.Detail),token));await owner.RecordSubtitleAsync(item,ResultPath);Message="Готово. Исходник, профиль и результат обычной конвертации сохранены.";}
        catch(OperationCanceledException){Message="Операция отменена. Незавершённый файл не опубликован.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{plan=null;IsWorking=false;Refresh();}
    }
    [RelayCommand] private async Task ExtractAsync()
    {
        if(!CanExtract||ExtractionTrack==null)return;var selected=ExtractionTrack.Track.Index;IsWorking=true;
        try {RequireLoaded();ResultPath=await owner.RunLosslessOperationAsync(token=>service.ExtractAsync(item.Media.Path,selected,owner.OutputFolder,token));await owner.RecordSubtitleAsync(item,ResultPath);Message="Субтитры извлечены в отдельный файл.";}
        catch(OperationCanceledException){Message="Операция отменена. Незавершённый файл не опубликован.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{IsWorking=false;Refresh();}
    }
    [RelayCommand] private void Cancel(){if(IsWorking)owner.CancelCommand.Execute(null);}
    private static bool Expected(Exception e)=>e is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception;
    public void Dispose(){if(disposed)return;disposed=true;owner.PropertyChanged-=OwnerChanged;foreach(var track in Tracks)track.PropertyChanged-=TrackChanged;Invalidate();}
}
