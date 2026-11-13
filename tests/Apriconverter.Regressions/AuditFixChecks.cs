using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apriconverter.Core;
using Apriconverter.Core.Processing;

internal static class AuditFixChecks
{
    public static void Run(Action<string, Action> test, string tools, string root)
    {
        var folder = Path.Combine(root, "audit-fixes"); Directory.CreateDirectory(folder);
        var engine = new MediaEngine(tools);
        void Run(params string[] args) => engine.RunToolAsync(engine.Ffmpeg, args).GetAwaiter().GetResult();
        static T Await<T>(Task<T> task) => task.GetAwaiter().GetResult();
        static void Require(bool value, string detail) { if (!value) throw new Exception(detail); }
        var source = Path.Combine(folder, "source.mkv");
        const string videoTitle = "Видео Ə İ — Main";
        const string audioTitle = "Голос ü — Voice";
        Run("-v","error","-nostdin","-n","-f","lavfi","-i","testsrc2=size=160x90:rate=10:duration=4",
            "-f","lavfi","-i","sine=frequency=440:duration=4","-f","lavfi","-i","sine=frequency=880:duration=4",
            "-map","0:v","-map","1:a","-map","2:a","-c:v","libx264","-threads","2","-preset","ultrafast","-g","10","-bf","0","-c:a","aac",
            "-color_primaries","bt709","-color_trc","bt709","-colorspace","bt709","-color_range","tv",
            "-metadata:s:v:0","title="+videoTitle,"-metadata:s:v:0","language=eng","-metadata:s:a:0","title="+audioTitle,
            "-metadata:s:a:0","language=eng","-metadata:s:a:1","language=rus","-disposition:v:0","default","-disposition:a:0","default","-disposition:a:1","0",source);
        var original = SHA256.HashData(File.ReadAllBytes(source));
        var srt = Path.Combine(folder,"caption.srt"); File.WriteAllText(srt,"1\n00:00:02,000 --> 00:00:03,500\nCaption Ə\n");
        static string Tag(JsonElement stream, string key) {
            if (!stream.TryGetProperty("tags", out var tags)) return "";
            foreach(var tag in tags.EnumerateObject()) if(tag.Name.Equals(key,StringComparison.OrdinalIgnoreCase)) return tag.Value.ToString();
            return "";
        }
        void Titles(string path, bool audio = true) {
            using var data = JsonDocument.Parse(Await(engine.RunToolAsync(engine.Ffprobe,["-v","error","-show_streams","-of","json",path])));
            foreach(var type in audio ? new[]{"video","audio"} : new[]{"video"}) {
                var stream=data.RootElement.GetProperty("streams").EnumerateArray().First(s=>s.GetProperty("codec_type").GetString()==type);
                var name=Tag(stream,"title"); if(name.Length==0) name=Tag(stream,"handler_name");
                Require(name==(type=="video"?videoTitle:audioTitle),"Lost "+type+" title: "+name);
            }
            if(audio) Require(Await(engine.ProbeAsync(path)).AudioStreams[0].Title==audioTitle,"Probe lost canonical audio title");
        }
        var subtitle = new SubtitleService(tools);
        foreach(var container in new[]{LosslessContainer.Mkv,LosslessContainer.Mp4}) {
            test("audit_subtitle_retains_video_audio_titles_"+container,()=>{
                var plan=Await(subtitle.AnalyzeAsync(source,new([],container,srt,"eng",true,true)));
                Titles(Await(subtitle.ExportAsync(plan,Path.Combine(folder,"subtitle-"+container))));
            });
            test("audit_lossless_cut_retains_titles_"+container,()=>{
                var cut=new LosslessCutService(tools); var plan=Await(cut.AnalyzeAsync(source,0,2,container));
                Titles(Await(cut.ExportAsync(plan,Path.Combine(folder,"cut-"+container))).Path);
            });
            test("audit_prune_retains_titles_"+container,()=>{
                var prune=new AudioPruneService(tools); var plan=Await(prune.AnalyzeAsync(source,[0],false,0,container));
                Titles(Await(prune.ExportAsync(plan,Path.Combine(folder,"prune-"+container))).Path);
            });
        }
        var mp4=Path.Combine(folder,"titled.mp4");
        Run("-v","error","-nostdin","-n","-i",source,"-i",srt,"-map","0:v","-map","0:a","-map","1:s","-c","copy","-c:s","mov_text",
            "-metadata:s:v:0","handler_name="+videoTitle,"-metadata:s:a:0","handler_name="+audioTitle,"-metadata:s:s:0","handler_name=CaptionTitle Ə",
            "-metadata:s:s:0","language=eng","-disposition:s:0","default","-movflags","+faststart",mp4);
        test("audit_remux_mp4_to_mkv_canonical_titles",()=>{
            var input=Path.Combine(folder,"remux-audio.mp4");
            Run("-v","error","-nostdin","-n","-i",mp4,"-map","0:v","-map","0:a","-c","copy","-movflags","+faststart",input);
            var result=Await(engine.EncodeAsync(Await(engine.ProbeAsync(input)),new EncodeOptions(Path.Combine(folder,"remux"),StreamCopy:true,Format:1),null));
            Titles(result);

        });
        test("audit_custom_audio_handler_named_VideoHandler_is_preserved",()=>{
            var input=Path.Combine(folder,"custom-handler.mp4");
            Run("-v","error","-nostdin","-n","-i",mp4,"-map","0:v","-map","0:a:0","-c","copy","-metadata:s:a:0","handler_name=VideoHandler","-movflags","+faststart",input);
            Require(Await(engine.ProbeAsync(input)).AudioStreams[0].Title=="VideoHandler","A video default name is a custom audio title");
        });
        test("audit_subtitle_mp4_to_mkv_custom_title_conversion",()=>{
            var plan=Await(subtitle.AnalyzeAsync(mp4,new([0],LosslessContainer.Mkv,srt,"eng",false,true)));
            var result=Await(subtitle.ExportAsync(plan,Path.Combine(folder,"reverse"))); Titles(result);
            Require(Await(subtitle.ReadTracksAsync(result))[0].Title=="CaptionTitle Ə","Converted subtitle title changed");
        });
        foreach(var offset in new[]{0,1}) {
            var delayed=Path.Combine(folder,"offset-"+offset+".mkv");
            Run("-v","error","-nostdin","-n","-itsoffset",offset.ToString(CultureInfo.InvariantCulture),"-f","lavfi","-i","color=black:size=160x90:rate=10:duration="+(4-offset),
                "-f","lavfi","-i","sine=duration=4","-map","0:v","-map","1:a","-c:v","libx264","-threads","2","-preset","ultrafast","-bf","0","-c:a","aac","-disposition:a:0","default",delayed);
            foreach(var container in new[]{LosslessContainer.Mkv,LosslessContainer.Mp4}) test("audit_srt_uses_video_end_offset_"+offset+"_"+container,()=>{
                var plan=Await(subtitle.AnalyzeAsync(delayed,new([],container,srt,"eng",true,true)));
                Require(File.Exists(Await(subtitle.ExportAsync(plan,Path.Combine(folder,"delay-"+offset+"-"+container)))),"No subtitle output");
            });
        }
        test("audit_srt_beyond_video_with_longer_audio_rejected",()=>{
            var input=Path.Combine(folder,"long-audio.mkv");
            Run("-v","error","-nostdin","-n","-i",source,"-f","lavfi","-i","sine=duration=6","-map","0:v","-map","1:a","-c:v","copy","-c:a","aac",input);
            var late=Path.Combine(folder,"late.srt");File.WriteAllText(late,"1\n00:00:04,500 --> 00:00:05,500\nToo late\n");
            var plan=Await(subtitle.AnalyzeAsync(input,new([],LosslessContainer.Mkv,late,"eng",true,true)));
            var output=Path.Combine(folder,"late-output");bool rejected=false;
            try{Await(subtitle.ExportAsync(plan,output));}catch(InvalidOperationException){rejected=true;}
            Require(rejected&&!Directory.EnumerateFiles(output).Any()&&!Directory.EnumerateDirectories(output).Any(),"Late SRT published or staging leaked");
        });
        var fragmented=Path.Combine(folder,"fragment.mp4");
        Run("-v","error","-nostdin","-n","-i",mp4,"-map","0:v","-map","0:a","-c","copy","-movflags","+frag_keyframe+empty_moov",fragmented);
        using var server = new LocalMediaServer();
        var context = new ProcessingContext(tools,Path.Combine(folder,"download-state"),Path.Combine(folder,"downloads-valid"));
        foreach(var kind in new[]{"invalid","fragment","valid","blocked"}) test("audit_download_publication_gate_"+kind,()=>{
            var testContext=new ProcessingContext(tools,Path.Combine(folder,"download-state-"+kind),Path.Combine(folder,"downloads-"+kind));
            Directory.CreateDirectory(testContext.DownloadDirectory);
            var body=kind=="invalid"?Encoding.ASCII.GetBytes("INVALID SYNTHETIC MP4"):File.ReadAllBytes(kind=="fragment"?fragmented:mp4);
            server.Set(body,kind=="blocked"?403:200);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var countBefore=Directory.EnumerateFiles(testContext.DownloadDirectory).Count();
            DownloadResult? result=null;bool rejected=false;
            try{result=Await(testContext.Downloader.DownloadAsync(server.Url+kind+".mp4","Best",null,timeout.Token));}catch(InvalidOperationException){rejected=true;}
            Require(kind=="valid"?!rejected&&result!=null:rejected&&result==null,"Wrong download gate outcome");
            Require(!Directory.EnumerateDirectories(testContext.DownloadDirectory,".nexa-download-*").Any(),"Download staging leaked");
            if(result!=null) { Mp4Inspector.Validate(result.OutputPath); Require(SHA256.HashData(body).SequenceEqual(SHA256.HashData(File.ReadAllBytes(result.OutputPath))),"Download bytes changed"); }
            else Require(Directory.EnumerateFiles(testContext.DownloadDirectory).Count()==countBefore,"Invalid download published");
        });
        test("audit_download_collision_preserves_existing_result",()=>{
            var first=Directory.EnumerateFiles(context.DownloadDirectory).Single();var hash=SHA256.HashData(File.ReadAllBytes(first));server.Set(File.ReadAllBytes(mp4),200);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var result=Await(context.Downloader.DownloadAsync(server.Url+"valid.mp4","Best",null,timeout.Token));
            Require(first!=result.OutputPath&&hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(first))),"Existing download overwritten");
        });
        test("audit_download_cancellation_preserves_results",()=>{
            var files=Directory.EnumerateFiles(context.DownloadDirectory).Select(path=>(path,hash:Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))).ToArray();
            using var cancelled=new CancellationTokenSource();cancelled.Cancel();bool rejected=false;
            try{Await(context.Downloader.DownloadAsync(server.Url+"valid.mp4","Best",null,cancelled.Token));}catch(OperationCanceledException){rejected=true;}
            Require(rejected&&files.Length==Directory.EnumerateFiles(context.DownloadDirectory).Count()&&files.All(file=>file.hash==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.path)))),"Cancelled download changed results");
        });
        test("audit_sources_unchanged",()=>Require(original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))),"Source overwritten"));
    }

    // A real bounded loopback HTTP source; no replacement downloader executable.
    private sealed class LocalMediaServer : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback,0);
        private readonly CancellationTokenSource cancellation = new();
        private readonly Task worker;
        private byte[] body=[]; private int status=200;
        internal string Url { get; }
        internal LocalMediaServer(){listener.Start();Url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/";worker=Serve();}
        internal void Set(byte[] value,int code){body=value;status=code;}
        private async Task Serve()
        {
            try { while(!cancellation.IsCancellationRequested) {
                using var client=await listener.AcceptTcpClientAsync(cancellation.Token);
                using var stream=client.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);
                var request=await reader.ReadLineAsync(cancellation.Token)??"";
                for(var i=0;i<64;i++) if(string.IsNullOrEmpty(await reader.ReadLineAsync(cancellation.Token)))break;
                var payload=body; var header=Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status==200?"OK":"Forbidden")}\r\nContent-Type: video/mp4\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header,cancellation.Token);
                if(!request.StartsWith("HEAD ",StringComparison.Ordinal))await stream.WriteAsync(payload,cancellation.Token);
            }} catch(OperationCanceledException)when(cancellation.IsCancellationRequested){} catch(SocketException)when(cancellation.IsCancellationRequested){}
        }
        public void Dispose(){cancellation.Cancel();listener.Stop();worker.GetAwaiter().GetResult();cancellation.Dispose();}
    }
}
