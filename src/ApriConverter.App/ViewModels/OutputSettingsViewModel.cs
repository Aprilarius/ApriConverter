using ApriConverter.App.Abstractions;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

public partial class OutputSettingsViewModel : ObservableObject, IJobDefaultsSource
{
    private readonly HardwareCapabilities _hardwareCapabilities;
    private readonly ISettingsStore _settingsStore;
    private bool _isRecalculating;

    /// <summary>Backs the "Output settings" modal (the format-picker dialog from the design
    /// handoff) — opened from the Convert/Queue screen, closed by Cancel or Apply.</summary>
    [ObservableProperty] private bool _isDialogOpen;

    [ObservableProperty] private Preset? _selectedPreset;
    [ObservableProperty] private PresetCategory _selectedPresetCategory = PresetCategory.Quality;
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
    [ObservableProperty] private long _sourceBitrateBps;
    [ObservableProperty] private QualityLevel _selectedQualityLevel = QualityLevel.Medium;
    private bool _isApplyingQualityLevel;

    /// <summary>A general pre-edit planning estimate (source duration × chosen bitrate/preset) —
    /// intentionally does NOT account for any individual job's TrimSegments/SpeedFactor, since
    /// editing happens per-file on a separate screen after a job already exists in the queue.
    /// There is no current UI surface for a job-specific "estimated size after edits" figure;
    /// adding one is a real feature, not a bug fix, and is out of scope here (flagged during
    /// Phase 4's final review, ruled documentation-only).</summary>
    [ObservableProperty] private long _estimatedSizeBytes;

    /// <summary>When true, VideoBitrateKbps is computed from TargetSizeMb instead of being
    /// set directly by the user (the bitrate slider is hidden in the dialog in this mode).</summary>
    [ObservableProperty] private bool _targetSizeMode;
    [ObservableProperty] private int _targetSizeMb = 25;

    [ObservableProperty] private HardwareEncoderKind? _hardwareAccel;
    [ObservableProperty] private int? _maxThreads;
    [ObservableProperty] private System.Diagnostics.ProcessPriorityClass _processPriority = System.Diagnostics.ProcessPriorityClass.Normal;

    public IReadOnlyList<Preset> Presets { get; }

    public IEnumerable<Preset> FilteredPresets => Presets.Where(p => p.Category == SelectedPresetCategory);

    partial void OnSelectedPresetCategoryChanged(PresetCategory value) => OnPropertyChanged(nameof(FilteredPresets));

