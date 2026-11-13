using Apriconverter.Core.Processing;

namespace Apriconverter.Core;

public enum ClipMode { FastCopy, PreciseEncode }
[Flags] public enum ClipWarnings { None=0, Overlap=1, DuplicateRange=2, DuplicateName=4 }
public sealed record ClipSpec(string Name,double Start,double? End);
public sealed class ClipStep
{
    internal ClipStep(ClipSpec request,double start,double end,EncodeOptions options,LosslessCutPlan? copy)
    { Request=request;Start=start;End=end;Options=options;Copy=copy; }
    public ClipSpec Request {get;}
    public double Start {get;}
    public double End {get;}
    public EncodeOptions Options {get;}
    public ClipWarnings Warnings {get;internal set;}
    internal LosslessCutPlan? Copy {get;}
}
public sealed class MultiClipPlan
{
    internal MultiClipPlan(MediaInfo source,EncodeOptions requested,ClipMode mode,IReadOnlyList<ClipStep> steps,long required)
    {Source=source;RequestedOptions=requested;Mode=mode;Steps=steps;RequiredBytes=required;}
    public MediaInfo Source {get;}
    public EncodeOptions RequestedOptions {get;}
    public ClipMode Mode {get;}
    public IReadOnlyList<ClipStep> Steps {get;}
    public long RequiredBytes {get;}
}
public sealed record ClipResult(int Index,string Path,double RequestedStart,double RequestedEnd,double Start,double End);
public sealed class ClipValidationException(int index,string message,Exception? inner=null):ArgumentException(message,inner)
{public int Index {get;}=index;}

