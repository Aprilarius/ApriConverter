using System.Runtime.InteropServices;
using Apriconverter.Core;
using LibVLCSharp.Shared;

namespace Apriconverter.Desktop;

// Receives video pixels rather than creating a second native window. The same
// Avalonia image can therefore scroll, clip and coexist with playback controls.
public sealed class VideoPreviewSession : IDisposable
{
    private static readonly object initialization = new();
    private static bool initialized;
    private readonly LibVLC runtime;
    private readonly MediaPlayer player;
    private readonly SemaphoreSlim pixels = new(1, 1);
    private readonly IntPtr allocation;
    private readonly IntPtr buffer;
    private readonly MediaPlayer.LibVLCVideoLockCb lockCallback;
    private readonly MediaPlayer.LibVLCVideoUnlockCb unlockCallback;
    private readonly MediaPlayer.LibVLCVideoDisplayCb displayCallback;
    private long displayed, copied = -1;
    private int disposed;
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public long DisplayedFrames => Interlocked.Read(ref displayed);
    public long Time => player.Time;
    public long Length => player.Length;
    public bool IsPlaying => player.IsPlaying;
    public bool IsSeekable => player.IsSeekable;
    public VLCState State => player.State;
    public int Volume { get => player.Volume; set => player.Volume = Math.Clamp(value, 0, 100); }

    public VideoPreviewSession(MediaInfo media, int volume = 70, bool muted = false)
    {
        if (!MediaEngine.IsSafeMediaPath(media.Path) || !File.Exists(media.Path))
            throw new ArgumentException("Файл предпросмотра недоступен или имеет неподдерживаемое расширение.");
        lock (initialization) {
            if (!initialized) {
                LibVLCSharp.Shared.Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                initialized = true;
            }
        }
        var scale = Math.Min(1, Math.Min(960d / Math.Max(1, media.Width), 540d / Math.Max(1, media.Height)));
        Width = Math.Max(8, (int)(media.Width * scale) / 8 * 8);
        Height = Math.Max(2, (int)(media.Height * scale) / 2 * 2);
        Stride = Width * 4;
        allocation = Marshal.AllocHGlobal(checked(Stride * ((Height + 31) & ~31) + 64));
        buffer = new IntPtr((allocation.ToInt64() + 31) & ~31L);
        lockCallback = (_, planes) => {
            try { pixels.Wait(); Marshal.WriteIntPtr(planes, buffer); return buffer; }
            catch (ObjectDisposedException) { return IntPtr.Zero; }
        };
        unlockCallback = (_, _, _) => {
            try { pixels.Release(); }
            catch (ObjectDisposedException) { }
        };
        displayCallback = (_, _) => Interlocked.Increment(ref displayed);
        try {
            runtime = new LibVLC("--no-video-title-show", "--no-osd", "--no-metadata-network-access", "--no-lua", "--avcodec-hw=none", "--swscale-mode=0", "--vout=vmem");
            try {
                player = new MediaPlayer(runtime);
                try {
                    player.SetVideoFormat("RV32", (uint)Width, (uint)Height, (uint)Stride);
                    player.SetVideoCallbacks(lockCallback, unlockCallback, displayCallback);
                    using var input = new Media(runtime, media.Path, FromType.FromPath);
                    input.AddOption(":input-repeat=0");
                    input.AddOption(":file-caching=400");
                    // Muting before audio initialization is not reliable in every output.
                    // No-audio at construction provides an intentionally silent session.
                    if (muted) input.AddOption(":no-audio");
                    player.Volume = muted ? 0 : volume;
                    player.Media = input;
                } catch { player.Dispose(); throw; }
            } catch { runtime.Dispose(); throw; }
        } catch { Marshal.FreeHGlobal(allocation); pixels.Dispose(); throw; }
    }

    public bool ReadFrame(byte[] destination)
    {
        if (destination.Length < Stride * Height) throw new ArgumentException("Недостаточный буфер кадра.");
        var frame = DisplayedFrames;
        if (frame == 0 || frame == copied || !pixels.Wait(0)) return false;
        try { Marshal.Copy(buffer, destination, 0, Stride * Height); copied = frame; return true; }
        finally { pixels.Release(); }
    }

    public void Pause(bool pause) => player.SetPause(pause);
    public bool Start() => player.Play();
    public void Seek(double seconds) {
        if (double.IsFinite(seconds) && IsSeekable) player.Time = (long)(Math.Clamp(seconds, 0, Math.Max(0, Length / 1000d - .05)) * 1000);
    }
    public void SetAudio(int volume, bool muted) { player.Volume = muted ? 0 : Math.Clamp(volume, 0, 100); player.Mute = muted; }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        // Stop joins the decoder before its delegates and aligned storage are released.
        try { player.Stop(); }
        finally { player.Dispose(); runtime.Dispose(); Marshal.FreeHGlobal(allocation); pixels.Dispose(); }
        GC.KeepAlive(lockCallback); GC.KeepAlive(unlockCallback); GC.KeepAlive(displayCallback);
    }
}