    public OutputSettingsViewModel(IReadOnlyList<Preset> presets, HardwareCapabilities hardwareCapabilities, ISettingsStore settingsStore)
    {
        Presets = presets;
        _hardwareCapabilities = hardwareCapabilities;
        _settingsStore = settingsStore;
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

    partial void OnVideoBitrateKbpsChanged(int value)
    {
        RecalculateEstimate();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculateEstimate();
    partial void OnSourceDurationChanged(TimeSpan value) => RecalculateEstimate();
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

    partial void OnVideoCodecChanged(VideoCodec value)
    {
        RefreshHardwareAccel();
        OnPropertyChanged(nameof(IsBitrateSliderEnabled));
    }

    /// <summary>False when VideoCodec is Copy — the stream is passed through unre-encoded, so a
    /// bitrate has no effect and the slider in the Output settings dialog is disabled.</summary>
    public bool IsBitrateSliderEnabled => VideoCodec != VideoCodec.Copy;

    /// <summary>Drives the Queue table footer's "GPU acceleration on" indicator, which was
    /// previously hardcoded text always shown regardless of whether GPU acceleration was
    /// actually enabled or even available on this machine.</summary>
    public bool IsHardwareAccelActive => HardwareAccel is not null;

    partial void OnHardwareAccelChanged(HardwareEncoderKind? value) => OnPropertyChanged(nameof(IsHardwareAccelActive));

    private void RecalculateEstimate()
    {
        if (_isRecalculating) return;
        _isRecalculating = true;
        try
        {
            if (TargetSizeMode)
            {
                if (SourceDuration > TimeSpan.Zero)
                    VideoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(SourceDuration, (long)TargetSizeMb * 1024 * 1024, AudioBitrateKbps);
                EstimatedSizeBytes = (long)TargetSizeMb * 1024 * 1024;
            }
            else
            {
                EstimatedSizeBytes = SizeEstimator.EstimateBytes(SourceDuration, VideoBitrateKbps, AudioBitrateKbps);
            }
        }
        finally
        {
            _isRecalculating = false;
        }
    }

    /// <summary>Re-derives HardwareAccel/MaxThreads/ProcessPriority from current settings +
    /// detected capabilities. Call after hardware detection completes at startup, and after
    /// Settings are saved (any of these may have changed).</summary>
    public void RefreshHardwareAccel()
    {
        var settings = _settingsStore.Load();
        HardwareAccel = HardwareAccelSelector.Select(VideoCodec, settings.GpuAcceleration, settings.PreferredHardwareAccel, _hardwareCapabilities.AvailableEncoders);
        MaxThreads = settings.MaxCpuThreads is > 0 ? settings.MaxCpuThreads : null;
        ProcessPriority = Enum.TryParse<System.Diagnostics.ProcessPriorityClass>(settings.ProcessPriority, out var priority)
            ? priority
            : System.Diagnostics.ProcessPriorityClass.Normal;
    }

    /// <summary>Captured when the dialog opens, restored by CancelDialog — otherwise the Cancel
    /// button did nothing but close the dialog, silently keeping every change made while it was
    /// open (Container/VideoCodec/bitrate/target-size/etc. are all live two-way bindings).</summary>
    private DialogSnapshot? _dialogSnapshot;

    private readonly record struct DialogSnapshot(
        Preset? SelectedPreset, ContainerFormat Container, VideoCodec VideoCodec, AudioCodec AudioCodec,
        int? Width, int? Height, double? Fps, string OutputFolder,
        bool TargetSizeMode, int TargetSizeMb, int VideoBitrateKbps, int AudioBitrateKbps,
        QualityLevel SelectedQualityLevel);

    /// <summary>Set by OpenDialogForJob, cleared whenever the dialog closes (Apply or Cancel) —
    /// while set, ApplyDialog raises JobEncodingRequested for this one job instead of leaving the
    /// applied values as the new global default for files added later.</summary>
    private Guid? _targetJobId;

    public event EventHandler<JobEncodingRequestedEventArgs>? JobEncodingRequested;

    [RelayCommand]
    private void OpenDialog()
    {
        _dialogSnapshot = new DialogSnapshot(SelectedPreset, Container, VideoCodec, AudioCodec, Width, Height, Fps, OutputFolder,
            TargetSizeMode, TargetSizeMb, VideoBitrateKbps, AudioBitrateKbps, SelectedQualityLevel);
        IsDialogOpen = true;
    }

    /// <summary>Opens the Output settings dialog seeded from ONE job's own current encoding
    /// (rather than the global defaults) — backs the Convert queue row's clickable format tag.</summary>
    public void OpenDialogForJob(Guid jobId, EncodingSettings currentEncoding)
    {
        _dialogSnapshot = new DialogSnapshot(SelectedPreset, Container, VideoCodec, AudioCodec, Width, Height, Fps, OutputFolder,
            TargetSizeMode, TargetSizeMb, VideoBitrateKbps, AudioBitrateKbps, SelectedQualityLevel);
        _targetJobId = jobId;
        TargetSizeMode = false;
        Container = currentEncoding.Container;
        VideoCodec = currentEncoding.VideoCodec;
        AudioCodec = currentEncoding.AudioCodec;
        Width = currentEncoding.Width;
        Height = currentEncoding.Height;
        Fps = currentEncoding.Fps;
        VideoBitrateKbps = currentEncoding.VideoBitrateKbps;
        AudioBitrateKbps = currentEncoding.AudioBitrateKbps;
        IsDialogOpen = true;
    }

    [RelayCommand]
    private void ApplyDialog()
    {
        if (_targetJobId is Guid jobId)
        {
            JobEncodingRequested?.Invoke(this, new JobEncodingRequestedEventArgs { JobId = jobId, Encoding = ToEncodingSettings() });
            // Restore the snapshot so this job-scoped edit never leaks into the global defaults the
            // NEXT newly-added file would otherwise pick up.
            if (_dialogSnapshot is DialogSnapshot snapshot)
            {
                _isApplyingQualityLevel = true;
                try
                {
                    SelectedPreset = snapshot.SelectedPreset;
                    Container = snapshot.Container;
                    VideoCodec = snapshot.VideoCodec;
                    AudioCodec = snapshot.AudioCodec;
                    Width = snapshot.Width;
                    Height = snapshot.Height;
                    Fps = snapshot.Fps;
                    OutputFolder = snapshot.OutputFolder;
                    TargetSizeMode = snapshot.TargetSizeMode;
                    TargetSizeMb = snapshot.TargetSizeMb;
                    AudioBitrateKbps = snapshot.AudioBitrateKbps;
                    VideoBitrateKbps = snapshot.VideoBitrateKbps;
                    SelectedQualityLevel = snapshot.SelectedQualityLevel;
                }
                finally
                {
                    _isApplyingQualityLevel = false;
                }
            }
            _targetJobId = null;
        }
        _dialogSnapshot = null;
        IsDialogOpen = false;
    }

    [RelayCommand]
    private void CancelDialog()
    {
        if (_dialogSnapshot is DialogSnapshot snapshot)
        {
            _isApplyingQualityLevel = true;
            try
            {
                SelectedPreset = snapshot.SelectedPreset;
                Container = snapshot.Container;
                VideoCodec = snapshot.VideoCodec;
                AudioCodec = snapshot.AudioCodec;
                Width = snapshot.Width;
                Height = snapshot.Height;
                Fps = snapshot.Fps;
                OutputFolder = snapshot.OutputFolder;
                TargetSizeMode = snapshot.TargetSizeMode;
                TargetSizeMb = snapshot.TargetSizeMb;
                AudioBitrateKbps = snapshot.AudioBitrateKbps;
                // Last: TargetSizeMode/TargetSizeMb/AudioBitrateKbps setters above each recompute
                // VideoBitrateKbps via RecalculateEstimate when TargetSizeMode is true, so restoring
                // the exact snapshotted bitrate has to happen after them to win.
                VideoBitrateKbps = snapshot.VideoBitrateKbps;
                SelectedQualityLevel = snapshot.SelectedQualityLevel;
            }
            finally
            {
                _isApplyingQualityLevel = false;
            }
            _dialogSnapshot = null;
        }
        _targetJobId = null;
        IsDialogOpen = false;
    }

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog { InitialDirectory = OutputFolder };
        if (dialog.ShowDialog() == true)
            OutputFolder = dialog.FolderName;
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
        Fps = Fps,
        HardwareAccel = HardwareAccel,
        MaxThreads = MaxThreads,
        ProcessPriority = ProcessPriority
    };

    public void OnFileProbed(MediaFile mediaFile)
    {
        SourceDuration = mediaFile.Duration;
        SourceBitrateBps = mediaFile.BitrateBps;
        if (SelectedQualityLevel == QualityLevel.Original)
            OnSelectedQualityLevelChanged(QualityLevel.Original);
    }

    public EncodingSettings BuildEncodingSettings(MediaFile mediaFile) => ToEncodingSettings();
}

public sealed class JobEncodingRequestedEventArgs : EventArgs
{
    public required Guid JobId { get; init; }
    public required EncodingSettings Encoding { get; init; }
}
