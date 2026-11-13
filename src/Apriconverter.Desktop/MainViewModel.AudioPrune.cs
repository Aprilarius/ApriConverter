using System.Text.Json;
using Apriconverter.Core;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    public event Action<QueueItem>? AudioPruneRequested;
    [RelayCommand] private void OpenAudioPrune() { if (CanLosslessCut) AudioPruneRequested?.Invoke(SelectedFile!); }
    public AudioPruneEditor CreateAudioPruneEditor(QueueItem item)
    {
        if (released || IsBusy || !Files.Contains(item) || item.Media.IsAudioOnly) throw new InvalidOperationException("Выберите видео в свободной очереди.");
        return new(this, item, new AudioPruneService(processing.ToolsDirectory, CurrentEncodingResources()));
    }
    internal async Task RecordAudioPruneAsync(QueueItem item, AudioPruneResult result)
    {
        Status = "Аудиодорожки сохранены: " + result.Path;
        await AppendHistoryAsync([JsonSerializer.SerializeToElement(new { source = item.Media.Path, status = "Удаление аудиодорожек без перекодирования", output = result.Path, error = (string?)null })]);
    }
}
