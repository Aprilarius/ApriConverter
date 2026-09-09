using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ApriConverter.App.ViewModels;

/// <summary>Backs the "Редактировать" screen for one queued file. Constructed on demand by
/// MainViewModel.OpenEditor (not DI-registered — mirrors SettingsViewModel/BenchmarkViewModel's
/// manual-construction pattern) and discarded once the user leaves the screen.</summary>
public partial class EditViewModel : ObservableObject
{
    private const double PreviewDisplayWidth = 480.0;
    private const double WatermarkBadgeWidth = 40.0;
    private const double WatermarkBadgeHeight = 28.0;
    private const double WatermarkMarginDisplayPx = 8.0;

    private readonly IThumbnailService _thumbnailService;
    private readonly Action<EditSettings?> _onSave;
    private readonly Action<EncodingSettings> _onEncodingChange;
    private readonly Action _onCancel;
    private readonly EncodingSettings _encoding;
    private bool _isRecalculatingEstimatedSize;

    public Guid JobId { get; }
    public MediaFile Source { get; }

    [ObservableProperty] private string? _previewImagePath;
    [ObservableProperty] private bool _isLoadingPreview;

    public ObservableCollection<TrimSegmentViewModel> TrimSegments { get; } = new();
    private readonly Dictionary<TrimSegmentViewModel, PropertyChangedEventHandler> _segmentHandlers = new();
    [ObservableProperty] private double _speedFactor = 1.0;

    [ObservableProperty] private bool _cropEnabled;
    [ObservableProperty] private int _cropX;
    [ObservableProperty] private int _cropY;
    [ObservableProperty] private int _cropWidth;
    [ObservableProperty] private int _cropHeight;

    [ObservableProperty] private bool _watermarkEnabled;
    [ObservableProperty] private string? _watermarkImagePath;
    [ObservableProperty] private WatermarkPosition _watermarkPosition = WatermarkPosition.BottomRight;
    [ObservableProperty] private double _watermarkScalePercent = 15;
    [ObservableProperty] private double _watermarkOpacityPercent = 100;

    [ObservableProperty] private bool _subtitlesEnabled;
    [ObservableProperty] private string? _subtitleFilePath;

    public int AudioTrackCount { get; }
    [ObservableProperty] private int? _audioTrackIndex;
    [ObservableProperty] private bool _muteAudio;
    [ObservableProperty] private string? _replacementAudioPath;

    [ObservableProperty] private double _brightnessPercent;
    [ObservableProperty] private double _contrastPercent;
    [ObservableProperty] private double _saturationPercent;
    [ObservableProperty] private RotationDegrees _rotation = RotationDegrees.None;
    [ObservableProperty] private bool _flipHorizontal;
    [ObservableProperty] private bool _flipVertical;

    [ObservableProperty] private int _videoBitrateKbps;
    [ObservableProperty] private bool _targetSizeMode;
    [ObservableProperty] private int _targetSizeMb = 25;
    [ObservableProperty] private long _estimatedSizeBytes;
    [ObservableProperty] private QualityLevel _selectedQualityLevel = QualityLevel.Medium;
    private bool _isApplyingQualityLevel;

    /// <summary>False when this job's VideoCodec is Copy — the stream is passed through
    /// unre-encoded, so a bitrate has no effect and the Compression sliders are disabled.</summary>
    public bool IsBitrateSliderEnabled => _encoding.VideoCodec != VideoCodec.Copy;

    public bool CanSave => TrimSegments.All(s => s.Start < s.End);

    public bool HasTrimSegments => TrimSegments.Count > 0;

    public bool CanAddSegment => TrimSegments.Count == 0 || TrimSegments[^1].End < Source.Duration;

    public bool HasSpeedChange => Math.Abs(SpeedFactor - 1.0) > 0.001;

    public bool CropExceedsSourceBounds => CropEnabled &&
        (CropX < 0 || CropY < 0 || CropX + CropWidth > Source.Width || CropY + CropHeight > Source.Height);

    public IReadOnlyList<int?> AudioTrackOptions =>
        Enumerable.Range(0, Math.Max(AudioTrackCount, 1)).Select(i => (int?)i).Prepend(null).ToList();

    public bool HasMultipleAudioTracks => AudioTrackCount > 1;

    public string AudioTrackCountLabel => string.Format(Resources.Strings.Edit_AudioTracksFoundFormat, AudioTrackCount);
    public string SpeedLabel => string.Format(Resources.Strings.Edit_SpeedFormat, SpeedFactor);

    public double PreviewDisplayHeight => Source.Width > 0 ? PreviewDisplayWidth * Source.Height / Source.Width : 270.0;
    private double DisplayScale => Source.Width > 0 ? PreviewDisplayWidth / Source.Width : 1.0;

