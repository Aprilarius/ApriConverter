using Apriconverter.Core;
using Apriconverter.Core.Processing;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;

internal static class SubtitleBurnUiChecks
{
    public static void Run(Action<bool,string> check,Action<Task> pump,string tools,string root)
    {
        void Test(bool ok,string name)=>check(ok,"subtitle_burn_"+name);
        T Await<T>(Task<T> task){pump(task);return task.GetAwaiter().GetResult();}
        var folder=Path.Combine(root,"subtitle-burn & ' ; [test]");Directory.CreateDirectory(folder);
        var srt=Path.Combine(folder,"caption ' : [ ] ; &.srt");File.WriteAllText(srt,"1\n00:00:00,400 --> 00:00:01,200\nПривет Hello Salam Ciao Hallo\n\n2\n00:00:01,500 --> 00:00:02,300\nƏə Ğğ Şş Çç İı Öö Üü\nSecond line\n");
        var engine=new MediaEngine(tools);var source=Path.Combine(folder,"black.mkv");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-f","lavfi","-i","color=black:size=640x360:rate=25:duration=3","-f","lavfi","-i","sine=frequency=440:duration=3","-map","0:v","-map","1:a","-c:v","libx264","-preset","ultrafast","-c:a","aac",source]));
        var original=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source));var output=Path.Combine(folder,"output");var context=new ProcessingContext(tools,Path.Combine(folder,"state"),Path.Combine(folder,"downloads"));var service=new SubtitleBurnService(context,new EncodingResources(2,System.Diagnostics.ProcessPriorityClass.Normal));
        var baseOptions=new EncodeOptions(output,Encoder:"auto",Quality:23,Start:.8,End:2.6,Resolution:"Same as source",Preset:"Balanced");
        var results=new List<string>();
        foreach(var route in new[]{"h264-quality","h264-size","mkv","hevc","av1","mov","avi"}){
            var options=route switch{"h264-size"=>baseOptions with{TargetMegabytes=1},"mkv"=>baseOptions with{Format=4},"hevc"=>baseOptions with{Format=2},"av1"=>baseOptions with{Format=3},"mov"=>baseOptions with{Format=5},"avi"=>baseOptions with{Format=6},_=>baseOptions};
            var plan=Await(service.AnalyzeAsync(source,srt,options));Test(plan.Options.Encoder=="libx264"&&plan.RequestedOptions.Encoder=="auto","explicit_cpu_route_"+route);
            var result=Await(service.ExportAsync(plan,output));results.Add(result);var info=Await(engine.ProbeAsync(result));Test(info.Width==640&&info.Height==360&&info.AudioTracks==1&&info.SubtitleTracks==0&&!info.IsHdr,"actual_streams_"+route);
            int Pixels(double time){var raw=Path.Combine(folder,route+"-"+time.ToString(System.Globalization.CultureInfo.InvariantCulture)+".gray");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-ss",EncodeRules.Number(time),"-i",result,"-map","0:V:0","-frames:v","1","-vf","format=gray","-f","rawvideo",raw]));return File.ReadAllBytes(raw).Count(x=>x>160);}
            var first=Pixels(.1);var gap=Pixels(.5);var second=Pixels(.9);Test(first>100&&gap<10&&second>100,"decoded_text_timing_and_trim_"+route);
            var png=Path.Combine(folder,"frame-"+route+".png");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-ss","0.9","-i",result,"-frames:v","1",png]));
        }
        var rotated=Path.Combine(folder,"rotated.mp4");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-display_rotation:v:0","90","-i",source,"-map","0","-c","copy",rotated]));using(var rotation=System.Text.Json.JsonDocument.Parse(Await(engine.RunToolAsync(engine.Ffprobe,["-v","error","-select_streams","V:0","-show_entries","stream_side_data=rotation","-of","json",rotated])))){Test(rotation.RootElement.GetProperty("streams")[0].GetProperty("side_data_list")[0].GetProperty("rotation").GetInt32()==90,"fixture_has_real_rotation_matrix");}var rotatedPlan=Await(service.AnalyzeAsync(rotated,srt,baseOptions));var portrait=Await(service.ExportAsync(rotatedPlan,output));var portraitInfo=Await(engine.ProbeAsync(portrait));Test(portraitInfo.Width==360&&portraitInfo.Height==640,"rotation_applied_before_text_render");
        var portraitPixels=Path.Combine(folder,"portrait.gray");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-ss","0.1","-i",portrait,"-frames:v","1","-vf","format=gray","-f","rawvideo",portraitPixels]));var pixels=File.ReadAllBytes(portraitPixels);Test(pixels.Length==360*640&&pixels.Take(360*80).All(x=>x<160)&&pixels.Skip(360*560).Count(x=>x>160)>100,"portrait_text_position_and_glyphs");
        bool remux=false;try{Await(service.AnalyzeAsync(source,srt,baseOptions with{StreamCopy=true,Format=1}));}catch(ArgumentException){remux=true;}Test(remux,"remux_not_silently_encoded");
        bool empty=false;try{Await(service.AnalyzeAsync(source,srt,baseOptions with{Start=2.4,End=2.9}));}catch(ArgumentException){empty=true;}Test(empty,"empty_range_not_published");
        var hdr=Path.Combine(folder,"hdr.mkv");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",source,"-map","0","-c","copy","-color_trc","smpte2084","-color_primaries","bt2020","-colorspace","bt2020nc",hdr]));
        bool hdrBlocked=false;try{Await(service.AnalyzeAsync(hdr,srt,baseOptions with{ToneMapHdr=false}));}catch(ArgumentException){hdrBlocked=true;}Test(hdrBlocked,"unmapped_hdr_blocked");
        var hdrPlan=Await(service.AnalyzeAsync(hdr,srt,baseOptions with{ToneMapHdr=true}));var hdrResult=Await(service.ExportAsync(hdrPlan,output));var hdrInfo=Await(engine.ProbeAsync(hdrResult));Test(!hdrInfo.IsHdr&&hdrInfo.ColorTransfer=="bt709","actual_hdr_to_sdr_with_burn_in");
        var muted=Await(service.AnalyzeAsync(source,srt,baseOptions with{MuteAudio=true}));var mutedResult=Await(service.ExportAsync(muted,output));Test(Await(engine.ProbeAsync(mutedResult)).AudioTracks==0,"explicit_mute_preserved");
        var embedded=Path.Combine(folder,"embedded.mkv");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",source,"-i",srt,"-map","0","-map","1:s","-c","copy",embedded]));bool drop=false;try{Await(service.AnalyzeAsync(embedded,srt,baseOptions));}catch(ArgumentException){drop=true;}Test(drop,"embedded_tracks_need_explicit_drop");
        var embeddedPlan=Await(service.AnalyzeAsync(embedded,srt,baseOptions with{DropSubtitles=true}));Test(embeddedPlan.Options.DropSubtitles,"explicit_drop_is_visible_option");
        var stale=Await(service.AnalyzeAsync(source,srt,baseOptions));File.AppendAllText(srt,"\n");bool staleRejected=false;try{Await(service.ExportAsync(stale,output));}catch(InvalidOperationException){staleRejected=true;}Test(staleRejected,"changed_srt_blocked");
        var vm=new MainViewModel(tools,Path.Combine(folder,"ui-state")){OutputFolder=Path.Combine(folder,"ui-output")};
        try{pump(vm.ImportAsync([source]));var item=vm.Files.Single();item.Profile=baseOptions with{OutputFolder=vm.OutputFolder,Encoder="libx264"};item.RefreshProfile();var applied=item.Profile;
            using(var editor=vm.CreateSubtitleBurnEditor(item)){
                Test(!editor.CanAnalyze,"empty_srt_disables_analysis");
                var emptyWindow=new SubtitleBurnWindow{DataContext=editor,Width=620,Height=480};emptyWindow.Show();
                try{Avalonia.Threading.Dispatcher.UIThread.RunJobs();using var frame=emptyWindow.CaptureRenderedFrame()!;frame.Save(Path.Combine(folder,"burn-required-empty.png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);}finally{emptyWindow.Close();}editor.ExternalSrt="  ";Test(!editor.CanAnalyze,"blank_srt_disables_analysis");editor.ExternalSrt=srt;Test(editor.CanAnalyze,"selected_srt_enables_analysis");Test(!editor.CanSave,"draft_before_analysis");pump(editor.AnalyzeCommand.ExecuteAsync(null));Test(editor.CanSave,"analyzed_plan_can_save");
                var window=new SubtitleBurnWindow{DataContext=editor,Width=620,Height=480};window.Show();try{foreach(var lang in UiText.Languages){UiText.Current.SetLanguage(lang.Code);Test(window.FindControl<TextBox>("ExternalSrtBox")!.PlaceholderText?.ToString()==UiText.T("Путь к SRT · обязательно"),"required_srt_placeholder_"+lang.Code);if(lang.Code!="ru")Test(!System.Text.RegularExpressions.Regex.IsMatch(LocalizedDisplayConverter.Display(editor.Summary),"[А-Яа-яЁё]"),"summary_fully_translated_"+lang.Code);foreach(var theme in new[]{ThemeVariant.Dark,ThemeVariant.Light}){Application.Current!.RequestedThemeVariant=theme;Avalonia.Threading.Dispatcher.UIThread.RunJobs();using var frame=window.CaptureRenderedFrame()!;frame.Save(Path.Combine(folder,"burn-"+lang.Code+"-"+theme+".png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);}}}finally{window.Close();UiText.Current.SetLanguage("ru");}
                pump(editor.SampleCommand.ExecuteAsync(null));Test(File.Exists(editor.SamplePath)&&editor.CanPreview,"sample_is_real_validated_video");pump(editor.SaveCommand.ExecuteAsync(null));Test(File.Exists(editor.ResultPath),"editor_exports_video");Test(item.Profile==applied&&item.ResultPath==null&&item.SamplePath==null,"ordinary_profile_and_outputs_preserved");
            }
        }finally{vm.ReleaseResources();}
        Test(original.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source))),"source_immutable");Test(!Directory.EnumerateDirectories(output,".apri-job-*").Any(),"owned_stages_cleaned");
    }
}
