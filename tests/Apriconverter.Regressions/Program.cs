using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using System.Text;
using System.Text.Json;

internal static class Program
{
    private static int passed, failed;
    [STAThread]
    private static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("APRI_AUDIT_METADATA_FIXTURE") is { } metadata && args.Contains("--dump-single-json")) {
            Console.WriteLine(metadata); return 0;
        }
        if (args.Length >= 2 && args[0] == "--activation-client") {
            using var client = new SingleInstance(args[1]);
            if (client.IsPrimary) return 3;
            return client.ForwardAsync(args.Skip(2).ToArray()).GetAwaiter().GetResult() ? 0 : 2;
        }
        var tools = Path.GetFullPath(args[0]); var folder = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(folder);
        if (args.Contains("--long-media-only")) return StressChecks.RunLongMediaAsync(tools, folder).GetAwaiter().GetResult();
        if (args.Contains("--stress-only")) return StressChecks.RunAsync(tools, folder).GetAwaiter().GetResult();
        var engine = new MediaEngine(tools);
        var source = Path.GetFullPath(args[2]); var info = engine.ProbeAsync(source).GetAwaiter().GetResult();
        void Test(string name, Action action) {
            try { action(); passed++; Console.WriteLine("PASS " + name); }
            catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error.Message); }
        }
        if (args.Contains("--audit-fixes-only")) { AuditFixChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--failure-only")) { FailureMessageChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--audio-multi-only")) { MultiAudioChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--purpose-only")) { PurposePresetChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--hdr-only")) { HdrPreserveChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--prune-only")) { AudioPruneChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--prune-audit-only")) { AudioPruneAuditChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--final-audit-only")) { FinalAuditChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--lossless-only")) { LosslessCutChecks.Run(Test, tools, folder); return failed == 0 ? 0 : 1; }
        if (args.Contains("--path-stress-only")) { PathStressChecks.Run(Test, tools, folder, source); return failed == 0 ? 0 : 1; }
        AuditFixChecks.Run(Test, tools, folder);
        SingleInstanceChecks.Run(Test, folder);
        FinalAuditChecks.Run(Test, tools, folder);
        PresetStoreChecks.Run(Test, folder);
        PathStressChecks.Run(Test, tools, folder, source);
        LosslessCutChecks.Run(Test, tools, folder);
        FailureMessageChecks.Run(Test, tools, folder);
        AudioTrackChecks.Run(Test, tools, folder);
        MultiAudioChecks.Run(Test, tools, folder);
        PurposePresetChecks.Run(Test, tools, folder);
        HdrPreserveChecks.Run(Test, tools, folder);
        AudioPruneChecks.Run(Test, tools, folder);
        AudioPruneAuditChecks.Run(Test, tools, folder);
        Test("reject_script_with_valid_video_payload", () => {
            var ts = Path.Combine(folder, "segment.ts");
            engine.RunToolAsync(engine.Ffmpeg, ["-v","error","-y","-i",source,"-t","2","-c:v","copy","-c:a","aac",ts]).GetAwaiter().GetResult();
            var script = Path.Combine(folder, "video.cmd");
            File.WriteAllBytes(script, [..Encoding.ASCII.GetBytes("@echo off\r\nrem do not execute\r\n"), ..File.ReadAllBytes(ts)]);
            try { engine.ProbeAsync(script).GetAwaiter().GetResult(); }
            catch (ArgumentException) { return; }
            throw new Exception("Executable extension was accepted as media");
        });
        Test("mkv_retains_fonts_and_second_video", () => {
            var input = Path.Combine(folder,"attachments.mkv");
            engine.RunToolAsync(engine.Ffmpeg,["-v","error","-y","-i",source,"-map","0:v:0","-map","0:v:0","-map","0:a?","-c","copy","-attach",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),"-metadata:s:t","mimetype=application/x-truetype-font",input]).GetAwaiter().GetResult();
            var output = engine.EncodeAsync(engine.ProbeAsync(input).GetAwaiter().GetResult(),new EncodeOptions(Path.Combine(folder,"remux"),StreamCopy:true),null).GetAwaiter().GetResult();
            using var json = JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe,["-v","error","-show_entries","stream=codec_type","-of","json",output]).GetAwaiter().GetResult());
            var types=json.RootElement.GetProperty("streams").EnumerateArray().Select(x=>x.GetProperty("codec_type").GetString()).ToArray();
            Check(types.Count(t=>t=="video")==2 && types.Count(t=>t=="attachment")==1,"MKV streams or font lost");
        });
        Test("target_size_with_large_metadata", () => {
            var tags=Path.Combine(folder,"large.ffmetadata"); File.WriteAllText(tags,";FFMETADATA1\ncomment="+new string('x',800_000)+"\n");
            var input=Path.Combine(folder,"tagged.mkv");
            engine.RunToolAsync(engine.Ffmpeg,["-v","error","-y","-i",source,"-f","ffmetadata","-i",tags,"-map","0","-map_metadata","1","-c","copy",input]).GetAwaiter().GetResult();
            var output=engine.EncodeAsync(engine.ProbeAsync(input).GetAwaiter().GetResult(),new EncodeOptions(Path.Combine(folder,"target"),TargetMegabytes:2),null).GetAwaiter().GetResult();
            var bytes=new FileInfo(output).Length;
            Check(bytes>=1_700_000 && bytes<=2_100_000,$"2 MB goal produced {bytes} bytes");
            Console.WriteLine("MEASURE target_bytes="+bytes);
        });
        Test("legitimate_delayed_video_with_audio", () => {
            var input=Path.Combine(folder,"delayed.mkv");
            engine.RunToolAsync(engine.Ffmpeg,["-v","error","-y","-itsoffset","1","-f","lavfi","-i","testsrc2=s=320x180:r=25:d=5","-f","lavfi","-i","sine=frequency=440:duration=6","-c:v","libx264","-c:a","aac",input]).GetAwaiter().GetResult();
            var output=engine.EncodeAsync(engine.ProbeAsync(input).GetAwaiter().GetResult(),new EncodeOptions(Path.Combine(folder,"delayed-output")),null).GetAwaiter().GetResult();
            Check(File.Exists(output),"Valid delayed video rejected");
            using var probe=JsonDocument.Parse(engine.RunToolAsync(engine.Ffprobe,["-v","error","-show_entries","stream=codec_type,start_time,duration","-of","json",output]).GetAwaiter().GetResult());
            var streams=probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            double Number(JsonElement value,string key)=>double.Parse(value.GetProperty(key).GetString()!,System.Globalization.CultureInfo.InvariantCulture);
            var video=streams.First(s=>s.GetProperty("codec_type").GetString()=="video");
            var audio=streams.First(s=>s.GetProperty("codec_type").GetString()=="audio");
            Check(Math.Abs(Number(video,"start_time")-1)<.1 && Math.Abs(Number(audio,"start_time"))<.1 && Number(audio,"duration")>5.9,"A/V timing or leading audio lost");
        });
        AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false }).SetupWithoutStarting();
        var vm=new MainViewModel { OutputFolder=Path.Combine(folder,"ui-output"), TrimStart="1", TrimEnd="3" };
        var item=new QueueItem(info); vm.Files.Add(item); vm.SelectedFile=item;
        var window=new MainWindow { DataContext=vm }; window.Show(); Dispatcher.UIThread.RunJobs();
        Test("activation_waits_for_initialization_and_busy_job", () => {
            using var primary = new SingleInstance(Path.Combine(folder, "activation-ui"));
            using var client = new SingleInstance(Path.Combine(folder, "activation-ui"));
            var activationModel = new MainViewModel(tools, Path.Combine(folder, "activation-state"));
            var activationWindow = new MainWindow { DataContext = activationModel };
            var handler = new LaunchRequestHandler(primary, activationWindow, activationModel);
            bool Forward(string[] paths) {
                var forwarding = client.ForwardAsync(paths);
                Check(forwarding.Wait(TimeSpan.FromSeconds(7)), "IPC captured UI synchronization context");
                return forwarding.GetAwaiter().GetResult();
            }
            try {
                var inputFolder = Path.Combine(folder, "activation-input"); Directory.CreateDirectory(inputFolder);
                var input = Path.Combine(inputFolder, "Тест & ; файл.mkv"); File.Copy(source, input, false);
                Check(Forward([inputFolder]), "Activation was not acknowledged");
                Pump(handler.ProcessPendingAsync());
                Check(activationWindow.IsVisible && activationModel.Files.Count == 0, "Startup request imported before initialization or failed to show window");
                handler.Initialized = true; activationModel.IsBusy = true;
                Pump(handler.ProcessPendingAsync());
                Check(activationModel.Files.Count == 0, "Active job was interrupted");
                activationModel.IsBusy = false; Pump(handler.ProcessPendingAsync());
                Check(activationModel.Files.Count == 1 && activationModel.Files[0].Media.Path == input, "Deferred folder import lost files");
                Check(!activationModel.IsBusy && activationModel.Files[0].Status == "Ожидает", "Activation started conversion");
                activationWindow.Hide();
                Check(Forward([]), "Empty activation failed");
                Pump(handler.ProcessPendingAsync());
                Check(activationWindow.IsVisible && activationModel.Files.Count == 1, "Tray activation lost queue");
                Check(Forward([input]), "Repeated file activation failed");
                Pump(handler.ProcessPendingAsync());
                Check(activationModel.Files.Count == 1, "Activation duplicated existing source");
            }
            finally { activationWindow.Close(); activationModel.ReleaseResources(); }
        });
        Test("sample_preserves_completed_export", () => {
            Pump(vm.ConvertCommand.ExecuteAsync(null)); Check(item.Status=="Готово","Initial export failed: "+vm.Status);
            var result=item.ResultPath; Pump(vm.SampleCommand.ExecuteAsync(null));
            Check(item.Status=="Готово","Sample reset completed state"); Pump(vm.ConvertCommand.ExecuteAsync(null));
            Check(result==item.ResultPath,"Unchanged export was repeated");
        });
        Test("mkv_ignores_disabled_trim", () => {
            vm.SelectedFormat=1; Pump(vm.ConvertCommand.ExecuteAsync(null));
            Check(item.Status=="Готово" && item.ResultPath?.EndsWith(".mkv")==true,"Hidden trim blocks MKV: "+vm.Status);
        });
        Test("readonly_history_is_nonfatal", () => {
            var history=Path.Combine(AppContext.BaseDirectory,"data/history.json");
            File.SetAttributes(history,File.GetAttributes(history)|FileAttributes.ReadOnly);
            try { vm.SelectedFormat=0; vm.Quality=24; Pump(vm.ConvertCommand.ExecuteAsync(null)); Check(item.Status=="Готово" && File.Exists(item.ResultPath),"Export failed because history is read-only"); }
            finally { File.SetAttributes(history,File.GetAttributes(history)&~FileAttributes.ReadOnly); }
        });
        Test("import_cancel_returns_to_idle", () => {
            var importing=new MainViewModel(); var task=importing.ImportAsync([source]);
            Check(importing.IsBusy,"Import did not start"); importing.CancelCommand.Execute(null); Pump(task);
            Check(!importing.IsBusy && importing.Files.Count==0 && importing.Status.Contains("отменён"),"Import cancellation ignored");
        });
        Test("compact_960x640_window", () => {
            window.Width=960; window.Height=640; Dispatcher.UIThread.RunJobs();
            Check(window.Bounds.Width<=960 && window.Bounds.Height<=640,"Minimum size exceeds compact desktop");
            var footer=window.FindControl<Border>("FlowFooter")!;
            Check(footer.TranslatePoint(new Point(0,footer.Bounds.Height),window)!.Value.Y<=640 && window.FindControl<ListBox>("QueueList")!.Bounds.Height>80,"Queue or action bar does not fit compact window");
            window.CaptureRenderedFrame()!.Save(Path.Combine(folder,"compact.png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        });
        Test("queue_continues_after_failed_file", () => {
            var queue=new MainViewModel { OutputFolder=Path.Combine(folder,"queue"),TrimEnd="2" };
            var missing=new QueueItem(info with { Path=Path.Combine(folder,"missing.mkv") }); var valid=new QueueItem(info);
            queue.Files.Add(missing); queue.Files.Add(valid); queue.SelectedFile=missing;
            Pump(queue.ConvertCommand.ExecuteAsync(null));
            Check(missing.Status=="Ошибка" && valid.Status=="Готово","One failure stopped entire queue");
        });
        Test("concurrent_history_preserves_both_queues", () => {
            var secondSource=Path.Combine(folder,"second-source.mkv"); File.Copy(source,secondSource,true);
            var left=new MainViewModel { OutputFolder=Path.Combine(folder,"left"),TrimEnd="2" };
            var right=new MainViewModel { OutputFolder=Path.Combine(folder,"right"),TrimEnd="2" };
            var leftItem=new QueueItem(info); var rightItem=new QueueItem(info with { Path=secondSource });
            left.Files.Add(leftItem); left.SelectedFile=leftItem; right.Files.Add(rightItem); right.SelectedFile=rightItem;
            Pump(Task.WhenAll(left.ConvertCommand.ExecuteAsync(null),right.ConvertCommand.ExecuteAsync(null)));
            Check(leftItem.Status=="Готово" && rightItem.Status=="Готово","Concurrent exports did not finish");
            using var history=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"data/history.json")));
            var rows=history.RootElement.EnumerateArray().ToArray();
            Check(rows.Any(r=>r.GetProperty("output").GetString()==leftItem.ResultPath) && rows.Any(r=>r.GetProperty("output").GetString()==rightItem.ResultPath),"Concurrent history lost a queue");
        });
        Test("hardware_detection_does_not_override_cpu", () => {
            var detecting=new MainViewModel(); var task=detecting.InitializeAsync([]);
            detecting.SelectedEncoder=detecting.Encoders[0]; Pump(task);
            Check(detecting.SelectedEncoder?.Id=="libx264","Hardware detection overrode CPU selection");
        });
        window.Close();
        Console.WriteLine($"RESULT passed={passed} failed={failed}"); return failed==0?0:1;
    }
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); }
    private static void Pump(Task task) {
        var deadline=DateTime.UtcNow.AddSeconds(45);
        while(!task.IsCompleted && DateTime.UtcNow<deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        if(!task.IsCompleted) throw new Exception("Operation timed out");
        task.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
    }
}