    public double CropOverlayLeft => CropX * DisplayScale;
    public double CropOverlayTop => CropY * DisplayScale;
    public double CropOverlayWidth => CropWidth * DisplayScale;
    public double CropOverlayHeight => CropHeight * DisplayScale;

    public double WatermarkOverlayLeft => WatermarkPosition switch
    {
        WatermarkPosition.TopLeft or WatermarkPosition.BottomLeft => WatermarkMarginDisplayPx,
        WatermarkPosition.TopRight or WatermarkPosition.BottomRight => PreviewDisplayWidth - WatermarkBadgeWidth - WatermarkMarginDisplayPx,
        WatermarkPosition.Center => (PreviewDisplayWidth - WatermarkBadgeWidth) / 2.0,
        _ => 0
    };

    public double WatermarkOverlayTop => WatermarkPosition switch
    {
        WatermarkPosition.TopLeft or WatermarkPosition.TopRight => WatermarkMarginDisplayPx,
        WatermarkPosition.BottomLeft or WatermarkPosition.BottomRight => PreviewDisplayHeight - WatermarkBadgeHeight - WatermarkMarginDisplayPx,
        WatermarkPosition.Center => (PreviewDisplayHeight - WatermarkBadgeHeight) / 2.0,
        _ => 0
    };

