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
    [ObservableProperty] private long _sourceBitrateBps;
    [ObservableProperty] private QualityLevel _selectedQualityLevel = QualityLevel.Medium;
    private bool _isApplyingQualityLevel;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private int? _maxThreads;
    [ObservableProperty] private System.Diagnostics.ProcessPriorityClass _processPriority = System.Diagnostics.ProcessPriorityClass.Normal;

    public CompressionSettingsViewModel(HardwareCapabilities hardwareCapabilities, ISettingsStore settingsStore)
    {
        _hardwareCapabilities = hardwareCapabilities;
        _settingsStore = settingsStore;
    }

    partial void OnVideoBitrateKbpsChanged(int value)
    {
        RecalculateEstimate();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnTargetSizeModeChanged(bool value)
    {
        RecalculateEstimate();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }
    partial void OnTargetSizeMbChanged(int value)
    {
        RecalculateEstimate();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }

    partial void OnSelectedQualityLevelChanged(QualityLevel value)
    {
        if (value == QualityLevel.Custom) return;
        _isApplyingQualityLevel = true;
        try
        {
            TargetSizeMode = false;
            (VideoBitrateKbps, AudioBitrateKbps) = value switch
            {
                QualityLevel.Low => (1500, 96),
                QualityLevel.Medium => (4000, 128),
                QualityLevel.High => (8000, 192),
                QualityLevel.Original => (SourceBitrateBps > 0 ? (int)(SourceBitrateBps / 1000) : 4000, 192),
                _ => (VideoBitrateKbps, AudioBitrateKbps)
            };
        }
        finally
        {
            _isApplyingQualityLevel = false;
        }
    }

    public void OnFileProbed(MediaFile mediaFile)
    {
        LastProbedDuration = mediaFile.Duration;
        SourceBitrateBps = mediaFile.BitrateBps;
        if (SelectedQualityLevel == QualityLevel.Original)
            OnSelectedQualityLevelChanged(QualityLevel.Original);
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
        var rawContainer = SourceFormatMapper.MapContainer(mediaFile.FilePath);
        var rawVideoCodec = SourceFormatMapper.MapVideoCodec(mediaFile.VideoCodecName);
        var rawAudioCodec = SourceFormatMapper.MapAudioCodec(mediaFile.AudioCodecName);
        var container = SourceFormatMapper.ReconcileContainer(rawContainer);
        var (videoCodec, audioCodec) = SourceFormatMapper.ReconcileForContainer(container, rawVideoCodec, rawAudioCodec);

        // In target-size mode, each job's bitrate is derived from ITS OWN duration — never the
        // shared VideoBitrateKbps field, which only reflects whichever file was added last (see
        // RecalculateEstimate) and is correct only for the on-screen estimate, not for encoding.
        var videoBitrateKbps = TargetSizeMode && mediaFile.Duration > TimeSpan.Zero
            ? SizeEstimator.CalculateBitrateForTargetSize(mediaFile.Duration, (long)TargetSizeMb * 1024 * 1024, AudioBitrateKbps)
            : VideoBitrateKbps;

        var settings = _settingsStore.Load();
        return new EncodingSettings
        {
            Container = container,
            VideoCodec = videoCodec,
            AudioCodec = audioCodec,
            VideoBitrateKbps = videoBitrateKbps,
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
