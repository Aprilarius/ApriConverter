using System.Text.Json;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;
public partial class MainViewModel
{
    public event Action<QueueItem>? SubtitleBurnRequested;
    [RelayCommand] private void OpenSubtitleBurn(){if(CanLosslessCut)SubtitleBurnRequested?.Invoke(SelectedFile!);}
    public SubtitleBurnEditor CreateSubtitleBurnEditor(QueueItem item)
    {
        if(released||IsBusy||!Files.Contains(item)||item.Media.IsAudioOnly)throw new InvalidOperationException("Выберите видео в свободной очереди.");
        return new(this,item,new SubtitleBurnService(processing,CurrentEncodingResources()));
    }
    internal bool PreviewSubtitleBurn(QueueItem item,string path,bool sample=true)
    {
        if(released||IsBusy||!Files.Contains(item)||!File.Exists(path))return false;
        SelectedFile=item;if(SelectedFile!=item)return false;
        Preview.SetFiles(item.Media,sample?item.ResultPath:path,sample?path:item.SamplePath);if(sample)Preview.SelectSampleCommand.Execute(null);else Preview.SelectResultCommand.Execute(null);
        LosslessPreviewLabel=sample?"Проба наложения субтитров · перекодировано на CPU":"Наложение субтитров · перекодировано на CPU";WorkspaceSection=2;IsPreviewOpen=true;return true;
    }
    public event Action<QueueItem>? SubtitleRequested;
    [RelayCommand] private void OpenSubtitles(){if(CanLosslessCut)SubtitleRequested?.Invoke(SelectedFile!);}
    public SubtitleEditor CreateSubtitleEditor(QueueItem item)
    {
        if(released||IsBusy||!Files.Contains(item)||item.Media.IsAudioOnly)throw new InvalidOperationException("Выберите видео в свободной очереди.");
        return new(this,item,new SubtitleService(processing.ToolsDirectory,CurrentEncodingResources()));
    }
    internal async Task RecordSubtitleAsync(QueueItem item,string path)
    {
        Status="Субтитры сохранены";
        await AppendHistoryAsync([JsonSerializer.SerializeToElement(new{source=item.Media.Path,status="Редактирование субтитров",output=path,error=(string?)null})]);
    }
}
