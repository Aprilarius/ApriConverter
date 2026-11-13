namespace Apriconverter.Core;

// Constructed only after a validated SRT and the bundled font have been copied into an owned job.
public sealed class SubtitleRenderContext
{
    internal string WorkingDirectory { get; }
    internal const string Filter = "subtitles=filename=captions.srt:fontsdir=fonts:force_style='FontName=Onest'";
    internal SubtitleRenderContext(string directory) => WorkingDirectory=directory;
}
