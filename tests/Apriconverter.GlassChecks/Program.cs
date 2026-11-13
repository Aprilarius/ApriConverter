using System.Runtime.InteropServices;
using System.Text.Json;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

internal static class Program
{
    private static readonly List<string> passed = [];
    [STAThread] public static void Main(string[] args)
    {
        var output = Path.GetFullPath(args[0]); Directory.CreateDirectory(output);
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        using var red = CreateImage(true); using var blue = CreateImage(false);
        var surface = new LiquidGlassSurface { Width = 400, Height = 110, Radius = 24, GlassEnabled = true, Intensity = 85 };
        var window = new Window { Width = 440, Height = 160, Background = Brushes.Black, Content = surface };
        window.Show(); Drain();
        using (var snapshot = GlassFrame.Capture(red)) surface.SetFrame(snapshot);
        var withRed = Capture(window, Path.Combine(output, "glass-red.png"));
        Check(LiquidGlassSurface.RenderedSurfaces > 0 && string.IsNullOrWhiteSpace(LiquidGlassSurface.ShaderError), "real_sksl_shader_compiles_and_renders");
        using (var snapshot = GlassFrame.Capture(blue)) surface.SetFrame(snapshot);
        var withBlue = Capture(window, Path.Combine(output, "glass-blue.png"));
        Check(!withRed.SequenceEqual(withBlue), "glass_samples_the_actual_backdrop_pixels");
        surface.SetPointer(new Point(390, 105));
        var moved = Capture(window, Path.Combine(output, "glass-pointer.png"));
        Check(!withBlue.SequenceEqual(moved), "pointer_changes_specular_edge_light");
        surface.GlassEnabled = false;
        var disabledA = Capture(window, Path.Combine(output, "glass-disabled.png"));
        using (var snapshot = GlassFrame.Capture(red)) surface.SetFrame(snapshot);
        var disabledB = Capture(window);
        Check(disabledA.SequenceEqual(disabledB), "opaque_fallback_does_not_sample_backdrop");
        var renders = LiquidGlassSurface.RenderedSurfaces;
        surface.InvalidateVisual(); Capture(window);
        Check(LiquidGlassSurface.RenderedSurfaces == renders, "opaque_mode_skips_shader_work");
        surface.GlassEnabled = true; surface.SetFrame(null); Capture(window);
        Check(string.IsNullOrWhiteSpace(LiquidGlassSurface.ShaderError), "missing_media_keeps_glass_chrome_usable");
        window.Close(); Drain();
        Check(GlassFrame.ActiveFrames == 0, "closing_releases_retained_frame_snapshots");
        var state = Path.Combine(output, "appearance");
        var vm = new MainViewModel(stateDirectory: state) { GlassEnabled = false, GlassIntensity = 37 };
        vm.SelectCompressionCommand.Execute(null); Check(vm.IsCompressionWorkspace && vm.SelectedMode == 1, "compression_navigation_selects_target_mode");
        vm.SelectAudioCommand.Execute(null); Check(vm.IsAudioWorkspace && !vm.IsSizeMode, "audio_navigation_hides_video_size_controls");
        vm.SelectVideoCommand.Execute(null); Check(vm.IsVideoWorkspace && vm.SelectedFormat == 0, "video_navigation_restores_video_workspace");
        vm.ReleaseResources();
        var restored = new MainViewModel(stateDirectory: state);
        Check(!restored.GlassEnabled && restored.GlassIntensity == 37, "appearance_survives_restart"); restored.ReleaseResources();
        File.WriteAllText(Path.Combine(state, "appearance.json"), "{broken");
        var corrupt = new MainViewModel(stateDirectory: state);
        Check(double.IsFinite(corrupt.GlassIntensity), "corrupt_appearance_settings_use_defaults"); corrupt.ReleaseResources();
        File.WriteAllText(Path.Combine(output, "glass-results.json"), JsonSerializer.Serialize(new { passed = passed.Count, checks = passed, shaderError = LiquidGlassSurface.ShaderError }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"COMPLETE: {passed.Count} glass checks passed");
    }
    private static WriteableBitmap CreateImage(bool red)
    {
        var bitmap = new WriteableBitmap(new PixelSize(512, 288), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var target = bitmap.Lock(); var row = new byte[target.RowBytes];
        for (var y = 0; y < 288; y++) {
            for (var x = 0; x < 512; x++) { row[x * 4] = red ? (byte)20 : (byte)220; row[x * 4 + 1] = (byte)((x / 16 % 2 == 0) ? 180 : 35); row[x * 4 + 2] = red ? (byte)240 : (byte)15; row[x * 4 + 3] = 255; }
            Marshal.Copy(row, 0, target.Address + y * target.RowBytes, row.Length);
        }
        return bitmap;
    }
    private static byte[] Capture(Window window, string? path = null)
    {
        Drain(); using var image = window.CaptureRenderedFrame()!; using var bytes = new MemoryStream();
        image.Save(bytes, PngBitmapEncoderOptions.Default); if (path != null) File.WriteAllBytes(path, bytes.ToArray()); return bytes.ToArray();
    }
    private static void Drain() { using var stop = new CancellationTokenSource(80); Dispatcher.UIThread.MainLoop(stop.Token); }
    private static void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed.Add(name); Console.WriteLine("PASS " + name); }
}
