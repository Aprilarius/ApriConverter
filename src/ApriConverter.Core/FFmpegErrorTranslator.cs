namespace ApriConverter.Core;

/// <summary>The kind of failure recognized in raw ffmpeg stderr output. Deliberately just a
/// classification, not a message — Core has no localization dependency, so the actual
/// user-facing text for each kind lives in the App layer (see
/// ApriConverter.App.Utilities.FFmpegErrorMessages), which does.</summary>
public enum FFmpegErrorKind
{
    Unknown,
    FileNotFound,
    CorruptedData,
    MissingMoovAtom,
    PermissionDenied,
    UnrecognizedOption
}

public static class FFmpegErrorTranslator
{
    private static readonly (string Pattern, FFmpegErrorKind Kind)[] KnownPatterns =
    {
        ("No such file or directory", FFmpegErrorKind.FileNotFound),
        ("Invalid data found when processing input", FFmpegErrorKind.CorruptedData),
        ("moov atom not found", FFmpegErrorKind.MissingMoovAtom),
        ("Permission denied", FFmpegErrorKind.PermissionDenied),
        ("Unrecognized option", FFmpegErrorKind.UnrecognizedOption)
    };

    public static FFmpegErrorKind Classify(string rawFFmpegOutput)
    {
        foreach (var (pattern, kind) in KnownPatterns)
        {
            if (rawFFmpegOutput.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return kind;
        }

        return FFmpegErrorKind.Unknown;
    }
}
