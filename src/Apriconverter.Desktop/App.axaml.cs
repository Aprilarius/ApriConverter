using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Apriconverter.Desktop;
public partial class App : Application
{
    public override void Initialize() { AvaloniaXamlLoader.Load(this); UiText.Current.SetLanguage(UiText.Current.LanguageCode); }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel();
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            var iconPath = Path.Combine(AppContext.BaseDirectory, "assets", "apriconverter.ico");
            if (File.Exists(iconPath)) {
                window.Icon = new WindowIcon(iconPath);
                var open = new NativeMenuItem(UiText.T("Открыть ApriConverter"));
                var cancel = new NativeMenuItem(UiText.T("Отменить обработку"));
                var exit = new NativeMenuItem(UiText.T("Выход"));
                void ShowWindow() { window.Show(); window.WindowState = WindowState.Normal; window.Activate(); }
                open.Click += (_, _) => ShowWindow();
                cancel.Click += (_, _) => vm.CancelCommand.Execute(null);
                exit.Click += (_, _) => { ShowWindow(); window.Close(); };
                var tray = new TrayIcon { Icon = window.Icon, ToolTipText = "ApriConverter · локальная медиастудия", Menu = new NativeMenu { Items = { open, cancel, exit } }, IsVisible = true };
                tray.Clicked += (_, _) => ShowWindow();
                void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) {
                    if (e.PropertyName != nameof(UiText.LanguageCode)) return;
                    open.Header = UiText.T("Открыть ApriConverter"); cancel.Header = UiText.T("Отменить обработку"); exit.Header = UiText.T("Выход");
                    tray.ToolTipText = UiText.T("ApriConverter · локальная медиастудия");
                }
                UiText.Current.PropertyChanged += LanguageChanged;
                LanguageChanged(null, new(nameof(UiText.LanguageCode)));
                TrayIcon.SetIcons(this, new TrayIcons { tray });
                window.Closed += (_, _) => { UiText.Current.PropertyChanged -= LanguageChanged; tray.Dispose(); };
            }
            var activation = Program.Instance is { } instance ? new LaunchRequestHandler(instance, window, vm) : null;
            var activationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            activationTimer.Tick += async (_, _) => {
                if (activation == null) return;
                try { await activation.ProcessPendingAsync(); }
                catch (Exception error) when (error is not ObjectDisposedException and not InvalidOperationException) { vm.Status = error.Message; }
                catch (Exception) { }
            };
            if (activation != null) activationTimer.Start();
            window.Closed += (_, _) => activationTimer.Stop();
            var initializationStarted = false;
            desktop.MainWindow.Opened += async (_, _) => {
                if (initializationStarted) return;
                initializationStarted = true;
                try {
                    await vm.InitializeAsync(desktop.Args ?? []);
                    if (activation != null) activation.Initialized = true;
                } catch (Exception error) { vm.Status = error.Message; }
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
