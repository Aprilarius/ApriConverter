using Apriconverter.Core;
using Apriconverter.Desktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;

internal static class SubtitleUiChecks
{
    public static void Run(Action<bool,string> check, Action<Task> pump, string tools, string root)
    {
        void Test(bool ok,string name) => check(ok,"subtitle_"+name);
        T Await<T>(Task<T> task) { pump(task); return task.GetAwaiter().GetResult(); }
        var folder=Path.Combine(root,"subtitles");Directory.CreateDirectory(folder);
        var text=Path.Combine(folder,"Готово & ; captions.srt");
        File.WriteAllText(text,"1\n00:00:00,400 --> 00:00:01,200\nПривет · Hello · Salam · Ciao · Hallo\n\n2\n00:00:01,500 --> 00:00:02,300\nSecond line\n");
        Test(SrtDocument.Read(text).Cues.Count==2,"strict_utf8_and_five_language_text");
        var invalidIndex=0;
        foreach(var invalid in new[]{"1\n00:00:01,000 --> 00:00:00,500\nx", "1\n00:61:00,000 --> 00:62:00,000\nx", "1\n00:00:00,000 --> 00:00:01,000\n\0", "1\n00:00:00,000 --> 00:00:00,000\nx"}) { bool failed=false;try{SrtDocument.Parse(invalid);}catch(ArgumentException){failed=true;}Test(failed,"invalid_srt_"+(invalidIndex++)); }
        var utf16=Path.Combine(folder,"utf16.srt");File.WriteAllText(utf16,SrtDocument.Read(text).Content,System.Text.Encoding.Unicode);Test(SrtDocument.Read(utf16).Cues.Count==2,"utf16_bom_accepted");
        var invalidEncoding=Path.Combine(folder,"invalid.srt");File.WriteAllBytes(invalidEncoding,[0xff,0xff,0xff]);bool encoding=false;try{SrtDocument.Read(invalidEncoding);}catch(ArgumentException){encoding=true;}Test(encoding,"invalid_encoding_rejected");
        var oversized=Path.Combine(folder,"oversized.srt");using(var file=File.Create(oversized))file.SetLength(SrtDocument.MaximumBytes+1L);bool large=false;try{SrtDocument.Read(oversized);}catch(ArgumentException){large=true;}Test(large,"oversize_rejected_before_read");
        var engine=new MediaEngine(tools);var source=Path.Combine(folder,"source.mkv");
        pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-f","lavfi","-i","testsrc2=size=160x90:rate=10:duration=3","-f","lavfi","-i","sine=frequency=440:duration=3","-i",text,"-map","0:v","-map","1:a","-map","2:s","-c:v","libx264","-preset","ultrafast","-c:a","aac","-c:s","srt","-disposition:a:0","default","-metadata:s:s:0","language=rus","-metadata:s:s:0","title=Готово","-disposition:s:0","forced+default",source]));
        var original=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source));var service=new SubtitleService(tools);
        var tracks=Await(service.ReadTracksAsync(source));Test(tracks.Count==1&&tracks[0].IsForced&&tracks[0].IsDefault&&tracks[0].Title=="Готово","structured_track_metadata");
        var output=Path.Combine(folder,"output");string? extracted=null;pump(Task.Run(async()=>extracted=await service.ExtractAsync(source,0,output)));Test(SrtDocument.Read(extracted!).Cues.Count==2,"extract_srt_actual_text");
        foreach(var container in new[]{LosslessContainer.Mkv,LosslessContainer.Mp4}) {
            var plan=Await(service.AnalyzeAsync(source,new([0],container,text,"eng",true,true)));
            string? result=null;pump(Task.Run(async()=>result=await service.ExportAsync(plan,output)));var after=Await(service.ReadTracksAsync(result!));
            Test(after.Count==2&&after[0].IsForced&&!after[0].IsDefault&&after[1].IsDefault&&after[1].Language=="eng","actual_"+container+"_flags_language_and_streams");
            Test(after[0].Codec==(container==LosslessContainer.Mp4?"mov_text":"subrip"),"actual_"+container+"_subtitle_codec");
        }
        var removed=Await(service.AnalyzeAsync(source,new([],LosslessContainer.Mkv)));string? without=null;pump(Task.Run(async()=>without=await service.ExportAsync(removed,output)));Test(Await(service.ReadTracksAsync(without!)).Count==0,"explicit_remove_all_subtitles");
        bool conversion=false;try{Await(service.AnalyzeAsync(source,new([0],LosslessContainer.Mp4,text)));}catch(ArgumentException){conversion=true;}Test(conversion,"mp4_conversion_requires_explicit_consent");
        bool noChange=false;try{Await(service.AnalyzeAsync(source,new([0],LosslessContainer.Mkv)));}catch(ArgumentException){noChange=true;}Test(noChange,"no_op_not_published");
        var stale=Await(service.AnalyzeAsync(source,new([0],LosslessContainer.Mkv,text)));File.AppendAllText(text,"\n");bool changed=false;try{Await(service.ExportAsync(stale,output));}catch(InvalidOperationException){changed=true;}Test(changed,"changed_external_srt_blocked");
        var noDefault=Path.Combine(folder,"no-default.mkv");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",source,"-map","0","-c","copy","-disposition:a:0","0",noDefault]));bool defaultBlocked=false;try{Await(service.AnalyzeAsync(noDefault,new([0],LosslessContainer.Mp4,text,"eng",true,true)));}catch(ArgumentException){defaultBlocked=true;}Test(defaultBlocked,"mp4_incompatible_audio_default_blocked_before_export");
        var attached=Path.Combine(folder,"attached.mkv");var attachment=Path.Combine(folder,"resource.bin");File.WriteAllBytes(attachment,[1,3,5,7,9]);
        pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",source,"-map","0","-c","copy","-attach",attachment,"-metadata:s:t:0","filename=resource.bin","-metadata:s:t:0","mimetype=application/octet-stream",attached]));
        var attachedPlan=Await(service.AnalyzeAsync(attached,new([],LosslessContainer.Mkv)));var attachedResult=Await(service.ExportAsync(attachedPlan,output));
        var description=Await(engine.RunToolAsync(engine.Ffprobe,["-v","error","-show_streams","-of","json",attachedResult]));Test(description.Contains("resource.bin")&&description.Contains("attachment"),"actual_attachment_retained_with_hash_proof");
        using(var cancellation=new CancellationTokenSource()){cancellation.Cancel();bool cancelled=false;try{Await(service.ExportAsync(attachedPlan,output,token:cancellation.Token));}catch(OperationCanceledException){cancelled=true;}Test(cancelled,"cancelled_export_not_published");}
        var longSrt=Path.Combine(folder,"long.srt");File.WriteAllText(longSrt,"1\n00:00:00,000 --> 00:00:20,000\nToo long\n");bool beyond=false;try{Await(service.AnalyzeAsync(source,new([0],LosslessContainer.Mkv,longSrt)));}catch(ArgumentException){beyond=true;}Test(beyond,"srt_beyond_video_rejected");
        var vm=new MainViewModel(tools,Path.Combine(folder,"state")){OutputFolder=Path.Combine(folder,"ui-output")};
        try{
            pump(vm.ImportAsync([source]));var item=vm.Files.Single();var profile=new EncodeOptions(vm.OutputFolder,Quality:24);item.Profile=profile;item.RefreshProfile();
            using(var editor=vm.CreateSubtitleEditor(item)){
                pump(editor.LoadCommand.ExecuteAsync(null));editor.ExternalSrt=text;editor.ExternalLanguage="eng";editor.ExternalDefault=true;
                Test(editor.Tracks.Count==1&&!editor.CanSave,"editor_draft_requires_analysis");pump(editor.AnalyzeCommand.ExecuteAsync(null));Test(editor.CanSave,"editor_preflight_enables_save");
                editor.Tracks[0].IsSelected=false;Test(!editor.CanSave,"track_edit_invalidates_plan");pump(editor.AnalyzeCommand.ExecuteAsync(null));
                var window=new SubtitleWindow{DataContext=editor,Width=620,Height=480};window.Show();
                try{foreach(var language in UiText.Languages){UiText.Current.SetLanguage(language.Code);foreach(var theme in new[]{ThemeVariant.Dark,ThemeVariant.Light}){Application.Current!.RequestedThemeVariant=theme;Avalonia.Threading.Dispatcher.UIThread.RunJobs();using var frame=window.CaptureRenderedFrame()!;frame.Save(Path.Combine(folder,"subtitles-"+language.Code+"-"+theme+".png"),Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);}}}
                finally{window.Close();UiText.Current.SetLanguage("ru");}
                pump(editor.SaveCommand.ExecuteAsync(null));Test(File.Exists(editor.ResultPath)&&!editor.CanSave,"editor_saves_new_validated_result");Test(item.Profile==profile&&item.ResultPath==null,"ordinary_profile_and_result_preserved");
            }
            UiText.Current.SetLanguage("de");var row=new SubtitleTrackItem(tracks[0]);Test(LocalizedDisplayConverter.Display(row).Contains("Готово"),"raw_track_title_not_translated");UiText.Current.SetLanguage("ru");
        }finally{vm.ReleaseResources();}
        var ass=Path.Combine(folder,"styled.ass");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",extracted!,"-c:s","ass",ass]));
        var styled=Path.Combine(folder,"styled.mkv");var font=Path.Combine(AppContext.BaseDirectory,"fonts","Onest-Regular.ttf");
        pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",source,"-i",ass,"-map","0:v","-map","0:a","-map","1:s","-c","copy","-attach",font,"-metadata:s:t:0","filename=Onest.ttf","-metadata:s:t:0","mimetype=application/x-truetype-font",styled]));
        var styledPlan=Await(service.AnalyzeAsync(styled,new([0],LosslessContainer.Mkv,text)));var styledResult=Await(service.ExportAsync(styledPlan,output));Test(Await(service.ReadTracksAsync(styledResult))[0].Codec=="ass","ass_and_attached_font_copied_without_conversion");
        bool fonts=false;try{Await(service.ExtractAsync(styled,0,output));}catch(ArgumentException){fonts=true;}Test(fonts,"standalone_ass_with_required_fonts_not_silently_incomplete");
        var standalone=Path.Combine(folder,"standalone-ass.mkv");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",styled,"-map","0:v","-map","0:a","-map","0:s","-c","copy",standalone]));var extractedAss=Await(service.ExtractAsync(standalone,0,output));Test(Path.GetExtension(extractedAss)==".ass"&&File.ReadAllText(extractedAss).Contains("[V4+ Styles]"),"ass_extract_preserves_ass_format");
        // Own tiny PGS fixture, following the segment layout read by FFmpeg pgssubdec.c.
        var sup=Path.Combine(folder,"bitmap.sup");var bitmap=new List<byte>();
        void Segment(byte type,byte[] data,uint pts){bitmap.AddRange([0x50,0x47,(byte)(pts>>24),(byte)(pts>>16),(byte)(pts>>8),(byte)pts,0,0,0,0,type,(byte)(data.Length>>8),(byte)data.Length]);bitmap.AddRange(data);}
        Segment(0x16,[0,160,0,90,0x10,0,0,0x80,0,0,1,0,0,0,0,0,10,0,60],90000);
        Segment(0x17,[1,0,0,10,0,60,0,20,0,4],90000);Segment(0x14,[0,0,1,235,128,128,255],90000);
        var rle=Enumerable.Range(0,4).SelectMany(_=>Enumerable.Repeat((byte)1,20).Concat(new byte[]{0,0})).ToArray();
        Segment(0x15,new byte[]{0,0,0,0xc0,0,0,(byte)(rle.Length+4),0,20,0,4}.Concat(rle).ToArray(),90000);Segment(0x80,[],90000);
        Segment(0x16,[0,160,0,90,0x10,0,1,0,0,0,0],180000);Segment(0x80,[],180000);File.WriteAllBytes(sup,bitmap.ToArray());
        var graphic=Path.Combine(folder,"graphic.mkv");pump(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",source,"-i",sup,"-map","0:v","-map","0:a","-map","1:s","-c","copy",graphic]));
        var graphicPlan=Await(service.AnalyzeAsync(graphic,new([0],LosslessContainer.Mkv,text)));var graphicResult=Await(service.ExportAsync(graphicPlan,output));Test(Await(service.ReadTracksAsync(graphicResult))[0].Codec=="hdmv_pgs_subtitle","graphic_pgs_stream_copy_without_ocr");
        string Render(string path)=>Await(engine.RunToolAsync(engine.Ffmpeg,["-v","error","-xerror","-nostdin","-i",path,"-filter_complex","[0:v][0:s:0]overlay","-t","2.5","-an","-sn","-f","framemd5","-"]));Test(Render(graphic)==Render(graphicResult),"graphic_pgs_decoded_overlay_unchanged");
        bool ocr=false;try{Await(service.ExtractAsync(graphic,0,output));}catch(ArgumentException){ocr=true;}Test(ocr,"graphics_not_misrepresented_as_text");
        bool graphicMp4=false;try{Await(service.AnalyzeAsync(graphic,new([0],LosslessContainer.Mp4,text,"eng",true,true)));}catch(ArgumentException){graphicMp4=true;}Test(graphicMp4,"graphic_to_mp4_text_blocked");
        Test(original.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source))),"source_immutable");Test(!Directory.EnumerateDirectories(output,".apri-job-*").Any(),"owned_stages_cleaned");
    }
}
