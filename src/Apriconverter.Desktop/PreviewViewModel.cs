using System.Runtime.InteropServices;
using Apriconverter.Core;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Apriconverter.Desktop;

public partial class PreviewViewModel : ObservableObject, IAsyncDisposable
{
    private readonly MediaEngine engine;
    private readonly SemaphoreSlim operations = new(1, 1);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private VideoPreviewSession? session;
    private MediaInfo? source;
    private string? resultPath, samplePath;
    private CancellationTokenSource? opening;
    private byte[]? pixels;
    private long generation;
    private bool disposed, updatingPosition, silentSession, pauseAfterFirstFrame;
    private DateTime lastSeek;
    private double? pendingSeek;
    [ObservableProperty] private WriteableBitmap? frame;
    [ObservableProperty] private bool hasDecodedFrame;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private double duration;
    [ObservableProperty] private double position;
    [ObservableProperty] private double volume = 70;
    [ObservableProperty] private bool isMuted;
    [ObservableProperty] private string error = "";
    [ObservableProperty] private int selectedKind;
    [ObservableProperty] private bool canSeek;
    public event EventHandler? FrameUpdated;
    public bool HasFrame => Frame != null;
    public bool HasMedia => !disposed && source != null;
    public bool HasResult => resultPath != null;
    public bool HasSample => samplePath != null;
    public bool CanCompare => HasMedia && (HasResult || HasSample);
    public bool CanPlay => HasMedia && !IsLoading;
    public bool HasActiveSession => session != null || IsLoading;
    public bool HasError => Error.Length > 0;
    public bool IsSource => SelectedKind == 0;
    public bool IsResult => SelectedKind == 1;
    public bool IsSample => SelectedKind == 2;
    public string SelectionLabel => SelectedKind switch { 1 => "Результат", 2 => "Проба", _ => "Исходник" };
    public string PlayLabel => IsLoading ? "Открываем…" : IsPlaying ? "Пауза" : "Воспроизвести";
    public string MuteLabel => IsMuted ? "Без звука" : "Звук";
    public string TimeLabel => FormatTime(Position) + " / " + (Duration > 0 ? FormatTime(Duration) : "—");
    public string? CurrentPath => SelectedKind switch { 1 => resultPath, 2 => samplePath, _ => source?.Path };
    public long DisplayedFrames => session?.DisplayedFrames ?? 0;
    public string PlaybackState => session?.State.ToString() ?? "Stopped";
    public double PlaybackTime => session?.Time / 1000d ?? 0;
    private static string FormatTime(double seconds) => Apriconverter.Core.MediaInfo.FormatDuration(seconds);

