using Apriconverter.Core;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apriconverter.Desktop;

public partial class QueueItem(MediaInfo media) : ObservableObject
{
    public MediaInfo Media { get; } = media;
    public string Name => Media.Name;
    public string Info => $"{Media.Length} · {Media.Size}";
    [ObservableProperty] private string status = "Ожидает";
    [ObservableProperty] private string? resultPath;
    [ObservableProperty] private string? samplePath;
    [ObservableProperty] private double progress;
    [ObservableProperty] private long? resultBytes;
    public EncodeOptions? ResultOptions { get; set; }
    [ObservableProperty] private string? lastError;
    public EncodeOptions? Profile { get; set; }
    public string ProfileLabel => Profile == null ? "Общие параметры" : "Свой профиль";
    [ObservableProperty] private Bitmap? queueThumbnail;
    [ObservableProperty] private string rowFormat = "MP4 · H.264";
    [ObservableProperty] private string rowResult = "По качеству";
    [ObservableProperty] private string rowDetail = "";
    [ObservableProperty] private bool canEdit = true;
    [ObservableProperty] private bool isMarked;
    public string SourceDetails => Media.IsAudioOnly ? Info : $"{Media.Width} × {Media.Height} · {Info}";
    public bool HasQueueThumbnail => QueueThumbnail != null;
    public string SourceIcon => Media.IsAudioOnly ? "audio" : "video";
    internal bool ThumbnailRequested { get; set; }
    partial void OnQueueThumbnailChanged(Bitmap? oldValue, Bitmap? newValue)
    {
        oldValue?.Dispose();
        OnPropertyChanged(nameof(HasQueueThumbnail));
    }
    public bool IsEncoding => Status is "Кодирование" or "Пробный фрагмент";
    public bool IsComplete => Status == "Готово";
    public bool IsError => Status == "Ошибка";
    partial void OnStatusChanged(string value) { OnPropertyChanged(nameof(IsEncoding)); OnPropertyChanged(nameof(IsComplete)); OnPropertyChanged(nameof(IsError)); }
    public void RefreshProfile() => OnPropertyChanged(nameof(ProfileLabel));
}