    private void RaiseCanSaveChanged()
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanAddSegment));
        SaveCommand.NotifyCanExecuteChanged();
        AddSegmentCommand.NotifyCanExecuteChanged();
        RecalculateEstimatedSize();
    }

    partial void OnSpeedFactorChanged(double value)
    {
        OnPropertyChanged(nameof(HasSpeedChange));
        OnPropertyChanged(nameof(SpeedLabel));
        RecalculateEstimatedSize();
    }

    partial void OnVideoBitrateKbpsChanged(int value)
    {
        RecalculateEstimatedSize();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }
    partial void OnTargetSizeModeChanged(bool value)
    {
        RecalculateEstimatedSize();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }
    partial void OnTargetSizeMbChanged(int value)
    {
        RecalculateEstimatedSize();
        if (!_isApplyingQualityLevel) SelectedQualityLevel = QualityLevel.Custom;
    }

    partial void OnSelectedQualityLevelChanged(QualityLevel value)
    {
        if (value == QualityLevel.Custom) return;
        _isApplyingQualityLevel = true;
        try
        {
            TargetSizeMode = false;
            VideoBitrateKbps = value switch
            {
                QualityLevel.Low => 1500,
                QualityLevel.Medium => 4000,
                QualityLevel.High => 8000,
                QualityLevel.Original => Source.BitrateBps > 0 ? (int)(Source.BitrateBps / 1000) : 4000,
                _ => VideoBitrateKbps
            };
        }
        finally
        {
            _isApplyingQualityLevel = false;
        }
    }

    /// <summary>Recomputes EstimatedSizeBytes (and, in target-size mode, VideoBitrateKbps) using
    /// the REAL post-edit duration — EditSettings.EffectiveOutputDuration accounts for
    /// TrimSegments/SpeedFactor, unlike the raw source duration the Output settings dialog's
    /// (necessarily pre-edit) estimate uses.</summary>
    private void RecalculateEstimatedSize()
    {
        if (_isRecalculatingEstimatedSize) return;
        _isRecalculatingEstimatedSize = true;
        try
        {
            var duration = (BuildEditSettings() ?? new EditSettings()).EffectiveOutputDuration(Source.Duration);
            if (TargetSizeMode)
            {
                if (duration > TimeSpan.Zero)
                    VideoBitrateKbps = SizeEstimator.CalculateBitrateForTargetSize(duration, (long)TargetSizeMb * 1024 * 1024, _encoding.AudioBitrateKbps);
                EstimatedSizeBytes = (long)TargetSizeMb * 1024 * 1024;
            }
            else
            {
                EstimatedSizeBytes = SizeEstimator.EstimateBytes(duration, VideoBitrateKbps, _encoding.AudioBitrateKbps);
            }
        }
        finally
        {
            _isRecalculatingEstimatedSize = false;
        }
    }

    partial void OnCropXChanged(int value) => RaiseCropOverlayChanged();
    partial void OnCropYChanged(int value) => RaiseCropOverlayChanged();
    partial void OnCropWidthChanged(int value) => RaiseCropOverlayChanged();
    partial void OnCropHeightChanged(int value) => RaiseCropOverlayChanged();

    partial void OnWatermarkPositionChanged(WatermarkPosition value)
    {
        OnPropertyChanged(nameof(WatermarkOverlayLeft));
        OnPropertyChanged(nameof(WatermarkOverlayTop));
    }

    private void RaiseCropOverlayChanged()
    {
        OnPropertyChanged(nameof(CropOverlayLeft));
        OnPropertyChanged(nameof(CropOverlayTop));
        OnPropertyChanged(nameof(CropOverlayWidth));
        OnPropertyChanged(nameof(CropOverlayHeight));
        OnPropertyChanged(nameof(CropExceedsSourceBounds));
    }

    partial void OnCropEnabledChanged(bool value) => OnPropertyChanged(nameof(CropExceedsSourceBounds));

    /// <summary>encoding/onEncodingChange back the Compression section (VideoBitrateKbps
    /// override + live size estimate). Both are optional/trailing so every pre-existing call
    /// site — none of which cared about compression — keeps compiling unchanged; a caller that
    /// omits `encoding` gets EncodingSettings' bare defaults (H264/AAC, 4000/128 kbps) purely as
    /// a starting point for the sliders, and an omitted onEncodingChange is a no-op.</summary>
    public EditViewModel(Guid jobId, MediaFile source, EditSettings? initialEdit, IThumbnailService thumbnailService,
        Action<EditSettings?> onSave, Action onCancel, EncodingSettings? encoding = null, Action<EncodingSettings>? onEncodingChange = null)
    {
        JobId = jobId;
        Source = source;
        AudioTrackCount = source.AudioTrackCount;
        _encoding = encoding ?? new EncodingSettings { Container = ContainerFormat.Mp4, VideoCodec = VideoCodec.H264, AudioCodec = AudioCodec.Aac, VideoBitrateKbps = 4000, AudioBitrateKbps = 128 };
        _thumbnailService = thumbnailService;
        _onSave = onSave;
        _onEncodingChange = onEncodingChange ?? (_ => { });
        _onCancel = onCancel;

        CropWidth = source.Width;
        CropHeight = source.Height;
        VideoBitrateKbps = _encoding.VideoBitrateKbps;

        TrimSegments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasTrimSegments));
            RaiseCanSaveChanged();
        };

        if (initialEdit is EditSettings edit)
            LoadFrom(edit);

        RecalculateEstimatedSize();
    }

    private void LoadFrom(EditSettings edit)
    {
        foreach (var segment in edit.TrimSegments)
            AddSegmentViewModel(segment.Start, segment.End);
        if (edit.Crop is CropRect crop)
        {
            CropEnabled = true;
            CropX = crop.X;
            CropY = crop.Y;
            CropWidth = crop.Width;
            CropHeight = crop.Height;
        }
        if (edit.Watermark is WatermarkSettings watermark)
        {
            WatermarkEnabled = true;
            WatermarkImagePath = watermark.ImagePath;
            WatermarkPosition = watermark.Position;
            WatermarkScalePercent = watermark.Scale * 100;
            WatermarkOpacityPercent = watermark.Opacity * 100;
        }
        if (edit.SubtitleFilePath is string srt) { SubtitlesEnabled = true; SubtitleFilePath = srt; }
        AudioTrackIndex = edit.AudioTrackIndex;
        MuteAudio = edit.MuteAudio;
        ReplacementAudioPath = edit.ReplacementAudioPath;
        BrightnessPercent = edit.Brightness * 100;
        ContrastPercent = edit.Contrast * 100;
        SaturationPercent = edit.Saturation * 100;
        Rotation = edit.Rotation;
        FlipHorizontal = edit.FlipHorizontal;
        FlipVertical = edit.FlipVertical;
        SpeedFactor = edit.SpeedFactor;
    }

    private void AddSegmentViewModel(TimeSpan start, TimeSpan end)
    {
        var segment = new TrimSegmentViewModel { Start = start, End = end };
        PropertyChangedEventHandler handler = (_, _) => RaiseCanSaveChanged();
        segment.PropertyChanged += handler;
        _segmentHandlers[segment] = handler;
        TrimSegments.Add(segment);
    }

    [RelayCommand]
    private async Task LoadPreviewAsync()
    {
        IsLoadingPreview = true;
        try
        {
            var path = Path.Combine(Path.GetTempPath(), $"apriconverter-preview-{JobId}.jpg");
            var previewAt = Source.Duration > TimeSpan.Zero ? TimeSpan.FromSeconds(Source.Duration.TotalSeconds * 0.1) : TimeSpan.Zero;
            await _thumbnailService.GenerateThumbnailAsync(Source.FilePath, previewAt, path);
            PreviewImagePath = path;
        }
        catch (Exception)
        {
            PreviewImagePath = null;
        }
        finally
        {
            IsLoadingPreview = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        _onSave(BuildEditSettings());
        if (VideoBitrateKbps != _encoding.VideoBitrateKbps)
            _onEncodingChange(_encoding with { VideoBitrateKbps = VideoBitrateKbps });
        _onCancel();
    }

    [RelayCommand]
    private void Cancel() => _onCancel();

    [RelayCommand(CanExecute = nameof(CanAddSegment))]
    private void AddSegment()
    {
        var start = TrimSegments.Count > 0 ? TrimSegments[^1].End : TimeSpan.Zero;
        AddSegmentViewModel(start, Source.Duration);
    }

    [RelayCommand]
    private void RemoveSegment(TrimSegmentViewModel segment)
    {
        if (_segmentHandlers.Remove(segment, out var handler))
            segment.PropertyChanged -= handler;
        TrimSegments.Remove(segment);
    }

    [RelayCommand]
    private void Reset()
    {
        foreach (var segment in TrimSegments)
        {
            if (_segmentHandlers.Remove(segment, out var handler))
                segment.PropertyChanged -= handler;
        }
        TrimSegments.Clear();
        SpeedFactor = 1.0;
        CropEnabled = false; CropX = 0; CropY = 0; CropWidth = Source.Width; CropHeight = Source.Height;
        WatermarkEnabled = false; WatermarkImagePath = null; WatermarkPosition = WatermarkPosition.BottomRight;
        WatermarkScalePercent = 15; WatermarkOpacityPercent = 100;
        SubtitlesEnabled = false; SubtitleFilePath = null;
        AudioTrackIndex = null; MuteAudio = false; ReplacementAudioPath = null;
        BrightnessPercent = 0; ContrastPercent = 0; SaturationPercent = 0;
        Rotation = RotationDegrees.None; FlipHorizontal = false; FlipVertical = false;
        TargetSizeMode = false; TargetSizeMb = 25;
        VideoBitrateKbps = _encoding.VideoBitrateKbps;
    }

    [RelayCommand]
    private void BrowseWatermarkImage()
    {
        var dialog = new OpenFileDialog { Filter = $"{Resources.Strings.ImageFilesFilter}|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog() == true) WatermarkImagePath = dialog.FileName;
    }

    [RelayCommand]
    private void BrowseSubtitleFile()
    {
        var dialog = new OpenFileDialog { Filter = $"{Resources.Strings.SubtitleFilesFilter}|*.srt" };
        if (dialog.ShowDialog() == true) SubtitleFilePath = dialog.FileName;
    }

    [RelayCommand]
    private void BrowseReplacementAudio()
    {
        var dialog = new OpenFileDialog { Filter = $"{Resources.Strings.AudioFilesFilter}|*.mp3;*.aac;*.wav;*.flac;*.m4a" };
        if (dialog.ShowDialog() == true) ReplacementAudioPath = dialog.FileName;
    }

    private EditSettings? BuildEditSettings()
    {
        var hasAnyEdit = TrimSegments.Count > 0 || CropEnabled
            || (WatermarkEnabled && WatermarkImagePath is not null)
            || (SubtitlesEnabled && SubtitleFilePath is not null)
            || AudioTrackIndex is not null || MuteAudio || ReplacementAudioPath is not null
            || BrightnessPercent != 0 || ContrastPercent != 0 || SaturationPercent != 0
            || Rotation != RotationDegrees.None || FlipHorizontal || FlipVertical
            || Math.Abs(SpeedFactor - 1.0) > 0.001;

        if (!hasAnyEdit) return null;

        return new EditSettings
        {
            TrimSegments = TrimSegments.Select(s => new TrimSegment(s.Start, s.End)).ToList(),
            Crop = CropEnabled ? new CropRect(CropX, CropY, CropWidth, CropHeight) : null,
            Watermark = WatermarkEnabled && WatermarkImagePath is not null
                ? new WatermarkSettings { ImagePath = WatermarkImagePath, Position = WatermarkPosition, Scale = WatermarkScalePercent / 100.0, Opacity = WatermarkOpacityPercent / 100.0 }
                : null,
            SubtitleFilePath = SubtitlesEnabled ? SubtitleFilePath : null,
            AudioTrackIndex = AudioTrackIndex,
            MuteAudio = MuteAudio,
            ReplacementAudioPath = ReplacementAudioPath,
            Brightness = BrightnessPercent / 100.0,
            Contrast = ContrastPercent / 100.0,
            Saturation = SaturationPercent / 100.0,
            Rotation = Rotation,
            FlipHorizontal = FlipHorizontal,
            FlipVertical = FlipVertical,
            SpeedFactor = SpeedFactor
        };
    }
}

public partial class TrimSegmentViewModel : ObservableObject
{
    [ObservableProperty] private TimeSpan _start;
    [ObservableProperty] private TimeSpan _end;
}
