using System.Globalization;
using System.Text;
using Apriconverter.Core.Processing;

namespace Apriconverter.Core;

public sealed class SubtitleBurnPlan
{
    internal SubtitleBurnPlan(MediaInfo source,EncodeOptions requested,EncodeOptions options,string path,SrtDocument document,long bytes,long stamp)
    { Source=source;RequestedOptions=requested;Options=options;SrtPath=path;Document=document;SrtBytes=bytes;SrtStamp=stamp; }
    public MediaInfo Source {get;}
    public EncodeOptions RequestedOptions {get;}
    public EncodeOptions Options {get;}
    public string SrtPath {get;}
    internal SrtDocument Document {get;}
    internal long SrtBytes {get;}
    internal long SrtStamp {get;}
}

/// <summary>Standalone, explicit rendering job. It never persists a temporary filter or changes a queue profile.</summary>
public sealed class SubtitleBurnService(ProcessingContext context,EncodingResources? resources=null)
{
    private readonly MediaEngine engine=new(context.ToolsDirectory);
    private string FontPath => Path.Combine(AppContext.BaseDirectory,"fonts","Onest-Regular.ttf");
    public async Task<SubtitleBurnPlan> AnalyzeAsync(string path,string srt,EncodeOptions requested,CancellationToken token=default)
    {
        if(!EncodeRules.AreValidOptions(requested)||requested.StreamCopy||requested.Format is 1 or >6)throw new ArgumentException("Наложение субтитров требует перекодирования в SDR.");
        using var sourceLock=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var source=await engine.ProbeAsync(path,token);
        if(source.IsAudioOnly||requested.PreserveHdr10||source.IsHdr&&!EncodeRules.ShouldToneMapHdr(source,requested))throw new ArgumentException("Для наложения субтитров выберите SDR или HDR → SDR.");
        if(source.VideoStart>.1)throw new ArgumentException("Наложение при смещённом начале видео пока не проверено. Сначала подготовьте видео с началом в нуле.");
        EncodeRules.EnsureHdrAllowed(source,requested);
        if(source.SubtitleTracks>0&&!requested.DropSubtitles)throw new ArgumentException("Наложение внешнего SRT не сохраняет встроенные субтитры. Явно разрешите их исключение.");
        var options=EncodeRules.ResolveAudioOptions(source,requested with {Encoder="libx264"});EncodeRules.EnsureAudioAllowed(source,options);
        var duration=EncodeRules.Duration(source,options);
        if(options.TargetMegabytes is int size)EncodeRules.TargetVideoBitrate(size,EncodeRules.Duration(source,options with{Sample=false}),EncodeRules.OutputAudioTracks(source,options),EncodeRules.AudioBitrate(options));
        using var externalLock=new FileStream(srt,FileMode.Open,FileAccess.Read,FileShare.Read);var document=SrtDocument.Read(srt);
        if(document.Cues.Any(x=>x.End>source.Duration+.1))throw new ArgumentException("Субтитры выходят за длительность видео. Исправьте время SRT.");
        if(!document.Cues.Any(x=>x.Start<options.Start+duration&&x.End>options.Start))throw new ArgumentException("В выбранном диапазоне нет текста SRT.");
        if(!File.Exists(FontPath)||new FileInfo(FontPath).Length>16*1024*1024)throw new InvalidOperationException("Не найден встроенный шрифт Onest для субтитров.");
        var filters=await engine.RunToolAsync(engine.Ffmpeg,["-hide_banner","-filters"],token);
        if(!filters.Split('\n').Any(x=>x.Contains(" subtitles ",StringComparison.Ordinal)))throw new InvalidOperationException("Встроенный FFmpeg не поддерживает наложение текстовых субтитров.");
        return new(source,requested,options,Path.GetFullPath(srt),document,externalLock.Length,File.GetLastWriteTimeUtc(srt).Ticks);
    }
    public async Task<string> ExportAsync(SubtitleBurnPlan plan,string folder,IProgress<EncodeProgress>? progress=null,CancellationToken token=default)
    {
        using var sourceLock=new FileStream(plan.Source.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var textLock=new FileStream(plan.SrtPath,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(sourceLock.Length!=plan.Source.Bytes||File.GetLastWriteTimeUtc(plan.Source.Path).Ticks!=plan.Source.SourceStamp)throw new InvalidOperationException("Исходник изменился. Повторите проверку субтитров.");
        if(textLock.Length!=plan.SrtBytes||File.GetLastWriteTimeUtc(plan.SrtPath).Ticks!=plan.SrtStamp)throw new InvalidOperationException("SRT изменился. Повторите проверку субтитров.");
        using var stage=new OwnedJobStage(folder,checked(plan.Source.Bytes*2+SrtDocument.MaximumBytes));
        var captions=new StringBuilder();var duration=EncodeRules.Duration(plan.Source,plan.Options);var number=0;
        string Time(double value){var ms=(long)Math.Round(value*1000,MidpointRounding.AwayFromZero);return $"{ms/3600000:00}:{ms/60000%60:00}:{ms/1000%60:00},{ms%1000:000}";}
        foreach(var cue in plan.Document.Cues){var start=Math.Max(0,cue.Start-plan.Options.Start);var end=Math.Min(duration,cue.End-plan.Options.Start);if(end<=start)continue;captions.Append(++number).Append('\n').Append(Time(start)).Append(" --> ").Append(Time(end)).Append('\n').Append(cue.Text).Append("\n\n");}
        var file=stage.File("captions.srt");await File.WriteAllTextAsync(file,captions.ToString(),new UTF8Encoding(false),token);
        File.Copy(FontPath,stage.File("fonts/Onest-Regular.ttf"),false);
        var render=new SubtitleRenderContext(stage.Root);var pipeline=new UnifiedMediaEngine(context,render);
        progress?.Report(new(0,"Субтитры станут частью изображения · перекодирование на CPU"));
        var result=await pipeline.EncodeAsync(plan.Source,plan.Options with{OutputFolder=stage.Root},progress,token,resources);
        stage.File(Path.GetRelativePath(stage.Root,result));
        var actual=await engine.ProbeAsync(result,token);
        if(actual.IsHdr||actual.SubtitleTracks!=0)throw new InvalidOperationException("Не удалось подтвердить SDR-результат наложения субтитров.");
        foreach(var fraction in new[]{0d,.9}) {
            var frame=await engine.RunToolAsync(engine.Ffmpeg,["-v","error","-xerror","-nostdin","-ss",EncodeRules.Number(duration*fraction),"-i",result,"-map","0:V:0","-frames:v","1","-an","-sn","-f","framemd5","-"],token);
            if(!frame.Split('\n').Any(line=>line.Length>0&&!line.StartsWith('#')))throw new InvalidOperationException("Перемотка результата не прошла проверку.");
        }
        return OwnedJobStage.Publish(result,folder,Path.GetFileNameWithoutExtension(plan.Source.Path),plan.Options.Sample?"_subtitles_sample":"_subtitles_burned",Path.GetExtension(result),token);
    }
}
