using ApriConverter.App.Abstractions;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

/// <summary>Drives the Compression section's settings — unlike OutputSettingsViewModel, there is
/// no user-facing container/codec/resolution choice: BuildEncodingSettings derives those from
/// each file's own source via SourceFormatMapper. Only bitrate/target-size (and the usual
/// hardware/thread/priority knobs) are shared across every file in this queue.</summary>
public partial class CompressionSettingsViewModel : ObservableObject, IJobDefaultsSource
{
    private readonly HardwareCapabilities _hardwareCapabilities;
    private readonly ISettingsStore _settingsStore;
    private bool _isRecalculating;

    [ObservableProperty] private int _videoBitrateKbps = 4000;
    [ObservableProperty] private int _audioBitrateKbps = 128;
    [ObservableProperty] private bool _targetSizeMode;
    [ObservableProperty] private int _targetSizeMb = 25;
    [ObservableProperty] private long _estimatedSizeBytes;
    [ObservableProperty] private TimeSpan _lastProbedDuration;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private int? _maxThreads;
    [ObservableProperty] private System.Diagnostics.ProcessPriorityClass _processPriority = System.Diagnostics.ProcessPriorityClass.Normal;

    public CompressionSettingsViewModel(HardwareCapabilities hardwareCapabilities, ISettingsStore settingsStore)
    {
        _hardwareCapabilities = hardwareCapabilities;
        _settingsStore = settingsStore;
    }

    partial void OnVideoBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnTargetSizeModeChanged(bool value) => RecalculateEstimate();
    partial void OnTargetSizeMbChanged(int value) => RecalculateEstimate();

    public void OnFileProbed(MediaFile mediaFile)
    {
        LastProbedDuration = mediaFile.Duration;
        RecalculateEstimate();
    }

    private void RecalculateEstimate()
    {
        if (_isRecalculating) return;
        _isRecalculating = true;
        try
        {
            if (TargetSizeMode)
            {
                if (LastProbedDuration > TimeSpan.Zero)
                    VideoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(LastProbedDuration, (long)TargetSizeMb * 1024 * 1024, AudioBitrateKbps);
                EstimatedSizeBytes = (long)TargetSizeMb * 1024 * 1024;
            }
            else
            {
                EstimatedSizeBytes = SizeEstimator.EstimateBytes(LastProbedDuration, VideoBitrateKbps, AudioBitrateKbps);
            }
        }
        finally
        {
            _isRecalculating = false;
        }
    }

    public EncodingSettings BuildEncodingSettings(MediaFile mediaFile)
    {
        var videoCodec = SourceFormatMapper.MapVideoCodec(mediaFile.VideoCodecName);
        var settings = _settingsStore.Load();
        return new EncodingSettings
        {
            Container = SourceFormatMapper.MapContainer(mediaFile.FilePath),
            VideoCodec = videoCodec,
            AudioCodec = SourceFormatMapper.MapAudioCodec(mediaFile.AudioCodecName),
            VideoBitrateKbps = VideoBitrateKbps,
            AudioBitrateKbps = AudioBitrateKbps,
            HardwareAccel = HardwareAccelSelector.Select(videoCodec, settings.GpuAcceleration, settings.PreferredHardwareAccel, _hardwareCapabilities.AvailableEncoders),
            MaxThreads = MaxThreads,
            ProcessPriority = ProcessPriority
        };
    }

    /// <summary>Re-derives MaxThreads/ProcessPriority from AppSettings — call after startup and
    /// after Settings are saved, same trigger points as OutputSettingsViewModel.RefreshHardwareAccel.</summary>
    public void RefreshFromSettings()
    {
        var settings = _settingsStore.Load();
        MaxThreads = settings.MaxCpuThreads is > 0 ? settings.MaxCpuThreads : null;
        ProcessPriority = Enum.TryParse<System.Diagnostics.ProcessPriorityClass>(settings.ProcessPriority, out var priority)
            ? priority
            : System.Diagnostics.ProcessPriorityClass.Normal;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog { InitialDirectory = OutputFolder };
        if (dialog.ShowDialog() == true)
            OutputFolder = dialog.FolderName;
    }
}
