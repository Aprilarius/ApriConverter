using System.IO;
using System.Windows;
using System.Windows.Threading;
using ApriConverter.App.Abstractions;
using ApriConverter.App.Resources;
using ApriConverter.App.Services;
using ApriConverter.App.ViewModels;
using ApriConverter.Core;
using ApriConverter.Core.Abstractions;
using ApriConverter.Core.Models;
using ApriConverter.FFmpeg;
using ApriConverter.Video2x;
using ApriConverter.YtDlp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace ApriConverter.App;

public partial class App : Application
{
    public IHost Host { get; }

    public App()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var logDirectory = Path.Combine(localAppData, "ApriConverter", "logs");
        var settingsPath = Path.Combine(localAppData, "ApriConverter", "settings.json");

        Host = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .UseSerilog((_, config) =>
                config.WriteTo.File(Path.Combine(logDirectory, "apriconverter-.log"), rollingInterval: RollingInterval.Day))
            .ConfigureServices(services =>
            {
                services.AddSingleton<ISettingsStore>(new JsonSettingsStore(settingsPath));
                services.AddSingleton<IFFmpegLocator>(sp =>
                    new FFmpegLocator(AppContext.BaseDirectory, sp.GetRequiredService<ISettingsStore>()));
                services.AddSingleton<IMediaProbe, FFprobeService>();
                services.AddSingleton<IConversionEngine, FFmpegProcessRunner>();
                services.AddSingleton<IHardwareInfoProvider, WmiHardwareInfoProvider>();
                services.AddSingleton<HardwareCapabilities>();
                services.AddSingleton<IHardwareEncoderProbe, FFmpegHardwareEncoderProbe>();
                services.AddSingleton<IHardwareBenchmarkService, FFmpegHardwareBenchmarkService>();
                services.AddSingleton<IThumbnailService, FFmpegThumbnailService>();
                services.AddSingleton<IThemeService, ThemeService>();
                services.AddSingleton(BuiltInPresets.All);
                services.AddSingleton<NavigationViewModel>();
                services.AddSingleton<OutputSettingsViewModel>();
                services.AddSingleton(sp => new QueueViewModel(
                    sp.GetRequiredService<IMediaProbe>(),
                    sp.GetRequiredService<IConversionEngine>(),
                    sp.GetRequiredService<OutputSettingsViewModel>(),
                    sp.GetService<ILogger<QueueViewModel>>(),
                    sp.GetRequiredService<ISettingsStore>(),
                    message => MessageBox.Show(message, "ApriConverter", MessageBoxButton.OK, MessageBoxImage.Information),
                    sp.GetRequiredService<IThumbnailService>()));
                services.AddSingleton<CompressionSettingsViewModel>();
                services.AddSingleton(sp => new CompressQueueViewModel(
                    sp.GetRequiredService<IMediaProbe>(),
                    sp.GetRequiredService<IConversionEngine>(),
                    sp.GetRequiredService<CompressionSettingsViewModel>(),
                    sp.GetService<ILogger<QueueViewModel>>(),
                    sp.GetRequiredService<ISettingsStore>(),
                    message => MessageBox.Show(message, "ApriConverter", MessageBoxButton.OK, MessageBoxImage.Information),
                    sp.GetRequiredService<IThumbnailService>()));
                services.AddSingleton<HardwareInfoViewModel>();
                services.AddSingleton<HistoryViewModel>();
                services.AddSingleton<IYtDlpLocator>(_ => new YtDlpLocator(AppContext.BaseDirectory));
                services.AddSingleton<IYtDlpService>(sp => new YtDlpService(
                    sp.GetRequiredService<IYtDlpLocator>(),
                    Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg"),
                    sp.GetService<ILogger<YtDlpService>>()));
                services.AddSingleton(sp => new DownloadQueueViewModel(
                    sp.GetRequiredService<IYtDlpService>(),
                    sp.GetService<ILogger<DownloadQueueViewModel>>()));
                services.AddSingleton<IVideo2xLocator>(_ => new Video2xLocator(AppContext.BaseDirectory));
                services.AddSingleton<IVideo2xService>(sp => new Video2xService(
                    sp.GetRequiredService<IVideo2xLocator>(),
                    sp.GetRequiredService<IMediaProbe>(),
                    // The IFFmpegLocator itself, not a path resolved once here — Video2xService
                    // re-calls Locate() per operation, exactly like every other ffmpeg-shelling
                    // service in this app (FFprobeService, FFmpegProcessRunner, etc.). Resolving
                    // it once at this singleton's construction time meant a bundled ffmpeg missing
                    // at startup (quarantined by antivirus, a corrupted install) stayed permanently
                    // unusable even after the user configured a working custom path in Settings —
                    // this factory only runs once, so a since-fixed IFFmpegLocator.Locate() result
                    // would never be re-read.
                    sp.GetRequiredService<IFFmpegLocator>(),
                    sp.GetService<ILogger<Video2xService>>()));
                services.AddSingleton<Video2xCapabilities>();
                services.AddSingleton(sp => new UpscaleQueueViewModel(
                    sp.GetRequiredService<IVideo2xService>(),
                    sp.GetRequiredService<Video2xCapabilities>(),
                    sp.GetService<ILogger<UpscaleQueueViewModel>>()));
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        base.OnStartup(e);
        Host.Start();

        var settings = Host.Services.GetRequiredService<ISettingsStore>().Load();
        var culture = new System.Globalization.CultureInfo(settings.Language);
        System.Threading.Thread.CurrentThread.CurrentUICulture = culture;
        // CurrentCulture (not just CurrentUICulture) so date/number StringFormat bindings match —
        // WPF's own date/number formatting for XAML bindings ignores the thread culture entirely
        // and uses FrameworkElement.Language, which defaults to en-US, regardless of either
        // culture setting above. Without this override, History's "d MMM" date column (and any
        // other date-formatted binding) always showed English month names even with the whole
        // rest of the UI correctly switched to Russian.
        System.Threading.Thread.CurrentThread.CurrentCulture = culture;
        System.Windows.FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(System.Windows.FrameworkElement),
            new System.Windows.FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
        Host.Services.GetRequiredService<IThemeService>().ApplyTheme(settings.Theme);

        var queue = Host.Services.GetRequiredService<QueueViewModel>();
        queue.Configure(settings.SimultaneousConversions, settings.MaxSimultaneousGpuJobs);

        var compressQueue = Host.Services.GetRequiredService<CompressQueueViewModel>();
        compressQueue.Configure(settings.SimultaneousConversions, settings.MaxSimultaneousGpuJobs);

        var downloadQueue = Host.Services.GetRequiredService<DownloadQueueViewModel>();
        downloadQueue.Configure(settings.SimultaneousConversions);

        var compressionSettings = Host.Services.GetRequiredService<CompressionSettingsViewModel>();
        compressionSettings.RefreshFromSettings();

        var outputSettings = Host.Services.GetRequiredService<OutputSettingsViewModel>();
        outputSettings.RefreshHardwareAccel();

        var mainWindow = Host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();

        // Hardware-encoder detection runs a handful of ~1s trial encodes — do it off the UI
        // thread and after the window is already visible, so first launch never feels stuck.
        _ = DetectHardwareCapabilitiesAsync();
        _ = DetectVideo2xCapabilitiesAsync();
        SweepStaleUpscaleTempFiles();
    }

    /// <summary>Video2xService's two-pass Target-resolution pipeline (and the Multiplier-mode
    /// remux path) stage a full-size intermediate video in %TEMP% while a job runs — a 4x
    /// RealESRGAN pass on a 1080p source easily produces a multi-gigabyte file there. Each job's
    /// own finally block deletes its temp file on normal completion or cancellation, but an app
    /// crash or kill mid-job orphans it permanently (found in code review). A best-effort sweep
    /// at every startup — not just after a crash — keeps these from silently accumulating on
    /// whatever drive happens to host %TEMP%, which is very often the small system drive and not
    /// the (possibly much larger) drive the user actually configured as their Upscale output.</summary>
    private static void SweepStaleUpscaleTempFiles()
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(Path.GetTempPath(), "apriconverter-upscale-*"))
            {
                try { File.Delete(path); }
                catch (IOException) { /* still in use by a job somehow surviving this restart — leave it */ }
                catch (UnauthorizedAccessException) { /* best-effort */ }
            }
        }
        catch (IOException) { /* %TEMP% itself unreadable — not fatal, just skip the sweep */ }
        catch (UnauthorizedAccessException) { /* best-effort */ }
    }

    private async Task DetectHardwareCapabilitiesAsync()
    {
        var capabilities = Host.Services.GetRequiredService<HardwareCapabilities>();
        var probe = Host.Services.GetRequiredService<IHardwareEncoderProbe>();
        var outputSettings = Host.Services.GetRequiredService<OutputSettingsViewModel>();
        capabilities.Detected += (_, _) => outputSettings.RefreshHardwareAccel();

        try
        {
            await capabilities.DetectAsync(probe);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Hardware encoder detection failed — continuing with software encoding only");
        }
    }

    private async Task DetectVideo2xCapabilitiesAsync()
    {
        var capabilities = Host.Services.GetRequiredService<Video2xCapabilities>();
        var service = Host.Services.GetRequiredService<IVideo2xService>();

        try
        {
            await capabilities.DetectAsync(service);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "video2x capability detection failed — Upscale will report itself unavailable");
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await Host.StopAsync();
        Host.Dispose();
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log.Error(e.ExceptionObject as Exception, "Unhandled AppDomain exception");
        MessageBox.Show(
            Strings.UnexpectedErrorMessage,
            "ApriConverter",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled dispatcher exception");
        MessageBox.Show(
            Strings.UnexpectedErrorMessage,
            "ApriConverter",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