/// <summary>Sequential clip jobs reuse the existing validated copy/encode pipelines.</summary>
public sealed class MultiClipService(ProcessingContext context,EncodingResources? resources=null)
{
    private readonly MediaEngine engine=new(context.ToolsDirectory);
    private readonly LosslessCutService copy=new(context.ToolsDirectory,resources);
    public async Task<MultiClipPlan> AnalyzeAsync(string path,IReadOnlyList<ClipSpec> clips,ClipMode mode,LosslessContainer container,EncodeOptions applied,CancellationToken token=default)
    {
        if(!Enum.IsDefined(mode)||!Enum.IsDefined(container)||clips.Count is <1 or >128)throw new ArgumentException("Добавьте от 1 до 128 фрагментов и выберите режим.");
        if(!EncodeRules.AreValidOptions(applied))throw new ArgumentException("Некорректные настройки экспорта.");
        using var sourceLock=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);var source=await engine.ProbeAsync(path,token);
        if(source.IsAudioOnly)throw new ArgumentException("Выберите видео в свободной очереди.");
        if(mode==ClipMode.FastCopy && (applied.AudioLanguages!=null||applied.AudioSelection!=null||applied.AudioTrack!=null||applied.PrimaryAudioTrack!=null||applied.MuteAudio||applied.DropSubtitles))throw new ArgumentException("Быстрые фрагменты сохраняют все дорожки. Для выбора звука или исключения субтитров выберите точную обрезку.");
        if(mode==ClipMode.PreciseEncode && (applied.StreamCopy||applied.Format==1||UnifiedMediaEngine.IsAudioFormat(applied.Format)))throw new ArgumentException("Точная обрезка требует применённого видеоформата с перекодированием.");
        var steps=new List<ClipStep>();long required=0;
        foreach(var (clip,index) in clips.Select((value,index)=>(value,index))) {
            token.ThrowIfCancellationRequested();
            try {
                if(string.IsNullOrWhiteSpace(clip.Name)||clip.Name.Length>60||clip.Name!=clip.Name.Trim()||clip.Name.Any(x=>char.IsControl(x)||Path.GetInvalidFileNameChars().Contains(x))||clip.Name.EndsWith('.')||clip.Name is "." or "..")throw new ArgumentException("Имя фрагмента: до 60 символов, без недопустимых знаков и крайних пробелов.");
                if(!double.IsFinite(clip.Start)||clip.Start<0||clip.Start>=source.Duration||clip.End is double end&&(!double.IsFinite(end)||end<=clip.Start||end>source.Duration+.001))throw new ArgumentException("Проверьте диапазон фрагмента: начало, положительная длительность и конец видео.");
                var options=applied with{Start=clip.Start,End=clip.End,Sample=false};LosslessCutPlan? fast=null;
                if(mode==ClipMode.FastCopy)fast=await copy.AnalyzeAsync(path,clip.Start,clip.End,container,token);
                else {
                    options=EncodeRules.ResolveAudioOptions(source,options);EncodeRules.EnsureAudioAllowed(source,options);EncodeRules.EnsureHdrAllowed(source,options);
                    if(source.SubtitleTracks>0&&!options.DropSubtitles)throw new ArgumentException("Перекодирование удалит субтитры. Подтвердите это или выберите MKV без перекодирования.");
                    if(options.TargetMegabytes is int size)EncodeRules.TargetVideoBitrate(size,EncodeRules.Duration(source,options),EncodeRules.OutputAudioTracks(source,options),EncodeRules.AudioBitrate(options));
                }
                var start=fast?.Start??clip.Start;var finish=fast?.End??clip.End??source.Duration;
                steps.Add(new(clip,start,finish,options,fast));
                required=checked(required+Math.Max(source.Bytes,options.TargetMegabytes is int megabytes&&mode==ClipMode.PreciseEncode?checked((long)megabytes*1_000_000):0));
            }catch(Exception error)when(error is ArgumentException or InvalidOperationException or IOException){throw new ClipValidationException(index,error.Message,error);}
        }
        for(var i=0;i<steps.Count;i++)for(var j=0;j<steps.Count;j++)if(i!=j){
            if(steps[i].Start<steps[j].End&&steps[j].Start<steps[i].End)steps[i].Warnings|=ClipWarnings.Overlap;
            if(steps[i].Request.Start==steps[j].Request.Start&&steps[i].Request.End==steps[j].Request.End)steps[i].Warnings|=ClipWarnings.DuplicateRange;
            if(steps[i].Request.Name.Equals(steps[j].Request.Name,StringComparison.OrdinalIgnoreCase))steps[i].Warnings|=ClipWarnings.DuplicateName;
        }
        EnsureSpace(applied.OutputFolder,required);
        return new(source,applied,mode,steps.AsReadOnly(),required);
    }
    public static void EnsureSpace(string folder,long bytes)
    {
        if(!Path.IsPathFullyQualified(folder))throw new ArgumentException("Выберите абсолютный путь папки результата.");
        var root=Path.GetPathRoot(folder);if(root==null||root.StartsWith("\\\\",StringComparison.Ordinal))return;
        var drive=new DriveInfo(root);var reserve=Math.Max(16*1024*1024L,bytes/100);
        if(bytes<0||bytes>long.MaxValue-reserve||!drive.IsReady||drive.AvailableFreeSpace<bytes+reserve)throw new IOException("Недостаточно места для группы фрагментов и безопасного запаса.");
    }
    public async Task<ClipResult> ExportClipAsync(MultiClipPlan plan,int index,string folder,IProgress<EncodeProgress>? progress=null,CancellationToken token=default)
    {
        if(index<0||index>=plan.Steps.Count)throw new ArgumentOutOfRangeException(nameof(index));
        token.ThrowIfCancellationRequested();
        using var sourceLock=new FileStream(plan.Source.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(sourceLock.Length!=plan.Source.Bytes||File.GetLastWriteTimeUtc(plan.Source.Path).Ticks!=plan.Source.SourceStamp)throw new InvalidOperationException("Исходник изменился. Повторите проверку фрагментов.");
        var step=plan.Steps[index];using var stage=new OwnedJobStage(folder,Math.Max(plan.Source.Bytes,step.Options.TargetMegabytes is int size?size*1_000_000L:0));
        string result;double start,end;
        if(step.Copy is {} fast){var exported=await copy.ExportAsync(fast,stage.Root,progress,token);result=exported.Path;start=exported.Start;end=exported.End;}
        else{result=await new UnifiedMediaEngine(context).EncodeAsync(plan.Source,step.Options with{OutputFolder=stage.Root},progress,token,resources);start=step.Start;end=step.End;}
        stage.File(Path.GetRelativePath(stage.Root,result));
        var output=OwnedJobStage.Publish(result,folder,Path.GetFileNameWithoutExtension(plan.Source.Path),"_clip"+(index+1).ToString("00",System.Globalization.CultureInfo.InvariantCulture)+"_"+step.Request.Name,Path.GetExtension(result),token);
        return new(index,output,step.Request.Start,step.Request.End??step.Copy?.RequestedEnd??plan.Source.Duration,start,end);
    }
}
