using Avalonia;
using Apriconverter.Core;
using System.Runtime.InteropServices;

namespace Apriconverter.Desktop;
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try {
            UiText.Current.SetLanguage(new LanguagePreferences(Path.Combine(AppContext.BaseDirectory, "data")).Load());
            var paths = LaunchArguments.Paths(args, Environment.CurrentDirectory);
            using var instance = new SingleInstance(Path.Combine(AppContext.BaseDirectory, "data"));
            if (!instance.IsPrimary) {
                if (instance.ForwardAsync(paths, processId => {
                    if (OperatingSystem.IsWindows()) AllowSetForegroundWindow((uint)processId);
                }).GetAwaiter().GetResult()) return 0;
                ShowStartupError("ApriConverter уже запущен, но передать запрос не удалось. Дождитесь завершения запуска или закрытия первого окна и повторите попытку.");
                return 1;
            }
            Instance = instance;
            try { return RunApplication(paths); }
            finally { Instance = null; }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) {
            ShowStartupError("Не удалось безопасно запустить ApriConverter: " + error.Message);
            return 1;
        }
    }
    internal static SingleInstance? Instance { get; private set; }
    private static int RunApplication(string[] paths)
    {
        // Keep the existing installer/uninstaller detection contract.
        using var running = new Mutex(false, "Local\\apriconverter.preview.running");
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(paths);
    }
    private static void ShowStartupError(string message)
    {
        if (OperatingSystem.IsWindows()) MessageBoxW(IntPtr.Zero, UiText.T(message), "ApriConverter", 0x10);
        else Console.Error.WriteLine(UiText.T(message));
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
