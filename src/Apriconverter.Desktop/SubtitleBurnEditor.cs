using System.ComponentModel;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;
public sealed record SubtitleBurnSummary(SubtitleBurnPlan? Plan)
{
    public string DisplayLabel => Plan is not {} plan ? UiText.T("Состав результата ещё не проверен") : string.Format(System.Globalization.CultureInfo.CurrentCulture,
        UiText.T("Наложение SRT · CPU · {0} · {1} · {2}–{3} с"),
        UiText.T(UnifiedMediaEngine.Formats[plan.Options.Format]),UiText.T(OptionLabelConverter.RussianLabel(plan.Options.Resolution)??plan.Options.Resolution),
        plan.Options.Start.ToString("0.###"), (plan.Options.Start+EncodeRules.Duration(plan.Source,plan.Options)).ToString("0.###"));
}

public partial class SubtitleBurnEditor : ObservableObject, IDisposable
{
    private readonly MainViewModel owner;private readonly QueueItem item;private readonly SubtitleBurnService service;
    private SubtitleBurnPlan? plan;private EncodeOptions? applied;private long revision;private bool disposed;
    public event EventHandler? CloseRequested;
    public string Name=>item.Name;
    public string SourcePath=>item.Media.Path;
    public string OutputFolder=>owner.OutputFolder;
    [ObservableProperty] private string externalSrt="";
    [ObservableProperty] private bool excludeEmbedded;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string message="Текст станет частью изображения. Используются применённые параметры файла; черновик сначала примените или отмените.";
    [ObservableProperty] private string resultPath="";
    [ObservableProperty] private string samplePath="";
    public bool CanEdit=>!disposed&&!IsWorking&&owner.IsIdle;
    public bool CanAnalyze=>CanEdit&&!string.IsNullOrWhiteSpace(ExternalSrt)&&owner.ActiveEditor?.IsDirty!=true;
    public bool CanSave => CanAnalyze && plan != null && TryGetFileOptions(out var current) && applied == current;
    public bool HasResult=>CanEdit&&File.Exists(ResultPath);
    partial void OnResultPathChanged(string value)=>Refresh();
    [RelayCommand] private void PreviewResult(){if(HasResult&&owner.PreviewSubtitleBurn(item,ResultPath,false))CloseRequested?.Invoke(this,EventArgs.Empty);}
    public bool CanPreview=>CanEdit&&File.Exists(SamplePath);
    public SubtitleBurnSummary Summary=>new(plan);
    public SubtitleBurnEditor(MainViewModel owner,QueueItem item,SubtitleBurnService service){this.owner=owner;this.item=item;this.service=service;owner.PropertyChanged+=Changed;}
    private void Changed(object? sender,PropertyChangedEventArgs e){if(e.PropertyName==nameof(MainViewModel.OutputFolder)){Invalidate();OnPropertyChanged(nameof(OutputFolder));}Refresh();}
    private void Refresh(){foreach(var n in new[]{nameof(CanEdit),nameof(CanAnalyze),nameof(CanSave),nameof(CanPreview),nameof(HasResult),nameof(Summary)})OnPropertyChanged(n);}
    private void Invalidate(){revision++;plan=null;applied=null;SamplePath="";Refresh();}
    partial void OnExternalSrtChanged(string value)=>Invalidate();partial void OnExcludeEmbeddedChanged(bool value)=>Invalidate();partial void OnIsWorkingChanged(bool value)=>Refresh();partial void OnSamplePathChanged(string value)=>Refresh();
    private bool TryGetFileOptions(out EncodeOptions? options)
    {
        try { options = owner.GetFileOptions(item); return true; }
        catch (ArgumentException) { options = null; return false; }
    }
    private EncodeOptions Options(bool sample){var options=owner.GetFileOptions(item);return options with{Sample=sample,DropSubtitles=options.DropSubtitles||ExcludeEmbedded};}
    [RelayCommand] private async Task AnalyzeAsync()
    {
        if(!CanAnalyze)return;plan=null;applied=null;var current=revision;IsWorking=true;
        try{var original=owner.GetFileOptions(item);var options=Options(false);var result=await owner.RunLosslessOperationAsync(token=>service.AnalyzeAsync(item.Media.Path,ExternalSrt,options,token));if(disposed||current!=revision||original!=owner.GetFileOptions(item))throw new InvalidOperationException("Параметры изменились во время проверки. Проверьте состав ещё раз.");plan=result;applied=original;Message="Проверьте пробу перед сохранением. Видео будет перекодировано, исходник и обычный профиль сохранятся.";}
        catch(OperationCanceledException){Message="Проверка отменена.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{IsWorking=false;Refresh();}
    }
    [RelayCommand] private async Task SampleAsync()
    {
        if(!CanAnalyze)return;var srt=ExternalSrt;IsWorking=true;
        try{var options=Options(true);SamplePath=await owner.RunLosslessOperationAsync(async token=>{var preview=await service.AnalyzeAsync(item.Media.Path,srt,options,token);return await service.ExportAsync(preview,owner.OutputFolder,new InlineProgress<EncodeProgress>(p=>Message=p.Detail),token);});Message="Проба наложения готова. Откройте её и проверьте текст, положение и время.";}
        catch(OperationCanceledException){Message="Операция отменена. Незавершённый файл не опубликован.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{IsWorking=false;Refresh();}
    }
    [RelayCommand] private async Task SaveAsync()
    {
        if(!CanSave||plan==null)return;var confirmed=plan;IsWorking=true;
        try{ResultPath=await owner.RunLosslessOperationAsync(token=>service.ExportAsync(confirmed,owner.OutputFolder,new InlineProgress<EncodeProgress>(p=>Message=p.Detail),token));await owner.RecordSubtitleAsync(item,ResultPath);Message="Готово. Исходник, профиль и результат обычной конвертации сохранены.";}
        catch(OperationCanceledException){Message="Операция отменена. Незавершённый файл не опубликован.";}catch(Exception e)when(Expected(e)){Message=e.Message;}finally{Invalidate();IsWorking=false;Refresh();}
    }
    [RelayCommand] private void PreviewSample(){if(CanPreview&&owner.PreviewSubtitleBurn(item,SamplePath))CloseRequested?.Invoke(this,EventArgs.Empty);}
    [RelayCommand] private void Cancel(){if(IsWorking)owner.CancelCommand.Execute(null);}
    private static bool Expected(Exception e)=>e is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception;
    public void Dispose(){if(disposed)return;disposed=true;owner.PropertyChanged-=Changed;Invalidate();}
}
