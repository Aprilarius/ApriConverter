using Apriconverter.Core;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    public bool CanBatchAudio => !released && CanApplyMarked;
    public event Action? BatchAudioRequested;
    [RelayCommand] private void OpenBatchAudio() { if (CanBatchAudio) BatchAudioRequested?.Invoke(); }
    public BatchAudioEditor CreateBatchAudioEditor()
    {
        if (!CanBatchAudio) throw new InvalidOperationException("Отметьте файлы флажками в очереди.");
        return new(this, Files.Where(x => x.IsMarked).ToArray(), new AudioPruneService(processing.ToolsDirectory, CurrentEncodingResources()));
    }
}
