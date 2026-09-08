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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
                services.AddSingleton<IThemeService, ThemeService>();
                services.AddSingleton(BuiltInPresets.All);
                services.AddSingleton<NavigationViewModel>();
                services.AddSingleton<OutputSettingsViewModel>();
                services.AddSingleton<QueueViewModel>();
                services.AddSingleton<HardwareInfoViewModel>();
                services.AddSingleton<HistoryViewModel>();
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
        System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(settings.Language);
        Host.Services.GetRequiredService<IThemeService>().ApplyTheme(settings.Theme);

        var mainWindow = Host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();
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