    public PreviewViewModel(MediaEngine engine) { this.engine = engine; timer.Tick += Tick; }
    public void SetFiles(MediaInfo? media, string? result, string? sample)
    {
        var changed = source?.Path != media?.Path;
        var previousPath = CurrentPath;
        source = media; resultPath = result; samplePath = sample;
        if (changed) SelectedKind = 0;
        if (changed || previousPath != CurrentPath) {
            InvalidatePlayback();
            Duration = SelectedKind == 0 ? media?.Duration ?? 0 : 0;
        }
        foreach (var name in new[] { nameof(HasMedia), nameof(HasResult), nameof(HasSample), nameof(CanCompare), nameof(CanPlay), nameof(CurrentPath) }) OnPropertyChanged(name);
    }
    private void InvalidatePlayback()
    {
        generation++; opening?.Cancel();
        timer.Stop(); IsPlaying = false; CanSeek = false; Error = "";
        pendingSeek = null; pauseAfterFirstFrame = false;
        SetPosition(0); HasDecodedFrame = false; Frame = null; pixels = null;
        var old = session; session = null;
        if (old != null) _ = ReleaseSessionAsync(old);
    }
    private async Task ReleaseSessionAsync(VideoPreviewSession old)
    {
        await operations.WaitAsync();
        try { await Task.Run(old.Dispose); }
        catch (Exception error) { if (!disposed) Error = "Не удалось завершить предпросмотр: " + error.Message; }
        finally { operations.Release(); }
    }
    [RelayCommand] private void SelectSource() => Select(0);
    [RelayCommand] private void SelectResult() { if (HasResult) Select(1); }
    [RelayCommand] private void SelectSample() { if (HasSample) Select(2); }
    [RelayCommand] private async Task CompareToggleAsync()
    {
        if (!CanCompare) return;
        var targetKind = IsSource ? (HasResult ? 1 : 2) : 0;
        var time = Position;
        var wasPlaying = IsPlaying;
        await StopAsync();
        if (disposed) return;
        Select(targetKind);
        var expectedPath = CurrentPath;
        await PlayPauseAsync();
        if (!disposed && CurrentPath == expectedPath && session != null) {
            pendingSeek = time;
            pauseAfterFirstFrame = !wasPlaying;
        }
    }
    private void Select(int kind)
    {
        if (SelectedKind == kind) return;
        SelectedKind = kind; InvalidatePlayback(); Duration = kind == 0 ? source?.Duration ?? 0 : 0;
    }
    [RelayCommand]
    private async Task PlayPauseAsync()
    {
        if (!CanPlay || CurrentPath == null) return;
        if (session != null && session.State != LibVLCSharp.Shared.VLCState.Ended) {
            IsPlaying = !IsPlaying; session.Pause(!IsPlaying); return;
        }
        InvalidatePlayback();
        var version = generation;
        using var request = new CancellationTokenSource(); opening = request;
        var path = CurrentPath;
        IsLoading = true; Error = "";
        await operations.WaitAsync();
        try {
            var info = IsSource && source != null ? source : await engine.ProbeAsync(path, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var level = (int)Volume; var muted = IsMuted;
            var next = await Task.Run(() => new VideoPreviewSession(info, level, muted));
            if (disposed || version != generation || request.IsCancellationRequested) { await Task.Run(next.Dispose); return; }
            WriteableBitmap? targetFrame = null;
            try {
                var framePixels = new byte[next.Stride * next.Height];
                targetFrame = new WriteableBitmap(new PixelSize(next.Width, next.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                if (!next.Start()) throw new InvalidOperationException("Не удалось начать воспроизведение.");
                session = next; silentSession = muted; pixels = framePixels; Frame = targetFrame;
            }
            catch { targetFrame?.Dispose(); await Task.Run(next.Dispose); throw; }
            Duration = info.Duration; SetPosition(0); IsPlaying = true; timer.Start();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (version == generation && !disposed) Error = "Предпросмотр недоступен: " + error.Message; }
        finally { if (ReferenceEquals(opening, request)) opening = null; IsLoading = false; operations.Release(); }
    }
    public void PauseForProcessing()
    {
        if (IsLoading) InvalidatePlayback();
        if (session != null && IsPlaying) { session.Pause(true); IsPlaying = false; }
    }
    [RelayCommand] private async Task StopAsync()
    {
        InvalidatePlayback();
        await operations.WaitAsync(); operations.Release();
    }
    [RelayCommand] private async Task ToggleMuteAsync()
    {
        IsMuted = !IsMuted;
        // A session opened silently had no audio decoder. Reopen at the same time
        // when sound is explicitly enabled, rather than pretending it was unmuted.
        if (!IsMuted && silentSession && session != null) {
            var time = Position; var wasPlaying = IsPlaying; var expectedPath = CurrentPath;
            await StopAsync();
            if (disposed || CurrentPath != expectedPath) return;
            await PlayPauseAsync();
            if (session != null) { pendingSeek = time; pauseAfterFirstFrame = !wasPlaying; }
        }
    }
    private void Tick(object? sender, EventArgs args)
    {
        if (session == null || disposed) return;
        if (session.State == LibVLCSharp.Shared.VLCState.Error) { Error = "Не удалось прочитать видео. Попробуйте другой файл."; InvalidateOnError(); return; }
        if (session.Length > 0) Duration = session.Length / 1000d;
        CanSeek = session.IsSeekable;
        if (pendingSeek is double seek && CanSeek) { var clamped = Duration > 0 ? Math.Clamp(seek, 0, Math.Max(0, Duration - 0.05)) : Math.Max(0, seek); session.Seek(clamped); SetPosition(clamped); lastSeek = DateTime.UtcNow; pendingSeek = null; }
        if ((DateTime.UtcNow - lastSeek).TotalMilliseconds > 600) SetPosition(Math.Max(0, session.Time / 1000d));
        if (session.State == LibVLCSharp.Shared.VLCState.Ended) { IsPlaying = false; CanSeek = false; SetPosition(Duration); timer.Stop(); }
        if (Frame != null && pixels != null && session.ReadFrame(pixels)) {
            using (var target = Frame.Lock()) {
                for (var y = 0; y < session.Height; y++) Marshal.Copy(pixels, y * session.Stride, target.Address + y * target.RowBytes, session.Width * 4);
            }
            if (!HasDecodedFrame) HasDecodedFrame = true;
            FrameUpdated?.Invoke(this, EventArgs.Empty);
            if (pauseAfterFirstFrame && pendingSeek == null) { pauseAfterFirstFrame = false; session.Pause(true); IsPlaying = false; }
        }
    }
    private void InvalidateOnError() { var error = Error; InvalidatePlayback(); Error = error; }
    private void SetPosition(double value) { updatingPosition = true; Position = value; updatingPosition = false; }
    partial void OnPositionChanged(double value)
    {
        OnPropertyChanged(nameof(TimeLabel));
        if (!updatingPosition && session != null && CanSeek && double.IsFinite(value)) { lastSeek = DateTime.UtcNow; session.Seek(value); }
    }
    partial void OnDurationChanged(double value) => OnPropertyChanged(nameof(TimeLabel));
    partial void OnFrameChanged(WriteableBitmap? oldValue, WriteableBitmap? newValue) { if (!ReferenceEquals(oldValue, newValue)) oldValue?.Dispose(); OnPropertyChanged(nameof(HasFrame)); }
    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayLabel));
    partial void OnIsLoadingChanged(bool value) { OnPropertyChanged(nameof(PlayLabel)); OnPropertyChanged(nameof(CanPlay)); }
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnVolumeChanged(double value) { if (double.IsFinite(value)) session?.SetAudio((int)value, IsMuted); }
    partial void OnIsMutedChanged(bool value) { session?.SetAudio((int)Volume, value); OnPropertyChanged(nameof(MuteLabel)); }
    partial void OnSelectedKindChanged(int value) {
        foreach (var name in new[] { nameof(IsSource), nameof(IsResult), nameof(IsSample), nameof(SelectionLabel), nameof(CurrentPath) }) OnPropertyChanged(name);
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true; InvalidatePlayback(); OnPropertyChanged(nameof(HasMedia)); OnPropertyChanged(nameof(CanPlay));
        await operations.WaitAsync(); operations.Release(); timer.Tick -= Tick;
    }
}
