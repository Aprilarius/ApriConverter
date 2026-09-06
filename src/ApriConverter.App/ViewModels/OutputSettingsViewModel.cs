using ApriConverter.Core;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ApriConverter.App.ViewModels;

public partial class OutputSettingsViewModel : ObservableObject
{
    [ObservableProperty] private Preset? _selectedPreset;
    [ObservableProperty] private int _videoBitrateKbps = 4000;
    [ObservableProperty] private int _audioBitrateKbps = 128;
    [ObservableProperty] private ContainerFormat _container = ContainerFormat.Mp4;
    [ObservableProperty] private VideoCodec _videoCodec = VideoCodec.H264;
    [ObservableProperty] private AudioCodec _audioCodec = AudioCodec.Aac;
    [ObservableProperty] private int? _width;
    [ObservableProperty] private int? _height;
    [ObservableProperty] private double? _fps;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private TimeSpan _sourceDuration;
    [ObservableProperty] private long _estimatedSizeBytes;

    public IReadOnlyList<Preset> Presets { get; }

    public OutputSettingsViewModel(IReadOnlyList<Preset> presets)
    {
        Presets = presets;
    }

    partial void OnSelectedPresetChanged(Preset? value)
    {
        if (value is null) return;
        Container = value.Settings.Container;
        VideoCodec = value.Settings.VideoCodec;
        AudioCodec = value.Settings.AudioCodec;
        Width = value.Settings.Width;
        Height = value.Settings.Height;
        VideoBitrateKbps = value.Settings.VideoBitrateKbps;
        AudioBitrateKbps = value.Settings.AudioBitrateKbps;
        Fps = value.Settings.Fps;
    }

    partial void OnVideoBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnSourceDurationChanged(TimeSpan value) => RecalculateEstimate();

    private void RecalculateEstimate()
    {
        EstimatedSizeBytes = SizeEstimator.EstimateBytes(SourceDuration, VideoBitrateKbps, AudioBitrateKbps);
    }

    public EncodingSettings ToEncodingSettings() => new()
    {
        Container = Container,
        VideoCodec = VideoCodec,
        AudioCodec = AudioCodec,
        Width = Width,
        Height = Height,
        VideoBitrateKbps = VideoBitrateKbps,
        AudioBitrateKbps = AudioBitrateKbps,
        Fps = Fps
    };
}
