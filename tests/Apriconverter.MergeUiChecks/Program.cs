using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

internal static class Program
{
    [STAThread] public static void Main(string[] args)
    {
        var tools = Path.GetFullPath(args[0]); var root = Path.GetFullPath(args[1]); Directory.CreateDirectory(root);
        var source = Path.GetFullPath(args[2]);
        AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var vm = new MainViewModel(tools, Path.Combine(root, "state")) { OutputFolder = Path.Combine(root, "exports") };
        vm.IsBusy = true; vm.PauseResumeCommand.Execute(null);
        if (vm.IsPaused) throw new Exception("Pause must not pretend to suspend an import or download"); vm.IsBusy = false;
        var copy = Path.Combine(root, "second-input.mkv"); File.Copy(source, copy, true);
        Pump(vm.ImportAsync([source, copy]));
        vm.SelectedFile = vm.Files[0]; vm.SelectedFormat = 2; vm.SelectedMode = 1; vm.TargetSize = "1"; vm.TrimEnd = "1"; vm.SaveFileProfileCommand.Execute(null);
        vm.SelectedFile = vm.Files[1]; vm.SelectedFormat = 7; vm.ParallelJobs = 2;
        vm.SelectedFile = vm.Files[0];
        if (!vm.ResultSizeDisplay.Contains("1") || vm.ResultSizeCaption != "Ожидаемый размер · цель") throw new Exception("Result estimate must use the selected per-file target");
        vm.SelectedFile = vm.Files[1];
        var window = new MainWindow { DataContext = vm }; window.Show(); Dispatcher.UIThread.RunJobs();
        var toolsWindow = new ToolsWindow { DataContext = vm }; toolsWindow.Show(); Dispatcher.UIThread.RunJobs();
        toolsWindow.CaptureRenderedFrame()!.Save(Path.Combine(root, "tools.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        toolsWindow.Close();
        Pump(vm.ConvertCommand.ExecuteAsync(null));
        if (vm.Files.Any(file => file.Status != "Готово" || file.ResultPath == null)) throw new Exception(vm.Status);
        var probe = new MediaEngine(tools);
        var first = Task.Run(() => probe.ProbeAsync(vm.Files[0].ResultPath!)).GetAwaiter().GetResult();
        var second = Task.Run(() => probe.ProbeAsync(vm.Files[1].ResultPath!)).GetAwaiter().GetResult();
        if (first.VideoCodec != "hevc" || !second.IsAudioOnly) throw new Exception("Per-file HEVC and global MP3 were not honored by queue");
        Console.WriteLine("PASS parallel desktop queue respects per-file settings and global audio format");
        var state = new QueueStore(Path.Combine(root, "state", "queue.json")).Load();
        if (state?.Files.Count != 2 || state.Files.Any(file => file.ResultPath == null)) throw new Exception("Completed queue state missing");
        vm.ReleaseResources();
        var restored = new MainViewModel(tools, Path.Combine(root, "state")); Pump(restored.InitializeAsync([]));
        if (restored.Files.Count != 2 || restored.Files.Any(file => file.Status != "Готово") || restored.Files[0].Profile?.Format != 2 || restored.IsBusy) throw new Exception("Restart did not restore completed per-file queue");
        Console.WriteLine("PASS restart restores completed queue and profiles without automatic processing");
        restored.ReleaseResources(); window.Close();
    }
    private static void Pump(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        if (!task.IsCompleted) throw new TimeoutException(); task.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
    }
}
