using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Apriconverter.Core;

public sealed record SubtitleTrackInfo(int Index, int StreamIndex, string Codec, string Language, string Title, bool IsDefault, bool IsForced);
public sealed record SubtitleEditRequest(IReadOnlyList<int> Retained, LosslessContainer Container, string? ExternalSrt = null, string ExternalLanguage = "und", bool ExternalDefault = false, bool AllowTextConversion = false);
public sealed class SubtitleEditPlan
{
    internal SubtitleEditPlan(MediaInfo source, JsonElement[] streams, JsonElement[] chapters, SubtitleEditRequest request, SrtDocument? document, long externalBytes, long externalStamp, string title)
    { Title=title; Source = source; Streams = streams; Chapters = chapters; Request = request; Document = document; ExternalBytes = externalBytes; ExternalStamp = externalStamp; }
    internal string Title { get; }
    public MediaInfo Source { get; }
    public SubtitleEditRequest Request { get; }
    internal JsonElement[] Streams { get; }
    internal JsonElement[] Chapters { get; }
    internal SrtDocument? Document { get; }
    internal long ExternalBytes { get; }
    internal long ExternalStamp { get; }
}

/// <summary>Explicit subtitle editing. The ordinary remux contract remains unchanged.</summary>
public sealed class SubtitleService(string tools, EncodingResources? resources = null)
{
    private readonly MediaEngine engine = new(tools, new ProcessSupervisor(), resources);
    internal static string Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.ToString() : "";
    private static string Title(JsonElement stream) => StreamMetadata.Title(stream);
    private static string Flags(JsonElement stream,bool includeDefault=true) => stream.GetProperty("disposition").EnumerateObject().Where(x=>x.Value.ToString()=="1" && (includeDefault||x.Name!="default")).Select(x=>x.Name).Order(StringComparer.Ordinal).Aggregate("",(a,b)=>a+"|"+b);
    private static bool SameLanguage(string a,string b) => a.Equals(b,StringComparison.OrdinalIgnoreCase) || (a is "" or "und") && (b is "" or "und");
    private static bool Flag(JsonElement stream, string name) => stream.TryGetProperty("disposition", out var flags) && Text(flags, name) == "1";
    private async Task<JsonDocument> Describe(string path, CancellationToken token) => JsonDocument.Parse(await engine.RunToolAsync(engine.Ffprobe, ["-v", "error", "-show_streams", "-show_chapters", "-show_format", "-of", "json", path], token));
    public async Task<IReadOnlyList<SubtitleTrackInfo>> ReadTracksAsync(string path, CancellationToken token = default)
    {
        using var json = await Describe(path, token);
        return json.RootElement.GetProperty("streams").EnumerateArray().Where(x => Text(x,"codec_type") == "subtitle").Select((stream,index) => {
            stream.TryGetProperty("tags", out var tags);
            return new SubtitleTrackInfo(index, int.Parse(Text(stream,"index"),CultureInfo.InvariantCulture), Text(stream,"codec_name"), StreamMetadata.Tag(tags,"language"), Title(stream), Flag(stream,"default"), Flag(stream,"forced"));
        }).ToArray();
    }
    public async Task<SubtitleEditPlan> AnalyzeAsync(string path, SubtitleEditRequest request, CancellationToken token = default)
    {
        if (!Enum.IsDefined(request.Container) || request.Retained.Count > 128 || request.Retained.Distinct().Count() != request.Retained.Count) throw new ArgumentException("Проверьте выбор субтитров.");
        using var sourceLock = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var source = await engine.ProbeAsync(path, token);
        if (source.IsAudioOnly || Path.GetExtension(path).ToLowerInvariant() is not (".mkv" or ".mp4")) throw new ArgumentException("Для работы с субтитрами выберите видео MKV или MP4.");
        if (request.Container == LosslessContainer.Mp4 && (source.HasDolbyVision || source.HasDynamicHdr)) throw new ArgumentException("Для Dolby Vision и динамического HDR выберите контейнер MKV.");
        await engine.EnsureRemuxDataSupportedAsync(path, token);
        using var json = await Describe(path, token);
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().Select(x => x.Clone()).ToArray();
        var videos = streams.Where(x => Text(x,"codec_type") == "video" && !Flag(x,"attached_pic")).ToArray();
        if (videos.Length != 1 || Text(videos[0],"codec_name") is not ("h264" or "hevc" or "av1")) throw new ArgumentException("Нужно одно основное видео H.264, HEVC или AV1.");
        var subtitles = streams.Where(x => Text(x,"codec_type") == "subtitle").ToArray();
        if (request.Retained.Any(x => x < 0 || x >= subtitles.Length)) throw new ArgumentException("Проверьте выбор субтитров.");
        var selected = request.Retained.Order().Select(index => subtitles[index]).ToArray();
        if (request.Container == LosslessContainer.Mp4 && (streams.Any(x => Text(x,"codec_type") == "attachment") || streams.Any(x => Text(x,"codec_type") == "audio" && Text(x,"codec_name") is not ("aac" or "mp3" or "ac3" or "eac3" or "alac")))) throw new ArgumentException("Потоки несовместимы с MP4. Выберите MKV.");
        if (request.Container == LosslessContainer.Mp4 && streams.Any(x=>Text(x,"codec_type")=="audio") && streams.Count(x=>Text(x,"codec_type")=="audio" && Flag(x,"default"))!=1) throw new ArgumentException("MP4 не сохраняет такой выбор основного звука. Выберите MKV.");
        if (request.Container == LosslessContainer.Mp4 && selected.Any(x => Text(x,"codec_name") != "mov_text")) {
            if (selected.Any(x => Text(x,"codec_name") is not ("subrip" or "text" or "ass" or "ssa"))) throw new ArgumentException("Графические субтитры нельзя скрыто преобразовать в текст MP4.");
            if (!request.AllowTextConversion) throw new ArgumentException("Подтвердите преобразование текста в mov_text для MP4; оформление может измениться.");
        }
        if (request.Container == LosslessContainer.Mkv && selected.Any(x => Text(x,"codec_name") == "mov_text") && !request.AllowTextConversion) throw new ArgumentException("Для переноса mov_text в MKV подтвердите преобразование текста в SRT.");
        if(request.ExternalDefault && string.IsNullOrWhiteSpace(request.ExternalSrt))throw new ArgumentException("Для основного внешнего SRT сначала выберите файл.");
        if(request.Container==LosslessContainer.Mkv && selected.Any(x=>Text(x,"codec_name") is not ("subrip" or "text" or "ass" or "ssa" or "mov_text" or "hdmv_pgs_subtitle")))throw new ArgumentException("Формат выбранных субтитров пока не проверен для редактирования. Используйте полный MKV remux.");
        var externalLanguage = request.ExternalLanguage.Trim();
        if (externalLanguage.Length != 3 || !externalLanguage.All(char.IsAsciiLetter)) throw new ArgumentException("Укажите трёхбуквенный код языка субтитров, например rus или eng.");
        SrtDocument? document = null; long externalBytes = 0, externalStamp = 0;
        if (request.ExternalSrt != null) {
            using var externalLock = new FileStream(request.ExternalSrt, FileMode.Open, FileAccess.Read, FileShare.Read);
            externalBytes = externalLock.Length; externalStamp = File.GetLastWriteTimeUtc(request.ExternalSrt).Ticks;
            document = SrtDocument.Read(request.ExternalSrt);
            if (document.Cues.Any(cue => cue.End > source.Duration + .1)) throw new ArgumentException("Субтитры выходят за длительность видео. Исправьте время SRT.");
            if (request.Container == LosslessContainer.Mp4 && !request.AllowTextConversion) throw new ArgumentException("Подтвердите преобразование текста в mov_text для MP4; оформление может измениться.");
        }
        if(request.Container==LosslessContainer.Mp4 && selected.Length+(document==null?0:1)>0 && !(document!=null&&request.ExternalDefault) && selected.Count(x=>Flag(x,"default"))!=1)throw new ArgumentException("MP4 не сохраняет такой выбор основных субтитров. Выберите MKV или основной внешний SRT.");
        if (selected.Length == subtitles.Length && document == null) throw new ArgumentException("Нет изменений · новый файл не создаётся");
        var stableRequest = request with { Retained = Array.AsReadOnly(request.Retained.Order().ToArray()), ExternalLanguage = externalLanguage.ToLowerInvariant() };
        var chapters = json.RootElement.TryGetProperty("chapters",out var values) ? values.EnumerateArray().Select(x=>x.Clone()).ToArray() : [];
        var sourceTitle = json.RootElement.GetProperty("format").TryGetProperty("tags",out var formatTags) ? Text(formatTags,"title") : "";
        return new(source, streams, chapters, stableRequest, document, externalBytes, externalStamp, sourceTitle);
    }
    public async Task<string> ExportAsync(SubtitleEditPlan plan, string folder, IProgress<EncodeProgress>? progress = null, CancellationToken token = default)
    {
        using var sourceLock = new FileStream(plan.Source.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if(sourceLock.Length != plan.Source.Bytes || File.GetLastWriteTimeUtc(plan.Source.Path).Ticks != plan.Source.SourceStamp) throw new InvalidOperationException("Исходник изменился. Повторите проверку субтитров.");
        using var externalLock = plan.Request.ExternalSrt == null ? null : new FileStream(plan.Request.ExternalSrt,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(externalLock != null && (externalLock.Length != plan.ExternalBytes || File.GetLastWriteTimeUtc(plan.Request.ExternalSrt!).Ticks != plan.ExternalStamp)) throw new InvalidOperationException("SRT изменился. Повторите проверку субтитров.");
        using var stage = new OwnedJobStage(folder, checked(plan.Source.Bytes + plan.ExternalBytes));
        var extension = plan.Request.Container == LosslessContainer.Mkv ? ".mkv" : ".mp4";
        var output = stage.File("subtitles" + extension);
        var args = new List<string> { "-v", "error", "-nostdin", "-n", "-i", plan.Source.Path };
        if(plan.Document != null) { var text = stage.File("captions.srt"); using(var file = new FileStream(text,FileMode.CreateNew,FileAccess.Write)) { var bytes=Encoding.UTF8.GetBytes(plan.Document.Content); await file.WriteAsync(bytes, token); } args.AddRange(["-i",text]); }
        args.AddRange(["-map","0:v", "-map","0:a?", "-map","0:t?"]);
        foreach(var index in plan.Request.Retained) args.AddRange(["-map","0:s:"+index.ToString(CultureInfo.InvariantCulture)]);
        if(plan.Document != null) args.AddRange(["-map","1:s:0"]);
        args.AddRange(["-c","copy","-map_metadata","0","-map_chapters","0"]);
        MediaEngine.RemuxCover[] covers = [];
        if(plan.Request.Container == LosslessContainer.Mkv) {
            foreach(var stream in plan.Streams.Where(x=>Flag(x,"attached_pic"))) stage.File("source-cover-"+Text(stream,"index")+".image");
            covers = await engine.AddRemuxCoversAsync(plan.Source.Path,stage.Root,args,token);
        } else { args.AddRange(["-c:s","mov_text","-movflags","+faststart+disable_chpl"]); }
        var originalAudio = plan.Streams.Where(x => Text(x,"codec_type") == "audio").ToArray();
        for (var i = 0; i < originalAudio.Length; i++) { var flags = originalAudio[i].GetProperty("disposition").EnumerateObject().Where(x=>x.Value.ToString()=="1").Select(x=>x.Name).ToArray(); args.AddRange(["-disposition:a:"+i,flags.Length==0?"0":string.Join('+',flags)]); }
        StreamMetadata.AddTitles(args, plan.Streams.Where(x => Text(x,"codec_type") is "video" or "audio"), plan.Request.Container == LosslessContainer.Mp4);
        var originalSubtitles = plan.Streams.Where(x => Text(x,"codec_type") == "subtitle").ToArray();
        for (var i = 0; i < plan.Request.Retained.Count; i++) {
            var original = originalSubtitles[plan.Request.Retained[i]];
            StreamMetadata.AddTitle(args, "s:" + i.ToString(CultureInfo.InvariantCulture), Title(original), plan.Request.Container == LosslessContainer.Mp4);
            var flags = original.GetProperty("disposition").EnumerateObject().Where(x => x.Value.ToString() == "1" && !(plan.Request.ExternalDefault && x.Name == "default")).Select(x => x.Name).ToArray();
            args.AddRange(["-disposition:s:"+i, flags.Length == 0 ? "0" : string.Join('+', flags)]);
            if (plan.Request.Container == LosslessContainer.Mkv && Text(original,"codec_name") == "mov_text") args.AddRange(["-c:s:"+i,"srt"]);
        }
        if(plan.Document != null) {
            var index = plan.Request.Retained.Count;
            args.AddRange(["-metadata:s:s:"+index,"language="+plan.Request.ExternalLanguage,"-metadata:s:s:"+index,"title=External SRT","-disposition:s:"+index,plan.Request.ExternalDefault ? "default" : "0"]);
            if(plan.Request.Container==LosslessContainer.Mp4)args.AddRange(["-metadata:s:s:"+index,"handler_name=External SRT"]);
            if(plan.Request.ExternalDefault) for(var i=0;i<index;i++) args.AddRange(["-disposition:s:"+i,"-default"]);
        }
        args.Add(output); progress?.Report(new(0,"Копирование видео и выбранных дорожек без перекодирования…"));
        await engine.RunToolAsync(engine.Ffmpeg,args,token);
        progress?.Report(new(60,"Проверка дорожек, длительности и перемотки…"));
        var actual = await engine.ProbeAsync(output,token);
        if(actual.VideoCodec != plan.Source.VideoCodec || actual.Width != plan.Source.Width || actual.Height != plan.Source.Height || actual.AudioTracks != plan.Source.AudioTracks || actual.SubtitleTracks != plan.Request.Retained.Count+(plan.Document == null ? 0:1)) throw new InvalidOperationException("Результат не сохранил выбранный состав потоков.");
        using var json = await Describe(output,token);
        var targetTitle=json.RootElement.GetProperty("format").TryGetProperty("tags",out var targetTags) ? Text(targetTags,"title") : "";
        if(plan.Title!=targetTitle)throw new InvalidOperationException("Контейнер не сохранил состав потоков/название.");
        var actualStreams = json.RootElement.GetProperty("streams").EnumerateArray().Select(x=>x.Clone()).ToArray();
        var copiedPairs = new List<(int Source, int Output)>();
        foreach(var type in new[]{"video","audio"}) {
            var source = plan.Streams.Where(x=>Text(x,"codec_type")==type && !Flag(x,"attached_pic")).ToArray();
            var target = actualStreams.Where(x=>Text(x,"codec_type")==type && !Flag(x,"attached_pic")).ToArray();
            if(source.Length != target.Length) throw new InvalidOperationException("Результат не сохранил выбранный состав потоков.");
            for(var i=0;i<source.Length;i++) {
                if (Title(source[i]) != Title(target[i])) throw new InvalidOperationException("Результат изменил название дорожки.");
                copiedPairs.Add((int.Parse(Text(source[i],"index"),CultureInfo.InvariantCulture), int.Parse(Text(target[i],"index"),CultureInfo.InvariantCulture)));
            }
        }
        var actualSubtitles = actualStreams.Where(x => Text(x,"codec_type") == "subtitle").ToArray();
        for(var i=0;i<plan.Request.Retained.Count;i++) {
            var original = originalSubtitles[plan.Request.Retained[i]]; var changed = actualSubtitles[i];
            var expectedCodec = plan.Request.Container == LosslessContainer.Mp4 ? "mov_text" : Text(original,"codec_name") == "mov_text" ? "subrip" : Text(original,"codec_name");
            if(Text(changed,"codec_name") != expectedCodec) throw new InvalidOperationException("Результат не сохранил выбранный состав потоков.");
            var copied = Text(original,"codec_name") == Text(changed,"codec_name");
            if(!copied) {
                var beforeFile=stage.File("subtitle-source-"+i+".srt");var afterFile=stage.File("subtitle-result-"+i+".srt");
                foreach(var pair in new[]{(plan.Source.Path,"0:"+Text(original,"index"),beforeFile),(output,"0:"+Text(changed,"index"),afterFile)}) await engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",pair.Item1,"-map",pair.Item2,"-c:s","srt",pair.Item3],token);
                var a=SrtDocument.Read(beforeFile);var b=SrtDocument.Read(afterFile);
                string Plain(string value)=>System.Text.RegularExpressions.Regex.Replace(value,@"<[^>]*>|\{[^}]*\}","",System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking,TimeSpan.FromMilliseconds(100));
                if(a.Cues.Count!=b.Cues.Count||a.Cues.Where((cue,n)=>Math.Abs(cue.Start-b.Cues[n].Start)>.03||Math.Abs(cue.End-b.Cues[n].End)>.03||Plain(cue.Text)!=Plain(b.Cues[n].Text)).Any()) throw new InvalidOperationException("Преобразование изменило текст или время субтитров.");
            }
            if(copied) copiedPairs.Add((int.Parse(Text(original,"index"),CultureInfo.InvariantCulture), int.Parse(Text(changed,"index"),CultureInfo.InvariantCulture)));
            if(Title(original) != Title(changed)) throw new InvalidOperationException("Результат изменил название субтитров.");
            if(Flags(original,false) != Flags(changed,false) || Flag(changed,"default") != (Flag(original,"default") && !plan.Request.ExternalDefault)) throw new InvalidOperationException("Результат изменил флаги субтитров.");
            if(original.TryGetProperty("tags",out var sourceTags) && sourceTags.TryGetProperty("language",out var lang) && !string.IsNullOrEmpty(lang.ToString()) && (!changed.TryGetProperty("tags",out var tags) || !SameLanguage(Text(tags,"language"),lang.ToString()))) throw new InvalidOperationException("Результат изменил язык субтитров.");
        }
        if(plan.Document != null) {
            var added = actualSubtitles[^1];
            if(!added.TryGetProperty("tags",out var tags) || !SameLanguage(Text(tags,"language"),plan.Request.ExternalLanguage) || Flag(added,"default") != plan.Request.ExternalDefault) throw new InvalidOperationException("Результат не сохранил подключённые субтитры.");
            var verifyText = stage.File("external-check.srt");
            await engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",output,"-map","0:s:"+(actualSubtitles.Length-1),"-c:s","srt",verifyText],token);
            var verified = SrtDocument.Read(verifyText);
            string PlainExternal(string value)=>plan.Request.Container==LosslessContainer.Mp4?System.Text.RegularExpressions.Regex.Replace(value,@"<[^>]*>|\{[^}]*\}","",System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking,TimeSpan.FromMilliseconds(100)):value;
            if(verified.Cues.Count != plan.Document.Cues.Count || verified.Cues.Where((cue,i) => Math.Abs(cue.Start-plan.Document.Cues[i].Start)>.03 || Math.Abs(cue.End-plan.Document.Cues[i].End)>.03 || PlainExternal(cue.Text) != PlainExternal(plan.Document.Cues[i].Text)).Any()) throw new InvalidOperationException("Результат изменил текст или время SRT.");
        }
        var timing = await new AudioPruneService(tools,resources).VerifyCopiedStreamsAsync(plan.Source.Path,output,copiedPairs,stage,token);
        if(plan.Document!=null && plan.Document.Cues.Any(cue=>cue.End>timing.End+.1))throw new InvalidOperationException("Субтитры выходят за длительность видео. Исправьте время SRT.");
        await VerifyAttachments(plan.Source.Path,plan.Streams,output,actualStreams,stage,token);
        var chapterValues = json.RootElement.TryGetProperty("chapters",out var rawChapters) ? rawChapters.EnumerateArray().ToArray() : [];
        if(chapterValues.Length != plan.Chapters.Length) throw new InvalidOperationException("Результат не сохранил главы.");
        for(var i=0;i<chapterValues.Length;i++) foreach(var key in new[]{"start_time","end_time"}) if(Math.Abs(double.Parse(Text(chapterValues[i],key),CultureInfo.InvariantCulture)-double.Parse(Text(plan.Chapters[i],key),CultureInfo.InvariantCulture)-timing.Shift)>.05) throw new InvalidOperationException("Результат изменил время глав.");
        if(plan.Request.Container == LosslessContainer.Mkv) {
            foreach(var stream in actualStreams.Where(x=>Flag(x,"attached_pic"))) stage.File("result-cover-"+Text(stream,"index")+".image");
            await engine.VerifyRemuxCoversAsync(output,stage.Root,covers,token);
        }
        for(var i=0;i<chapterValues.Length;i++) { var expectedTitle = plan.Chapters[i].TryGetProperty("tags",out var a) ? Text(a,"title") : ""; var title = chapterValues[i].TryGetProperty("tags",out var b) ? Text(b,"title") : ""; if(expectedTitle != title) throw new InvalidOperationException("Результат изменил названия глав."); }
        var targetAudio=actualStreams.Where(x=>Text(x,"codec_type")=="audio").ToArray();
        for(var i=0;i<originalAudio.Length;i++)if(Flags(originalAudio[i])!=Flags(targetAudio[i]))throw new InvalidOperationException("Результат изменил метаданные аудиодорожек.");
        for(var i=0;i<actual.AudioStreams.Count;i++) { var a=plan.Source.AudioStreams[i];var b=actual.AudioStreams[i]; if(a.Codec!=b.Codec||a.Channels!=b.Channels||a.IsDefault!=b.IsDefault||a.Title!=b.Title||a.Language.Length==3&&!SameLanguage(a.Language,b.Language)) throw new InvalidOperationException("Результат изменил метаданные аудиодорожек."); }
        if((plan.Source.IsHdr && (actual.ColorRange != plan.Source.ColorRange || actual.ColorTransfer != plan.Source.ColorTransfer || actual.ColorPrimaries != plan.Source.ColorPrimaries || actual.ColorSpace != plan.Source.ColorSpace || actual.PixelFormat != plan.Source.PixelFormat || actual.Hdr10 != plan.Source.Hdr10)) || actual.HasDolbyVision != plan.Source.HasDolbyVision || actual.HasDynamicHdr != plan.Source.HasDynamicHdr || actual.IsDolbyVisionProfile5 != plan.Source.IsDolbyVisionProfile5) throw new InvalidOperationException("Результат изменил характеристики HDR. Файл не опубликован.");
        if(plan.Request.Container == LosslessContainer.Mp4) await engine.ValidateMp4Async(output,timing.End,token,Math.Max(0,timing.First),requireH264:false);
        foreach(var fraction in new[]{0d,.9}) {
            var hash = await engine.RunToolAsync(engine.Ffmpeg,["-v","error","-xerror","-nostdin","-seek_timestamp","1","-ss",EncodeRules.Number(timing.First+(timing.End-timing.First)*fraction),"-i",output,"-map","0:V:0","-frames:v","1","-an","-sn","-f","framemd5","-"],token);
            if(!hash.Split('\n').Any(line=>line.Length>0&&!line.StartsWith('#'))) throw new InvalidOperationException("Перемотка результата не прошла проверку.");
        }
        return OwnedJobStage.Publish(output,folder,Path.GetFileNameWithoutExtension(plan.Source.Path),"_subtitles",extension,token);
    }
    private async Task VerifyAttachments(string source, JsonElement[] sourceStreams, string output, JsonElement[] targetStreams, OwnedJobStage stage, CancellationToken token)
    {
        var expected = sourceStreams.Where(x=>Text(x,"codec_type")=="attachment").ToArray();
        var actual = targetStreams.Where(x=>Text(x,"codec_type")=="attachment").ToArray();
        if(expected.Length!=actual.Length) throw new InvalidOperationException("Результат не сохранил вложения.");
        for(var i=0;i<expected.Length;i++) {
            var before=stage.File("attachment-source-"+i+".bin");var after=stage.File("attachment-result-"+i+".bin");
            foreach(var pair in new[]{(source,before),(output,after)}) await engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-dump_attachment:t:"+i,pair.Item2,"-i",pair.Item1,"-map","0:V:0","-frames:v","1","-f","null","NUL"],token);
            using var a=File.OpenRead(before);using var b=File.OpenRead(after);
            if(!System.Security.Cryptography.SHA256.HashData(a).SequenceEqual(System.Security.Cryptography.SHA256.HashData(b))) throw new InvalidOperationException("Результат изменил вложения.");
            foreach(var key in new[]{"filename","mimetype"}) if(expected[i].TryGetProperty("tags",out var et) && !string.IsNullOrEmpty(Text(et,key)) && (!actual[i].TryGetProperty("tags",out var at)||Text(et,key)!=Text(at,key))) throw new InvalidOperationException("Результат изменил метаданные вложений.");
        }
    }
    public async Task<string> ExtractAsync(string path, int index, string folder, CancellationToken token = default)
    {
        using var sourceLock = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var tracks = await ReadTracksAsync(path,token); var track = tracks.SingleOrDefault(x=>x.Index==index) ?? throw new ArgumentException("Проверьте выбор субтитров.");
        if(track.Codec is not ("subrip" or "text" or "mov_text" or "ass" or "ssa")) throw new ArgumentException("Извлечение графических субтитров/OCR пока не поддерживается.");
        if(track.Codec is "ass" or "ssa") { using var sourceDescription = await Describe(path,token); if(sourceDescription.RootElement.GetProperty("streams").EnumerateArray().Any(x=>Text(x,"codec_type")=="attachment")) throw new ArgumentException("ASS может зависеть от вложенных шрифтов. Сохраните его в MKV вместе с вложениями."); }
        using var stage = new OwnedJobStage(folder,sourceLock.Length); var extension = track.Codec is "ass" or "ssa" ? ".ass" : ".srt"; var output = stage.File("captions"+extension);
        await engine.RunToolAsync(engine.Ffmpeg,["-v","error","-nostdin","-n","-i",path,"-map","0:s:"+index,"-c:s",extension==".srt"?"srt":"copy",output],token);
        if(extension==".srt") _=SrtDocument.Read(output);
        if(new FileInfo(output).Length > SrtDocument.MaximumBytes) throw new InvalidOperationException("Извлечённые субтитры превышают 8 МиБ.");
        if(new FileInfo(output).Length==0) throw new InvalidOperationException("Пустой результат извлечения субтитров.");
        return OwnedJobStage.Publish(output,folder,Path.GetFileNameWithoutExtension(path),"_subtitle"+(index+1),extension,token);
    }
}
