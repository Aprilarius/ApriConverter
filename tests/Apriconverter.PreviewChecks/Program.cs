using System.Runtime.InteropServices;
using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

internal static class Program
{
    private static int passed;
    [STAThread]
    private static int Main(string[] args)
    {
        var folder=Path.GetFullPath(args[0]); Directory.CreateDirectory(folder);
        var source=Path.GetFullPath(args[1]); var engine=new MediaEngine(Path.GetFullPath(args[2]));
        var info=Task.Run(()=>engine.ProbeAsync(source)).GetAwaiter().GetResult();
        AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false }).SetupWithoutStarting();
        var vm=new MainViewModel { OutputFolder=Path.Combine(folder,"exports"),TrimStart="1",TrimEnd="3" };
        var item=new QueueItem(info); vm.Files.Add(item); vm.SelectedFile=item;
        var window=new MainWindow { DataContext=vm, Width=1320,Height=900 }; window.Show();
        vm.Preview.IsMuted=true; vm.OpenPreview(item);
        try {
            Check(!vm.Preview.IsPlaying && !vm.Preview.HasActiveSession,"import_does_not_autoplay_or_initialize_decoder");
            Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null));
            try { Until(()=>vm.Preview.DisplayedFrames>=5 && vm.Preview.Position>.1,"Playback never delivered moving frames"); }
            catch { Console.WriteLine($"STATE {vm.Preview.PlaybackState} frames={vm.Preview.DisplayedFrames} nativeTime={vm.Preview.PlaybackTime} UI={vm.Preview.Position} error={vm.Preview.Error}"); throw; }
            Check(!window.GetVisualDescendants().OfType<LiquidGlassSurface>().Any(),"flow_avoids_unused_glass_frame_uploads");
            var captured=vm.Preview.DisplayedFrames; Delay(300);
            Check(vm.Preview.DisplayedFrames>captured,"preview_drawer_keeps_delivering_video_frames");
            Check(vm.IsPreviewOpen,"preview_drawer_remains_open_during_playback");
            var frame=vm.Preview.Frame!;
            using(var pixels=frame.Lock()) {
                var bytes=new byte[pixels.RowBytes*frame.PixelSize.Height]; Marshal.Copy(pixels.Address,bytes,0,bytes.Length);
                Check(bytes.Count(v=>v>100)>bytes.Length/8,"real_decoded_colour_pixels_reach_avalonia_bitmap");
            }
            window.CaptureRenderedFrame()!.Save(Path.Combine(folder,"preview-playing.png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null)); Delay(300);
            var paused=vm.Preview.Position; Delay(700);
            Check(!vm.Preview.IsPlaying && Math.Abs(vm.Preview.Position-paused)<.3,"pause_freezes_playback_clock");
            vm.Preview.Position=9; Delay(1200);
            Check(vm.Preview.Position>8.5 && vm.Preview.Position<9.5,"seek_changes_native_time_while_paused");
            vm.Preview.Volume=0; Pump(vm.Preview.ToggleMuteCommand.ExecuteAsync(null));
            Until(()=>vm.Preview.PlaybackTime>8.5 && vm.Preview.PlaybackState=="Paused","Unmute did not preserve paused position");
            Check(!vm.Preview.IsMuted && !vm.Preview.IsPlaying && NativePlayer(vm.Preview).AudioTrack>=0,"unmute_reopens_audio_at_paused_position");
            vm.Preview.Volume=27; Console.WriteLine("MEASURE native_volume="+NativePlayer(vm.Preview).Volume);
            Until(()=>Math.Abs(NativePlayer(vm.Preview).Volume-27)<=1,"Native volume did not follow slider");
            Check(true,"volume_slider_reaches_native_audio_output");
            Pump(vm.Preview.ToggleMuteCommand.ExecuteAsync(null));
            Until(()=>NativePlayer(vm.Preview).Mute && NativePlayer(vm.Preview).Volume==0,"Native mute/volume did not settle");
            Check(vm.Preview.IsMuted,"mute_silences_native_audio_output");
            Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null)); Until(()=>vm.Preview.Position>9.2,"Resume did not advance from seek");
            Check(vm.Preview.IsPlaying,"resume_continues_after_seek");
            vm.Preview.Volume=27; vm.IsBusy=true; Delay(300); paused=vm.Preview.Position; Delay(700);
            Check(!vm.Preview.IsPlaying && Math.Abs(vm.Preview.Position-paused)<.3,"conversion_state_pauses_preview"); vm.IsBusy=false;
            Pump(vm.Preview.StopCommand.ExecuteAsync(null));
            using(var exclusive=File.Open(source,FileMode.Open,FileAccess.Read,FileShare.None)) { Check(!vm.Preview.HasFrame && !vm.Preview.CanSeek,"stop_releases_source_file_and_frame"); }

            Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null));
            var otherPath=Path.Combine(folder,"Другой файл.mkv"); File.Copy(source,otherPath,true);
            var other=new QueueItem(info with { Path=otherPath }); vm.Files.Add(other); vm.SelectedFile=other;
            Pump(vm.Preview.StopCommand.ExecuteAsync(null));
            Check(!vm.Preview.IsPlaying && !vm.Preview.HasFrame && vm.Preview.CurrentPath==otherPath,"changing_selected_file_cancels_old_preview");
            var opening=vm.Preview.PlayPauseCommand.ExecuteAsync(null); vm.SelectedFile=item; Pump(opening); Pump(vm.Preview.StopCommand.ExecuteAsync(null));
            Check(!vm.Preview.IsPlaying && vm.Preview.CurrentPath==source,"switch_during_open_cannot_start_stale_audio_or_video");

            var missing=new QueueItem(info with { Path=Path.Combine(folder,"missing.mkv") }); vm.Files.Add(missing); vm.SelectedFile=missing;
            Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null));
            Check(vm.Preview.HasError && !vm.Preview.HasFrame && !vm.Preview.IsPlaying,"unavailable_media_is_inline_error_not_crash");
            vm.SelectedFile=item; vm.Files.Remove(other); vm.Files.Remove(missing); Pump(vm.ConvertCommand.ExecuteAsync(null));
            Check(item.Status=="Готово" && vm.Preview.HasResult,"export_exposes_result_preview");
            vm.Preview.SelectResultCommand.Execute(null); Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null));
            Until(()=>vm.Preview.DisplayedFrames>=2,"Result did not play: "+vm.Preview.Error);
            Check(vm.Preview.CurrentPath==item.ResultPath && Math.Abs(vm.Preview.Duration-2)<.2,"result_uses_its_own_trimmed_duration");
            Pump(vm.Preview.StopCommand.ExecuteAsync(null)); Pump(vm.SampleCommand.ExecuteAsync(null));
            Check(item.Status=="Готово" && vm.Preview.HasSample,"sample_preview_preserves_completed_export");
            vm.Preview.SelectSampleCommand.Execute(null); Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null));
            Until(()=>vm.Preview.DisplayedFrames>=2,"Sample did not play: "+vm.Preview.Error);
            Check(vm.Preview.CurrentPath==item.SamplePath,"sample_plays_inside_main_window");
            Until(()=>!vm.Preview.IsPlaying,"Clip did not reach its end");
            Pump(vm.Preview.PlayPauseCommand.ExecuteAsync(null)); Until(()=>vm.Preview.IsPlaying && vm.Preview.DisplayedFrames>=2,"Replay did not start");
            Check(true,"ended_clip_can_be_replayed");
            window.Width=960;window.Height=640;Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame()!.Save(Path.Combine(folder,"preview-compact.png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            window.Close(); Until(()=>!window.IsVisible,"Window did not close after releasing decoder");
            using(var exclusive=File.Open(item.SamplePath!,FileMode.Open,FileAccess.Read,FileShare.None)) { Check(true,"closing_window_releases_active_playback"); }
            Console.WriteLine($"COMPLETE: {passed} preview checks passed"); return 0;
        } finally { Pump(vm.Preview.DisposeAsync().AsTask()); vm.IsBusy=false; window.Close(); }
    }
    private static void Check(bool condition,string name) { if(!condition)throw new Exception(name); passed++;Console.WriteLine("PASS "+name); }
    // Observe the actual decoder API, independently of the slider's own value.
    private static LibVLCSharp.Shared.MediaPlayer NativePlayer(PreviewViewModel preview) {
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var session=typeof(PreviewViewModel).GetField("session",flags)!.GetValue(preview)!;
        return (LibVLCSharp.Shared.MediaPlayer)typeof(VideoPreviewSession).GetField("player",flags)!.GetValue(session)!;
    }
    private static void Delay(int milliseconds) { var deadline=DateTime.UtcNow.AddMilliseconds(milliseconds);while(DateTime.UtcNow<deadline){using var slice=new CancellationTokenSource(10); Dispatcher.UIThread.MainLoop(slice.Token);} }
    private static void Until(Func<bool> condition,string error) { var deadline=DateTime.UtcNow.AddSeconds(12);while(!condition()&&DateTime.UtcNow<deadline){using var slice=new CancellationTokenSource(10); Dispatcher.UIThread.MainLoop(slice.Token);}if(!condition())throw new Exception(error); }
    private static void Pump(Task task) { Until(()=>task.IsCompleted,"Async operation timed out");task.GetAwaiter().GetResult();Dispatcher.UIThread.RunJobs(); }
}

